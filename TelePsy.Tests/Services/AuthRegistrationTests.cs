using System;
using System.Collections.Generic;
using System.IO;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Moq;
using TelePsy.BLL.Identity;
using TelePsy.BLL.Interfaces;
using TelePsy.BLL.Services;
using TelePsy.BLL.Validators;
using TelePsy.DAL.Repositories;
using TelePsy.Domain.DTOs;
using TelePsy.Domain.Entities;
using TelePsy.Domain.Exceptions;
using Xunit;

namespace TelePsy.Tests.Services
{
    public class AuthRegistrationTests
    {
        private readonly RegisterDtoValidator _validator = new();

        [Theory]
        [InlineData("1")]
        [InlineData("123456")]
        [InlineData("1234567890")]
        public void Validator_PsychologistWithValidRethus_Passes(string rethus)
        {
            var dto = CreateValidPsychologistDto(rethus);

            var result = _validator.Validate(dto);

            result.IsValid.Should().BeTrue();
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void Validator_PsychologistWithoutRethus_Fails(string? rethus)
        {
            var dto = CreateValidPsychologistDto(rethus);

            var result = _validator.Validate(dto);

            result.IsValid.Should().BeFalse();
            result.Errors.Should().Contain(e => e.PropertyName == nameof(RegisterDto.Rethus));
        }

        [Theory]
        [InlineData("12345678901")]
        [InlineData("123456789012345")]
        public void Validator_PsychologistWithMoreThan10Digits_Fails(string rethus)
        {
            var dto = CreateValidPsychologistDto(rethus);

            var result = _validator.Validate(dto);

            result.IsValid.Should().BeFalse();
            result.Errors.Should().Contain(e =>
                e.PropertyName == nameof(RegisterDto.Rethus) &&
                e.ErrorMessage.Contains("10"));
        }

        [Theory]
        [InlineData("ABC12345")]
        [InlineData("1234-5678")]
        [InlineData("12345 678")]
        public void Validator_PsychologistWithNonDigitRethus_Fails(string rethus)
        {
            var dto = CreateValidPsychologistDto(rethus);

            var result = _validator.Validate(dto);

            result.IsValid.Should().BeFalse();
            result.Errors.Should().Contain(e => e.PropertyName == nameof(RegisterDto.Rethus));
        }

        [Fact]
        public void Validator_PatientWithoutRethus_Passes()
        {
            var dto = new RegisterDto
            {
                Email = "paciente@test.com",
                Password = "Password123!",
                FirstName = "Ana",
                LastName = "Perez",
                Role = "Patient",
                Rethus = null
            };

            var result = _validator.Validate(dto);

            result.IsValid.Should().BeTrue();
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("12345678901")]
        [InlineData("1234A567")]
        public async Task RegisterAsync_PsychologistWithInvalidRethus_ThrowsBeforeCreatingUser(string? rethus)
        {
            var userManagerMock = CreateUserManagerMock();
            var roleManagerMock = CreateRoleManagerMock();
            var unitOfWorkMock = new Mock<IUnitOfWork>();
            var fileStorageMock = new Mock<IFileStorageService>();
            var emailServiceMock = new Mock<IEmailService>();
            var externalAuthValidatorMock = new Mock<IExternalAuthTokenValidator>();
            var config = CreateConfiguration();

            var service = new AuthService(
                userManagerMock.Object,
                roleManagerMock.Object,
                config,
                unitOfWorkMock.Object,
                fileStorageMock.Object,
                emailServiceMock.Object,
                externalAuthValidatorMock.Object);

            var dto = CreateValidPsychologistDto(rethus);

            Func<Task> act = () => service.RegisterAsync(dto);

            await act.Should().ThrowAsync<Exception>().WithMessage("*ReTHUS*");
            userManagerMock.Verify(m => m.FindByEmailAsync(It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task RegisterAsync_PsychologistWithValidRethus_SavesRethusInLicenseNumber()
        {
            var userManagerMock = CreateUserManagerMock();
            var roleManagerMock = CreateRoleManagerMock();
            var unitOfWorkMock = new Mock<IUnitOfWork>();
            var fileStorageMock = new Mock<IFileStorageService>();
            var emailServiceMock = new Mock<IEmailService>();
            var externalAuthValidatorMock = new Mock<IExternalAuthTokenValidator>();
            var config = CreateConfiguration();

            userManagerMock.Setup(m => m.FindByEmailAsync(It.IsAny<string>())).ReturnsAsync((User?)null);
            userManagerMock.Setup(m => m.CreateAsync(It.IsAny<User>(), It.IsAny<string>())).ReturnsAsync(IdentityResult.Success);
            userManagerMock.Setup(m => m.AddToRoleAsync(It.IsAny<User>(), "Psychologist")).ReturnsAsync(IdentityResult.Success);
            userManagerMock.Setup(m => m.GetRolesAsync(It.IsAny<User>())).ReturnsAsync(new List<string> { "Psychologist" });

            roleManagerMock.Setup(m => m.RoleExistsAsync("Psychologist")).ReturnsAsync(true);

            var personRepoMock = new Mock<IGenericRepository<Person>>();
            Person? savedPerson = null;
            personRepoMock.Setup(r => r.AddAsync(It.IsAny<Person>()))
                .Callback<Person>(p => { p.Id = 42; savedPerson = p; })
                .Returns(Task.CompletedTask);
            personRepoMock.Setup(r => r.FindAsync(It.IsAny<Expression<Func<Person, bool>>>()))
                .ReturnsAsync(() => savedPerson != null ? new List<Person> { savedPerson } : new List<Person>());

            var psychologistRepoMock = new Mock<IGenericRepository<Psychologist>>();
            Psychologist? savedPsychologist = null;
            psychologistRepoMock.Setup(r => r.AddAsync(It.IsAny<Psychologist>()))
                .Callback<Psychologist>(p => savedPsychologist = p)
                .Returns(Task.CompletedTask);

            unitOfWorkMock.Setup(u => u.CreateExecutionStrategy()).Returns(new PassThroughExecutionStrategy());
            unitOfWorkMock.Setup(u => u.Repository<Person>()).Returns(personRepoMock.Object);
            unitOfWorkMock.Setup(u => u.Repository<Psychologist>()).Returns(psychologistRepoMock.Object);
            unitOfWorkMock.Setup(u => u.CompleteAsync()).ReturnsAsync(1);
            unitOfWorkMock.Setup(u => u.BeginTransactionAsync()).Returns(Task.CompletedTask);
            unitOfWorkMock.Setup(u => u.CommitTransactionAsync()).Returns(Task.CompletedTask);

            var service = new AuthService(
                userManagerMock.Object,
                roleManagerMock.Object,
                config,
                unitOfWorkMock.Object,
                fileStorageMock.Object,
                emailServiceMock.Object,
                externalAuthValidatorMock.Object);

            var dto = CreateValidPsychologistDto(" 9876543210 ");

            var response = await service.RegisterAsync(dto);

            response.Should().NotBeNull();
            response.Token.Should().NotBeNullOrWhiteSpace();
            response.UserId.Should().NotBeNullOrWhiteSpace();
            response.Email.Should().Be("psicologo@test.com");
            response.Role.Should().Be("Psychologist");
            response.FirstName.Should().Be("Carlos");
            response.LastName.Should().Be("Gomez");
            response.RequiresProfileCompletion.Should().BeFalse();
            savedPsychologist.Should().NotBeNull();
            savedPsychologist!.LicenseNumber.Should().Be("9876543210");
        }

        [Fact]
        public void Validator_InvalidPsychologistFields_ReturnsSpanishMessages()
        {
            var dto = new RegisterDto
            {
                Email = "correo-invalido",
                Password = "123",
                FirstName = "",
                LastName = "",
                Role = "InvalidRole",
                Rethus = ""
            };

            var result = _validator.Validate(dto);

            result.IsValid.Should().BeFalse();
            result.Errors.Should().Contain(e => e.PropertyName == nameof(RegisterDto.Email) && e.ErrorMessage == "El correo electrónico no tiene un formato válido.");
            result.Errors.Should().Contain(e => e.PropertyName == nameof(RegisterDto.Password) && e.ErrorMessage == "La contraseña debe tener al menos 6 caracteres.");
            result.Errors.Should().Contain(e => e.PropertyName == nameof(RegisterDto.FirstName) && e.ErrorMessage == "El nombre es obligatorio.");
            result.Errors.Should().Contain(e => e.PropertyName == nameof(RegisterDto.LastName) && e.ErrorMessage == "El apellido es obligatorio.");
            result.Errors.Should().Contain(e => e.PropertyName == nameof(RegisterDto.Role) && e.ErrorMessage == "El rol debe ser Paciente o Psicólogo.");
        }

        [Fact]
        public async Task RegisterAsync_DuplicateEmail_ThrowsSpanishBusinessException()
        {
            var userManagerMock = CreateUserManagerMock();
            var roleManagerMock = CreateRoleManagerMock();
            var unitOfWorkMock = new Mock<IUnitOfWork>();
            var fileStorageMock = new Mock<IFileStorageService>();
            var emailServiceMock = new Mock<IEmailService>();
            var externalAuthValidatorMock = new Mock<IExternalAuthTokenValidator>();
            var config = CreateConfiguration();

            userManagerMock.Setup(m => m.FindByEmailAsync("psicologo@test.com"))
                .ReturnsAsync(new User { Email = "psicologo@test.com" });

            var service = new AuthService(
                userManagerMock.Object,
                roleManagerMock.Object,
                config,
                unitOfWorkMock.Object,
                fileStorageMock.Object,
                emailServiceMock.Object,
                externalAuthValidatorMock.Object);

            Func<Task> act = () => service.RegisterAsync(CreateValidPsychologistDto("123456"));

            await act.Should().ThrowAsync<BusinessException>()
                .WithMessage("Ya existe una cuenta registrada con este correo electrónico.");
        }

        [Fact]
        public async Task RegisterAsync_IdentityPasswordFailure_TranslatesErrorsToSpanish()
        {
            var userManagerMock = CreateUserManagerMock();
            var roleManagerMock = CreateRoleManagerMock();
            var unitOfWorkMock = new Mock<IUnitOfWork>();
            var fileStorageMock = new Mock<IFileStorageService>();
            var emailServiceMock = new Mock<IEmailService>();
            var externalAuthValidatorMock = new Mock<IExternalAuthTokenValidator>();
            var config = CreateConfiguration();

            userManagerMock.Setup(m => m.FindByEmailAsync(It.IsAny<string>())).ReturnsAsync((User?)null);
            userManagerMock.Setup(m => m.CreateAsync(It.IsAny<User>(), It.IsAny<string>()))
                .ReturnsAsync(IdentityResult.Failed(
                    new IdentityError { Code = nameof(IdentityErrorDescriber.PasswordRequiresUpper), Description = "Passwords must have at least one uppercase ('A'-'Z')." },
                    new IdentityError { Code = nameof(IdentityErrorDescriber.PasswordRequiresNonAlphanumeric), Description = "Passwords must have at least one non alphanumeric character." }));

            unitOfWorkMock.Setup(u => u.CreateExecutionStrategy()).Returns(new PassThroughExecutionStrategy());
            unitOfWorkMock.Setup(u => u.BeginTransactionAsync()).Returns(Task.CompletedTask);
            unitOfWorkMock.Setup(u => u.RollbackTransactionAsync()).Returns(Task.CompletedTask);

            var service = new AuthService(
                userManagerMock.Object,
                roleManagerMock.Object,
                config,
                unitOfWorkMock.Object,
                fileStorageMock.Object,
                emailServiceMock.Object,
                externalAuthValidatorMock.Object);

            Func<Task> act = () => service.RegisterAsync(CreateValidPsychologistDto("123456"));

            await act.Should().ThrowAsync<BusinessException>()
                .WithMessage("No se pudo crear la cuenta:*mayúscula*carácter especial*");
        }

        [Fact]
        public async Task RegisterAsync_CvUploadFailure_ThrowsSpanishBusinessException()
        {
            var userManagerMock = CreateUserManagerMock();
            var roleManagerMock = CreateRoleManagerMock();
            var unitOfWorkMock = new Mock<IUnitOfWork>();
            var fileStorageMock = new Mock<IFileStorageService>();
            var emailServiceMock = new Mock<IEmailService>();
            var externalAuthValidatorMock = new Mock<IExternalAuthTokenValidator>();
            var config = CreateConfiguration();

            userManagerMock.Setup(m => m.FindByEmailAsync(It.IsAny<string>())).ReturnsAsync((User?)null);
            userManagerMock.Setup(m => m.CreateAsync(It.IsAny<User>(), It.IsAny<string>())).ReturnsAsync(IdentityResult.Success);
            userManagerMock.Setup(m => m.AddToRoleAsync(It.IsAny<User>(), "Psychologist")).ReturnsAsync(IdentityResult.Success);
            roleManagerMock.Setup(m => m.RoleExistsAsync("Psychologist")).ReturnsAsync(true);

            var personRepoMock = new Mock<IGenericRepository<Person>>();
            personRepoMock.Setup(r => r.AddAsync(It.IsAny<Person>()))
                .Callback<Person>(p => p.Id = 42)
                .Returns(Task.CompletedTask);

            unitOfWorkMock.Setup(u => u.CreateExecutionStrategy()).Returns(new PassThroughExecutionStrategy());
            unitOfWorkMock.Setup(u => u.Repository<Person>()).Returns(personRepoMock.Object);
            unitOfWorkMock.Setup(u => u.CompleteAsync()).ReturnsAsync(1);
            unitOfWorkMock.Setup(u => u.BeginTransactionAsync()).Returns(Task.CompletedTask);
            unitOfWorkMock.Setup(u => u.RollbackTransactionAsync()).Returns(Task.CompletedTask);

            fileStorageMock.Setup(s => s.SaveFileAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>()))
                .ThrowsAsync(new IOException("Disk error"));

            var formFileMock = new Mock<IFormFile>();
            formFileMock.Setup(f => f.FileName).Returns("cv.pdf");
            formFileMock.Setup(f => f.OpenReadStream()).Returns(new MemoryStream(new byte[] { 1, 2, 3 }));

            var service = new AuthService(
                userManagerMock.Object,
                roleManagerMock.Object,
                config,
                unitOfWorkMock.Object,
                fileStorageMock.Object,
                emailServiceMock.Object,
                externalAuthValidatorMock.Object);

            Func<Task> act = () => service.RegisterAsync(CreateValidPsychologistDto("123456"), formFileMock.Object);

            await act.Should().ThrowAsync<BusinessException>()
                .WithMessage("No se pudo guardar tu hoja de vida (CV). Verifica el archivo e inténtalo nuevamente.");
        }

        [Fact]
        public void SpanishIdentityErrorDescriber_ReturnsSpanishMessages()
        {
            var describer = new SpanishIdentityErrorDescriber();

            describer.PasswordTooShort(6).Description.Should().Be("La contraseña debe tener al menos 6 caracteres.");
            describer.PasswordRequiresUpper().Description.Should().Contain("mayúscula");
            describer.PasswordRequiresLower().Description.Should().Contain("minúscula");
            describer.PasswordRequiresDigit().Description.Should().Contain("número");
            describer.PasswordRequiresNonAlphanumeric().Description.Should().Contain("carácter especial");
            describer.DuplicateEmail("a@b.com").Description.Should().Contain("ya está registrado");
        }

        private static RegisterDto CreateValidPsychologistDto(string? rethus) => new()
        {
            Email = "psicologo@test.com",
            Password = "Password123!",
            FirstName = "Carlos",
            LastName = "Gomez",
            Role = "Psychologist",
            Rethus = rethus
        };

        private static Mock<UserManager<User>> CreateUserManagerMock()
        {
            var store = new Mock<IUserStore<User>>();
            return new Mock<UserManager<User>>(
                store.Object, null!, null!, null!, null!, null!, null!, null!, null!);
        }

        private static Mock<RoleManager<IdentityRole>> CreateRoleManagerMock()
        {
            var store = new Mock<IRoleStore<IdentityRole>>();
            return new Mock<RoleManager<IdentityRole>>(
                store.Object, null!, null!, null!, null!);
        }

        private static IConfiguration CreateConfiguration()
        {
            return new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Jwt:Key"] = "SuperSecretTestKeyForTelePsyUnitTests123456!",
                    ["Jwt:Issuer"] = "TelePsyTest",
                    ["Jwt:Audience"] = "TelePsyTest"
                })
                .Build();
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
