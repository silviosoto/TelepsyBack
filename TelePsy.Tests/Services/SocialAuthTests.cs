using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Moq;
using TelePsy.BLL.Interfaces;
using TelePsy.BLL.Services;
using TelePsy.BLL.Validators;
using TelePsy.DAL.Repositories;
using TelePsy.Domain.DTOs;
using TelePsy.Domain.Entities;
using Xunit;

namespace TelePsy.Tests.Services
{
    public class SocialAuthTests
    {
        [Fact]
        public void GoogleLoginValidator_EmptyToken_Fails()
        {
            var validator = new GoogleLoginDtoValidator();
            var result = validator.Validate(new GoogleLoginDto { IdToken = "" });

            result.IsValid.Should().BeFalse();
            result.Errors.Should().Contain(e => e.PropertyName == nameof(GoogleLoginDto.IdToken));
        }

        [Fact]
        public void GoogleLoginValidator_ValidToken_Passes()
        {
            var validator = new GoogleLoginDtoValidator();
            var result = validator.Validate(new GoogleLoginDto { IdToken = "some.jwt.token" });

            result.IsValid.Should().BeTrue();
        }

        [Fact]
        public async Task GoogleLoginAsync_NewPatient_CreatesUserPersonPatientAndLinksLoginInTransaction()
        {
            var harness = CreateAuthHarness();

            harness.ExternalValidatorMock
                .Setup(v => v.ValidateGoogleTokenAsync("valid-google-token", It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExternalAuthPayload(
                    Provider: "Google",
                    ProviderUserId: "google-sub-123",
                    Email: "maria.lopez@gmail.com",
                    EmailVerified: true,
                    FirstName: "Maria",
                    LastName: "Lopez"));

            harness.UserManagerMock
                .Setup(m => m.FindByLoginAsync("Google", "google-sub-123"))
                .ReturnsAsync((User?)null);
            harness.UserManagerMock
                .Setup(m => m.FindByEmailAsync("maria.lopez@gmail.com"))
                .ReturnsAsync((User?)null);
            harness.UserManagerMock
                .Setup(m => m.CreateAsync(It.IsAny<User>()))
                .ReturnsAsync(IdentityResult.Success);
            harness.UserManagerMock
                .Setup(m => m.AddLoginAsync(It.IsAny<User>(), It.IsAny<UserLoginInfo>()))
                .ReturnsAsync(IdentityResult.Success);
            harness.UserManagerMock
                .Setup(m => m.AddToRoleAsync(It.IsAny<User>(), "Patient"))
                .ReturnsAsync(IdentityResult.Success);
            harness.UserManagerMock
                .Setup(m => m.GetRolesAsync(It.IsAny<User>()))
                .ReturnsAsync(new List<string> { "Patient" });

            harness.RoleManagerMock
                .Setup(m => m.RoleExistsAsync("Patient"))
                .ReturnsAsync(true);

            var response = await harness.Service.GoogleLoginAsync(new GoogleLoginDto { IdToken = "valid-google-token" });

            response.Should().NotBeNull();
            response.Email.Should().Be("maria.lopez@gmail.com");
            response.Role.Should().Be("Patient");
            response.FirstName.Should().Be("Maria");
            response.LastName.Should().Be("Lopez");
            response.Token.Should().NotBeNullOrWhiteSpace();
            response.RequiresProfileCompletion.Should().BeTrue();

            harness.SavedPerson.Should().NotBeNull();
            harness.SavedPerson!.Country.Should().Be("Colombia");
            harness.SavedPerson.Gender.Should().Be("No especificado");
            harness.SavedPerson.PhoneNumber.Should().Be("Sin número");
            harness.SavedPerson.Address.Should().Be("Sin dirección");
            harness.SavedPerson.City.Should().Be("Sin ciudad");
            harness.SavedPerson.State.Should().Be("Sin departamento");

            harness.SavedPatient.Should().NotBeNull();
            harness.SavedPatient!.PersonId.Should().Be(harness.SavedPerson.Id);
            harness.SavedPatient.Occupation.Should().Be("No especificada");
            harness.SavedPatient.EmergencyContact.Should().Be("No especificado");
            harness.SavedPatient.PreferredGender.Should().Be("No especificado");

            harness.UnitOfWorkMock.Verify(u => u.BeginTransactionAsync(), Times.Once);
            harness.UnitOfWorkMock.Verify(u => u.CommitTransactionAsync(), Times.Once);
            harness.UnitOfWorkMock.Verify(u => u.RollbackTransactionAsync(), Times.Never);
            harness.UserManagerMock.Verify(
                m => m.AddLoginAsync(
                    It.IsAny<User>(),
                    It.Is<UserLoginInfo>(info => info.LoginProvider == "Google" && info.ProviderKey == "google-sub-123")),
                Times.Once);
            harness.EmailServiceMock.Verify(e => e.SendWelcomeEmailAsync(It.IsAny<User>(), "Maria"), Times.Once);
        }

        [Fact]
        public async Task GoogleLoginAsync_ExistingUserByVerifiedEmail_LinksExternalLoginWithoutCreatingDuplicatePatient()
        {
            var harness = CreateAuthHarness();
            var existingUser = new User { Id = "user-existing-1", Email = "carlos@gmail.com", UserName = "carlos@gmail.com" };
            harness.SavedPerson = new Person { Id = 10, UserId = existingUser.Id, FirstName = "Carlos", LastName = "Ruiz" };

            harness.ExternalValidatorMock
                .Setup(v => v.ValidateGoogleTokenAsync("google-token", It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExternalAuthPayload(
                    Provider: "Google",
                    ProviderUserId: "google-sub-999",
                    Email: "carlos@gmail.com",
                    EmailVerified: true,
                    FirstName: "Carlos",
                    LastName: "Ruiz"));

            harness.UserManagerMock
                .Setup(m => m.FindByLoginAsync("Google", "google-sub-999"))
                .ReturnsAsync((User?)null);
            harness.UserManagerMock
                .Setup(m => m.FindByEmailAsync("carlos@gmail.com"))
                .ReturnsAsync(existingUser);
            harness.UserManagerMock
                .Setup(m => m.AddLoginAsync(existingUser, It.IsAny<UserLoginInfo>()))
                .ReturnsAsync(IdentityResult.Success);
            harness.UserManagerMock
                .Setup(m => m.GetRolesAsync(existingUser))
                .ReturnsAsync(new List<string> { "Patient" });

            var response = await harness.Service.GoogleLoginAsync(new GoogleLoginDto { IdToken = "google-token" });

            response.UserId.Should().Be("user-existing-1");
            response.Role.Should().Be("Patient");
            harness.UserManagerMock.Verify(m => m.CreateAsync(It.IsAny<User>()), Times.Never);
            harness.PatientRepoMock.Verify(r => r.AddAsync(It.IsAny<Patient>()), Times.Never);
            harness.UserManagerMock.Verify(
                m => m.AddLoginAsync(
                    existingUser,
                    It.Is<UserLoginInfo>(info => info.LoginProvider == "Google" && info.ProviderKey == "google-sub-999")),
                Times.Once);
        }

        [Fact]
        public async Task GoogleLoginAsync_ReturningPatientWithCompleteBasicProfile_DoesNotRequireProfileCompletion()
        {
            var harness = CreateAuthHarness();
            var existingUser = new User { Id = "google-user-1", Email = "laura@gmail.com", UserName = "laura@gmail.com" };
            harness.SavedPerson = new Person
            {
                Id = 22,
                UserId = existingUser.Id,
                FirstName = "Laura",
                LastName = "Gomez",
                DateOfBirth = new DateTime(1994, 8, 12),
                City = "Bogotá",
                DocumentType = "CC",
                DocumentNumber = "1020304050",
                Gender = "Femenino"
            };

            harness.ExternalValidatorMock
                .Setup(v => v.ValidateGoogleTokenAsync("google-repeat-token", It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExternalAuthPayload(
                    Provider: "Google",
                    ProviderUserId: "google-sub-existing",
                    Email: "laura@gmail.com",
                    EmailVerified: true,
                    FirstName: "Laura",
                    LastName: "Gomez"));

            harness.UserManagerMock
                .Setup(m => m.FindByLoginAsync("Google", "google-sub-existing"))
                .ReturnsAsync(existingUser);
            harness.UserManagerMock
                .Setup(m => m.GetRolesAsync(existingUser))
                .ReturnsAsync(new List<string> { "Patient" });

            var response = await harness.Service.GoogleLoginAsync(new GoogleLoginDto { IdToken = "google-repeat-token" });

            response.UserId.Should().Be("google-user-1");
            response.Email.Should().Be("laura@gmail.com");
            response.Role.Should().Be("Patient");
            response.RequiresProfileCompletion.Should().BeFalse();
            harness.UserManagerMock.Verify(m => m.CreateAsync(It.IsAny<User>()), Times.Never);
        }

        [Fact]
        public async Task GoogleLoginAsync_ReturningPatientWithIncompleteBasicProfile_RequiresProfileCompletion()
        {
            var harness = CreateAuthHarness();
            var existingUser = new User { Id = "google-user-2", Email = "juan@gmail.com", UserName = "juan@gmail.com" };
            harness.SavedPerson = new Person
            {
                Id = 23,
                UserId = existingUser.Id,
                FirstName = "Juan",
                LastName = "Perez",
                DateOfBirth = DateTime.MinValue,
                City = "Sin ciudad",
                Gender = "No especificado"
            };

            harness.ExternalValidatorMock
                .Setup(v => v.ValidateGoogleTokenAsync("google-incomplete-token", It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExternalAuthPayload(
                    Provider: "Google",
                    ProviderUserId: "google-sub-incomplete",
                    Email: "juan@gmail.com",
                    EmailVerified: true,
                    FirstName: "Juan",
                    LastName: "Perez"));

            harness.UserManagerMock
                .Setup(m => m.FindByLoginAsync("Google", "google-sub-incomplete"))
                .ReturnsAsync(existingUser);
            harness.UserManagerMock
                .Setup(m => m.GetRolesAsync(existingUser))
                .ReturnsAsync(new List<string> { "Patient" });

            var response = await harness.Service.GoogleLoginAsync(new GoogleLoginDto { IdToken = "google-incomplete-token" });

            response.RequiresProfileCompletion.Should().BeTrue();
        }

        [Fact]
        public async Task GoogleLoginAsync_NewUserWithoutNames_FallsBackToEmailPrefixAndEmptyLastName()
        {
            var harness = CreateAuthHarness();

            harness.ExternalValidatorMock
                .Setup(v => v.ValidateGoogleTokenAsync("google-minimal", It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExternalAuthPayload(
                    Provider: "Google",
                    ProviderUserId: "google-sub-minimal",
                    Email: "andres.mejia@gmail.com",
                    EmailVerified: true,
                    FirstName: null,
                    LastName: null));

            harness.UserManagerMock.Setup(m => m.FindByLoginAsync("Google", "google-sub-minimal")).ReturnsAsync((User?)null);
            harness.UserManagerMock.Setup(m => m.FindByEmailAsync("andres.mejia@gmail.com")).ReturnsAsync((User?)null);
            harness.UserManagerMock.Setup(m => m.CreateAsync(It.IsAny<User>())).ReturnsAsync(IdentityResult.Success);
            harness.UserManagerMock.Setup(m => m.AddLoginAsync(It.IsAny<User>(), It.IsAny<UserLoginInfo>())).ReturnsAsync(IdentityResult.Success);
            harness.UserManagerMock.Setup(m => m.AddToRoleAsync(It.IsAny<User>(), "Patient")).ReturnsAsync(IdentityResult.Success);
            harness.UserManagerMock.Setup(m => m.GetRolesAsync(It.IsAny<User>())).ReturnsAsync(new List<string> { "Patient" });
            harness.RoleManagerMock.Setup(m => m.RoleExistsAsync("Patient")).ReturnsAsync(true);

            var response = await harness.Service.GoogleLoginAsync(new GoogleLoginDto { IdToken = "google-minimal" });

            response.FirstName.Should().Be("andres.mejia");
            response.LastName.Should().Be("");
            harness.SavedPerson!.FirstName.Should().Be("andres.mejia");
            harness.SavedPerson.LastName.Should().Be("");
        }

        [Fact]
        public async Task ExternalAuthTokenValidator_UnconfiguredGoogleClientId_ThrowsConfigurationError()
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Authentication:Google:ClientId"] = "YOUR_GOOGLE_CLIENT_ID"
                })
                .Build();

            var validator = new ExternalAuthTokenValidator(config);

            Func<Task> act = () => validator.ValidateGoogleTokenAsync("any-token");

            await act.Should().ThrowAsync<Exception>().WithMessage("*no está configurado*");
        }

        private static AuthTestHarness CreateAuthHarness()
        {
            var userStore = new Mock<IUserStore<User>>();
            var userManagerMock = new Mock<UserManager<User>>(
                userStore.Object, null!, null!, null!, null!, null!, null!, null!, null!);

            var roleStore = new Mock<IRoleStore<IdentityRole>>();
            var roleManagerMock = new Mock<RoleManager<IdentityRole>>(
                roleStore.Object, null!, null!, null!, null!);

            var unitOfWorkMock = new Mock<IUnitOfWork>();
            var fileStorageMock = new Mock<IFileStorageService>();
            var emailServiceMock = new Mock<IEmailService>();
            var externalValidatorMock = new Mock<IExternalAuthTokenValidator>();

            var personRepoMock = new Mock<IGenericRepository<Person>>();
            var patientRepoMock = new Mock<IGenericRepository<Patient>>();

            var harness = new AuthTestHarness
            {
                UserManagerMock = userManagerMock,
                RoleManagerMock = roleManagerMock,
                UnitOfWorkMock = unitOfWorkMock,
                EmailServiceMock = emailServiceMock,
                ExternalValidatorMock = externalValidatorMock,
                PersonRepoMock = personRepoMock,
                PatientRepoMock = patientRepoMock
            };

            personRepoMock
                .Setup(r => r.AddAsync(It.IsAny<Person>()))
                .Callback<Person>(p => { p.Id = 77; harness.SavedPerson = p; })
                .Returns(Task.CompletedTask);
            personRepoMock
                .Setup(r => r.FindAsync(It.IsAny<Expression<Func<Person, bool>>>()))
                .ReturnsAsync(() => harness.SavedPerson != null ? new List<Person> { harness.SavedPerson } : new List<Person>());

            patientRepoMock
                .Setup(r => r.AddAsync(It.IsAny<Patient>()))
                .Callback<Patient>(p => harness.SavedPatient = p)
                .Returns(Task.CompletedTask);

            unitOfWorkMock.Setup(u => u.CreateExecutionStrategy()).Returns(new PassThroughExecutionStrategy());
            unitOfWorkMock.Setup(u => u.Repository<Person>()).Returns(personRepoMock.Object);
            unitOfWorkMock.Setup(u => u.Repository<Patient>()).Returns(patientRepoMock.Object);
            unitOfWorkMock.Setup(u => u.CompleteAsync()).ReturnsAsync(1);
            unitOfWorkMock.Setup(u => u.BeginTransactionAsync()).Returns(Task.CompletedTask);
            unitOfWorkMock.Setup(u => u.CommitTransactionAsync()).Returns(Task.CompletedTask);
            unitOfWorkMock.Setup(u => u.RollbackTransactionAsync()).Returns(Task.CompletedTask);

            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Jwt:Key"] = "SuperSecretTestKeyForTelePsyUnitTests123456!",
                    ["Jwt:Issuer"] = "TelePsyTest",
                    ["Jwt:Audience"] = "TelePsyTest"
                })
                .Build();

            harness.Service = new AuthService(
                userManagerMock.Object,
                roleManagerMock.Object,
                config,
                unitOfWorkMock.Object,
                fileStorageMock.Object,
                emailServiceMock.Object,
                externalValidatorMock.Object);

            return harness;
        }

        private sealed class AuthTestHarness
        {
            public AuthService Service { get; set; } = null!;
            public Mock<UserManager<User>> UserManagerMock { get; init; } = null!;
            public Mock<RoleManager<IdentityRole>> RoleManagerMock { get; init; } = null!;
            public Mock<IUnitOfWork> UnitOfWorkMock { get; init; } = null!;
            public Mock<IEmailService> EmailServiceMock { get; init; } = null!;
            public Mock<IExternalAuthTokenValidator> ExternalValidatorMock { get; init; } = null!;
            public Mock<IGenericRepository<Person>> PersonRepoMock { get; init; } = null!;
            public Mock<IGenericRepository<Patient>> PatientRepoMock { get; init; } = null!;
            public Person? SavedPerson { get; set; }
            public Patient? SavedPatient { get; set; }
        }

        private sealed class PassThroughExecutionStrategy : IExecutionStrategy
        {
            public bool RetriesOnFailure => false;

            public TResult Execute<TState, TResult>(
                TState state,
                Func<Microsoft.EntityFrameworkCore.DbContext, TState, TResult> operation,
                Func<Microsoft.EntityFrameworkCore.DbContext, TState, ExecutionResult<TResult>>? verifySucceeded)
                => operation(null!, state);

            public Task<TResult> ExecuteAsync<TState, TResult>(
                TState state,
                Func<Microsoft.EntityFrameworkCore.DbContext, TState, CancellationToken, Task<TResult>> operation,
                Func<Microsoft.EntityFrameworkCore.DbContext, TState, CancellationToken, Task<ExecutionResult<TResult>>>? verifySucceeded,
                CancellationToken cancellationToken = default)
                => operation(null!, state, cancellationToken);
        }
    }
}
