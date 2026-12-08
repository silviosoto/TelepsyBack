using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using TelePsy.BLL.Services;
using TelePsy.BLL.Validators;
using TelePsy.DAL.Repositories;
using TelePsy.Domain.DTOs;
using TelePsy.Domain.Entities;
using TelePsy.Domain.Enums;
using Xunit;

namespace TelePsy.Tests.Services
{
    public class ReviewServiceTests
    {
        private readonly Mock<IUnitOfWork> _unitOfWorkMock;
        private readonly ReviewService _service;

        public ReviewServiceTests()
        {
            _unitOfWorkMock = new Mock<IUnitOfWork>();
            _service = new ReviewService(_unitOfWorkMock.Object);
        }

        [Fact]
        public async Task CreateReviewAsync_ValidAnonymousReview_CreatesReviewAndHidesPatientInitials()
        {
            // Arrange
            var userId = "user-patient-1";
            var patient = new Patient
            {
                Id = 10,
                Person = new Person { FirstName = "Camila", LastName = "Rodríguez", UserId = userId }
            };
            var appointment = new Appointment
            {
                Id = 55,
                PatientId = 10,
                PsychologistId = 7,
                Status = AppointmentStatus.Completed,
                Therapy = new Therapy { Id = 2, Name = "Terapia Individual" }
            };

            SetupRepositories(patient, appointment, existingReview: null);

            var dto = new CreateReviewDto
            {
                AppointmentId = 55,
                Rating = 5,
                Comment = "  Excelente escucha y empatía.  ",
                IsAnonymous = true
            };

            // Act
            var result = await _service.CreateReviewAsync(userId, dto, CancellationToken.None);

            // Assert
            result.Should().NotBeNull();
            result.AppointmentId.Should().Be(55);
            result.PsychologistId.Should().Be(7);
            result.Rating.Should().Be(5);
            result.Comment.Should().Be("Excelente escucha y empatía.");
            result.IsAnonymous.Should().BeTrue();
            result.AuthorDisplayName.Should().Be("Paciente Verificado");
            result.AuthorInitials.Should().Be("PV");
            result.TherapyName.Should().Be("Terapia Individual");

            _unitOfWorkMock.Verify(u => u.CompleteAsync(), Times.Once);
        }

        [Fact]
        public async Task CreateReviewAsync_WithInitialsVisible_FormatsPatientInitialsOnly()
        {
            // Arrange
            var userId = "user-patient-2";
            var patient = new Patient
            {
                Id = 12,
                Person = new Person { FirstName = "andrés", LastName = "martínez", UserId = userId }
            };
            var appointment = new Appointment
            {
                Id = 60,
                PatientId = 12,
                PsychologistId = 8,
                Status = AppointmentStatus.Completed
            };

            SetupRepositories(patient, appointment, existingReview: null);

            var dto = new CreateReviewDto
            {
                AppointmentId = 60,
                Rating = 4,
                Comment = null,
                IsAnonymous = false
            };

            // Act
            var result = await _service.CreateReviewAsync(userId, dto);

            // Assert
            result.Rating.Should().Be(4);
            result.Comment.Should().BeNull();
            result.IsAnonymous.Should().BeFalse();
            result.AuthorDisplayName.Should().Be("A. M.");
            result.AuthorInitials.Should().Be("AM");
        }

        [Theory]
        [InlineData(0)]
        [InlineData(6)]
        [InlineData(-1)]
        public async Task CreateReviewAsync_InvalidRating_Throws422(int invalidRating)
        {
            var dto = new CreateReviewDto
            {
                AppointmentId = 1,
                Rating = invalidRating,
                IsAnonymous = true
            };

            var act = () => _service.CreateReviewAsync("user-1", dto);

            var ex = await act.Should().ThrowAsync<ReviewDomainException>();
            ex.Which.Code.Should().Be("InvalidRating");
            ex.Which.StatusCode.Should().Be(422);
        }

        [Fact]
        public async Task CreateReviewAsync_AppointmentBelongsToAnotherPatient_Throws403()
        {
            var userId = "user-other";
            var patient = new Patient { Id = 99, Person = new Person { FirstName = "Otro", LastName = "Paciente", UserId = userId } };
            var appointment = new Appointment { Id = 55, PatientId = 10, PsychologistId = 7, Status = AppointmentStatus.Completed };

            SetupRepositories(patient, appointment, existingReview: null);

            var dto = new CreateReviewDto { AppointmentId = 55, Rating = 5 };

            var act = () => _service.CreateReviewAsync(userId, dto);

            var ex = await act.Should().ThrowAsync<ReviewDomainException>();
            ex.Which.Code.Should().Be("ForbiddenAppointment");
            ex.Which.StatusCode.Should().Be(403);
        }

        [Theory]
        [InlineData(AppointmentStatus.Pending)]
        [InlineData(AppointmentStatus.Confirmed)]
        [InlineData(AppointmentStatus.Cancelled)]
        [InlineData(AppointmentStatus.NoShow)]
        public async Task CreateReviewAsync_AppointmentNotCompleted_Throws422(AppointmentStatus status)
        {
            var userId = "user-1";
            var patient = new Patient { Id = 10, Person = new Person { FirstName = "Ana", LastName = "Gómez", UserId = userId } };
            var appointment = new Appointment { Id = 55, PatientId = 10, PsychologistId = 7, Status = status };

            SetupRepositories(patient, appointment, existingReview: null);

            var dto = new CreateReviewDto { AppointmentId = 55, Rating = 5 };

            var act = () => _service.CreateReviewAsync(userId, dto);

            var ex = await act.Should().ThrowAsync<ReviewDomainException>();
            ex.Which.Code.Should().Be("AppointmentNotCompleted");
            ex.Which.StatusCode.Should().Be(422);
        }

        [Fact]
        public async Task CreateReviewAsync_DuplicateReviewForAppointment_Throws409()
        {
            var userId = "user-1";
            var patient = new Patient { Id = 10, Person = new Person { FirstName = "Ana", LastName = "Gómez", UserId = userId } };
            var existing = new Review { Id = 1, AppointmentId = 55, PatientId = 10, PsychologistId = 7, Rating = 5 };
            var appointment = new Appointment { Id = 55, PatientId = 10, PsychologistId = 7, Status = AppointmentStatus.Completed, Review = existing };

            SetupRepositories(patient, appointment, existingReview: existing);

            var dto = new CreateReviewDto { AppointmentId = 55, Rating = 4 };

            var act = () => _service.CreateReviewAsync(userId, dto);

            var ex = await act.Should().ThrowAsync<ReviewDomainException>();
            ex.Which.Code.Should().Be("ReviewAlreadyExists");
            ex.Which.StatusCode.Should().Be(409);
        }

        [Fact]
        public async Task GetPsychologistReviewsAsync_ComputesAverageDistributionAndPagination()
        {
            // Arrange
            var reviews = new List<Review>
            {
                new Review
                {
                    Id = 3, AppointmentId = 30, PsychologistId = 7, Rating = 5, Comment = "Muy buena", IsAnonymous = true,
                    CreatedAt = new DateTime(2026, 12, 7, 15, 0, 0, DateTimeKind.Utc),
                    Patient = new Patient { Person = new Person { FirstName = "Laura", LastName = "Díaz" } },
                    Appointment = new Appointment { Therapy = new Therapy { Name = "Terapia de Pareja" } }
                },
                new Review
                {
                    Id = 2, AppointmentId = 20, PsychologistId = 7, Rating = 4, Comment = "Recomendada", IsAnonymous = false,
                    CreatedAt = new DateTime(2026, 12, 6, 15, 0, 0, DateTimeKind.Utc),
                    Patient = new Patient { Person = new Person { FirstName = "Carlos", LastName = "Ruiz" } },
                    Appointment = new Appointment { Therapy = new Therapy { Name = "Terapia Individual" } }
                },
                new Review
                {
                    Id = 1, AppointmentId = 10, PsychologistId = 7, Rating = 5, Comment = null, IsAnonymous = true,
                    CreatedAt = new DateTime(2026, 12, 5, 15, 0, 0, DateTimeKind.Utc),
                    Patient = new Patient { Person = new Person { FirstName = "Sofía", LastName = "Vega" } }
                }
            };

            var reviewRepoMock = new Mock<IGenericRepository<Review>>();
            reviewRepoMock.Setup(r => r.GetAsync(
                It.IsAny<Expression<Func<Review, bool>>>(),
                It.IsAny<Func<IQueryable<Review>, IOrderedQueryable<Review>>>(),
                It.IsAny<string>()))
                .ReturnsAsync(reviews);

            _unitOfWorkMock.Setup(u => u.Repository<Review>()).Returns(reviewRepoMock.Object);

            // Act
            var page1 = await _service.GetPsychologistReviewsAsync(7, pageNumber: 1, pageSize: 2);

            // Assert
            page1.PsychologistId.Should().Be(7);
            page1.TotalCount.Should().Be(3);
            page1.AverageRating.Should().Be(4.7);
            page1.TotalPages.Should().Be(2);
            page1.PageNumber.Should().Be(1);
            page1.PageSize.Should().Be(2);
            page1.RatingDistribution[5].Should().Be(2);
            page1.RatingDistribution[4].Should().Be(1);
            page1.RatingDistribution[3].Should().Be(0);
            page1.Items.Should().HaveCount(2);
            page1.Items[0].AuthorDisplayName.Should().Be("Paciente Verificado");
            page1.Items[1].AuthorDisplayName.Should().Be("C. R.");
        }

        [Fact]
        public async Task GetAppointmentReviewEligibilityAsync_CompletedWithoutReview_ReturnsCanReviewTrue()
        {
            var userId = "user-1";
            var patient = new Patient { Id = 10, Person = new Person { FirstName = "Ana", LastName = "Gómez", UserId = userId } };
            var appointment = new Appointment
            {
                Id = 55,
                PatientId = 10,
                PsychologistId = 7,
                Status = AppointmentStatus.Completed,
                Psychologist = new Psychologist { Person = new Person { FirstName = "Dra. Sofía", LastName = "Méndez" } },
                Therapy = new Therapy { Name = "Terapia Individual" }
            };

            SetupRepositories(patient, appointment, existingReview: null);

            var eligibility = await _service.GetAppointmentReviewEligibilityAsync(55, userId);

            eligibility.CanReview.Should().BeTrue();
            eligibility.HasReview.Should().BeFalse();
            eligibility.PsychologistName.Should().Be("Dra. Sofía Méndez");
            eligibility.TherapyName.Should().Be("Terapia Individual");
        }

        [Fact]
        public void CreateReviewDtoValidator_RejectsOutOfRangeRatingAndLongComment()
        {
            var validator = new CreateReviewDtoValidator();

            var result = validator.Validate(new CreateReviewDto
            {
                AppointmentId = 0,
                Rating = 6,
                Comment = new string('a', 1001)
            });

            result.IsValid.Should().BeFalse();
            result.Errors.Should().Contain(e => e.PropertyName == nameof(CreateReviewDto.AppointmentId));
            result.Errors.Should().Contain(e => e.PropertyName == nameof(CreateReviewDto.Rating));
            result.Errors.Should().Contain(e => e.PropertyName == nameof(CreateReviewDto.Comment));
        }

        private void SetupRepositories(Patient? patient, Appointment? appointment, Review? existingReview)
        {
            var patientRepoMock = new Mock<IGenericRepository<Patient>>();
            patientRepoMock.Setup(r => r.GetFirstOrDefaultAsync(
                It.IsAny<Expression<Func<Patient, bool>>>(),
                It.IsAny<string>()))
                .ReturnsAsync(patient!);

            var appointmentRepoMock = new Mock<IGenericRepository<Appointment>>();
            appointmentRepoMock.Setup(r => r.GetFirstOrDefaultAsync(
                It.IsAny<Expression<Func<Appointment, bool>>>(),
                It.IsAny<string>()))
                .ReturnsAsync(appointment!);

            var reviewRepoMock = new Mock<IGenericRepository<Review>>();
            reviewRepoMock.Setup(r => r.GetFirstOrDefaultAsync(
                It.IsAny<Expression<Func<Review, bool>>>(),
                It.IsAny<string>()))
                .ReturnsAsync(existingReview!);
            reviewRepoMock.Setup(r => r.AddAsync(It.IsAny<Review>())).Returns(Task.CompletedTask);

            _unitOfWorkMock.Setup(u => u.Repository<Patient>()).Returns(patientRepoMock.Object);
            _unitOfWorkMock.Setup(u => u.Repository<Appointment>()).Returns(appointmentRepoMock.Object);
            _unitOfWorkMock.Setup(u => u.Repository<Review>()).Returns(reviewRepoMock.Object);
            _unitOfWorkMock.Setup(u => u.CompleteAsync()).ReturnsAsync(1);
        }
    }
}

