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
    public class MatchingServiceTests
    {
        private readonly Mock<IUnitOfWork> _unitOfWorkMock = new();

        private void SetupRepositories(
            List<Psychologist> psychologists,
            List<Specialty>? specialties = null,
            List<Department>? departments = null,
            List<City>? cities = null,
            List<Review>? reviews = null,
            List<Appointment>? appointments = null,
            List<BlockedSlot>? blockedSlots = null)
        {
            specialties ??= new List<Specialty>();
            departments ??= new List<Department>();
            cities ??= new List<City>();
            reviews ??= new List<Review>();
            appointments ??= new List<Appointment>();
            blockedSlots ??= new List<BlockedSlot>();

            var psyRepo = new Mock<IGenericRepository<Psychologist>>();
            psyRepo.Setup(r => r.GetAsync(
                    It.IsAny<Expression<Func<Psychologist, bool>>>(),
                    It.IsAny<Func<IQueryable<Psychologist>, IOrderedQueryable<Psychologist>>>(),
                    It.IsAny<string>()))
                .ReturnsAsync((Expression<Func<Psychologist, bool>> filter, Func<IQueryable<Psychologist>, IOrderedQueryable<Psychologist>> _, string __) =>
                    filter == null ? psychologists : psychologists.Where(filter.Compile()).ToList());

            var specRepo = new Mock<IGenericRepository<Specialty>>();
            specRepo.Setup(r => r.GetAsync(
                    It.IsAny<Expression<Func<Specialty, bool>>>(),
                    It.IsAny<Func<IQueryable<Specialty>, IOrderedQueryable<Specialty>>>(),
                    It.IsAny<string>()))
                .ReturnsAsync((Expression<Func<Specialty, bool>> filter, Func<IQueryable<Specialty>, IOrderedQueryable<Specialty>> _, string __) =>
                    filter == null ? specialties : specialties.Where(filter.Compile()).ToList());
            specRepo.Setup(r => r.FindAsync(It.IsAny<Expression<Func<Specialty, bool>>>()))
                .ReturnsAsync((Expression<Func<Specialty, bool>> pred) => specialties.Where(pred.Compile()).ToList());

            var deptRepo = new Mock<IGenericRepository<Department>>();
            deptRepo.Setup(r => r.GetAllAsync()).ReturnsAsync(departments);
            deptRepo.Setup(r => r.GetByIdAsync(It.IsAny<int>()))
                .ReturnsAsync((int id) => departments.FirstOrDefault(d => d.Id == id)!);

            var cityRepo = new Mock<IGenericRepository<City>>();
            cityRepo.Setup(r => r.GetFirstOrDefaultAsync(
                    It.IsAny<Expression<Func<City, bool>>>(),
                    It.IsAny<string>()))
                .ReturnsAsync((Expression<Func<City, bool>> filter, string _) =>
                    cities.FirstOrDefault(filter.Compile())!);

            var reviewRepo = new Mock<IGenericRepository<Review>>();
            reviewRepo.Setup(r => r.FindAsync(It.IsAny<Expression<Func<Review, bool>>>()))
                .ReturnsAsync((Expression<Func<Review, bool>> pred) => reviews.Where(pred.Compile()).ToList());

            var apptRepo = new Mock<IGenericRepository<Appointment>>();
            apptRepo.Setup(r => r.FindAsync(It.IsAny<Expression<Func<Appointment, bool>>>()))
                .ReturnsAsync((Expression<Func<Appointment, bool>> pred) => appointments.Where(pred.Compile()).ToList());

            var blockedRepo = new Mock<IGenericRepository<BlockedSlot>>();
            blockedRepo.Setup(r => r.FindAsync(It.IsAny<Expression<Func<BlockedSlot, bool>>>()))
                .ReturnsAsync((Expression<Func<BlockedSlot, bool>> pred) => blockedSlots.Where(pred.Compile()).ToList());

            _unitOfWorkMock.Setup(u => u.Repository<Psychologist>()).Returns(psyRepo.Object);
            _unitOfWorkMock.Setup(u => u.Repository<Specialty>()).Returns(specRepo.Object);
            _unitOfWorkMock.Setup(u => u.Repository<Department>()).Returns(deptRepo.Object);
            _unitOfWorkMock.Setup(u => u.Repository<City>()).Returns(cityRepo.Object);
            _unitOfWorkMock.Setup(u => u.Repository<Review>()).Returns(reviewRepo.Object);
            _unitOfWorkMock.Setup(u => u.Repository<Appointment>()).Returns(apptRepo.Object);
            _unitOfWorkMock.Setup(u => u.Repository<BlockedSlot>()).Returns(blockedRepo.Object);
        }

        private static Psychologist CreatePsychologist(
            int id,
            string firstName,
            string city,
            string state,
            bool isVerified,
            bool isActive,
            List<Specialty> specialties,
            List<WorkSchedule> schedules,
            int experienceYears = 5)
        {
            return new Psychologist
            {
                Id = id,
                IsVerified = isVerified,
                IsActive = isActive,
                ExperienceYears = experienceYears,
                SessionRate = 120000,
                Specialization = specialties.FirstOrDefault()?.Name ?? "Psicología Clínica",
                Bio = "Bio profesional",
                University = "Universidad Nacional",
                LicenseNumber = $"LIC-{id}",
                Hobbies = string.Empty,
                Person = new Person
                {
                    Id = id,
                    FirstName = firstName,
                    LastName = "Test",
                    City = city,
                    State = state,
                    Country = "Colombia",
                    Gender = "Female",
                    PhoneNumber = "3000000000",
                    Address = "Calle 1",
                    UserId = $"user-{id}"
                },
                Specialties = specialties.Select(s => new PsychologistSpecialty
                {
                    PsychologistId = id,
                    SpecialtyId = s.Id,
                    Specialty = s,
                    IsActive = true
                }).ToList(),
                Therapies = new List<PsychologistTherapy>(),
                WorkSchedules = schedules,
                Appointments = new List<Appointment>(),
                Reviews = new List<Review>()
            };
        }

        private static List<WorkSchedule> BuildAllWeekSchedules(int psychologistId, TimeSpan start, TimeSpan end)
        {
            return Enum.GetValues<DayOfWeek>()
                .Select(day => new WorkSchedule
                {
                    PsychologistId = psychologistId,
                    DayOfWeek = day,
                    StartTime = start,
                    EndTime = end,
                    IsActive = true
                })
                .ToList();
        }

        [Fact]
        public async Task MatchPsychologistsAsync_ShouldExcludeUnverifiedAndInactivePsychologists()
        {
            var anxiety = new Specialty { Id = 1, Name = "Ansiedad", IsActive = true };
            var verified = CreatePsychologist(1, "Ana", "Bogotá", "Cundinamarca", true, true,
                new List<Specialty> { anxiety }, BuildAllWeekSchedules(1, new TimeSpan(8, 0, 0), new TimeSpan(12, 0, 0)));
            var unverified = CreatePsychologist(2, "Luis", "Bogotá", "Cundinamarca", false, true,
                new List<Specialty> { anxiety }, BuildAllWeekSchedules(2, new TimeSpan(8, 0, 0), new TimeSpan(12, 0, 0)));
            var inactive = CreatePsychologist(3, "Sofia", "Bogotá", "Cundinamarca", true, false,
                new List<Specialty> { anxiety }, BuildAllWeekSchedules(3, new TimeSpan(8, 0, 0), new TimeSpan(12, 0, 0)));

            SetupRepositories(new List<Psychologist> { verified, unverified, inactive }, new List<Specialty> { anxiety });
            var service = new MatchingService(_unitOfWorkMock.Object);

            var result = await service.MatchPsychologistsAsync(new MatchPsychologistsRequestDto
            {
                SpecialtyIds = new List<int> { 1 },
                PreferredTimeBands = new List<TimeSlotBand> { TimeSlotBand.Morning },
                AnyLocation = true
            }, CancellationToken.None);

            result.IsSuccess.Should().BeTrue();
            result.Data!.Items.Should().HaveCount(1);
            result.Data.Items[0].FirstName.Should().Be("Ana");
        }

        [Fact]
        public async Task MatchPsychologistsAsync_WithLocation_ShouldScoreExactMatchHighestAt100()
        {
            var anxiety = new Specialty { Id = 1, Name = "Ansiedad", IsActive = true };
            var couple = new Specialty { Id = 2, Name = "Terapia de Pareja", IsActive = true };
            var deptBogota = new Department { Id = 10, Name = "Cundinamarca" };
            var cityBogota = new City { Id = 100, Name = "Bogotá", DepartmentId = 10, Department = deptBogota };

            var perfectMatch = CreatePsychologist(1, "Camila", "Bogota", "Cundinamarca", true, true,
                new List<Specialty> { anxiety }, BuildAllWeekSchedules(1, new TimeSpan(18, 0, 0), new TimeSpan(21, 0, 0)));
            var otherCityMatch = CreatePsychologist(2, "Mateo", "Medellín", "Antioquia", true, true,
                new List<Specialty> { anxiety }, BuildAllWeekSchedules(2, new TimeSpan(18, 0, 0), new TimeSpan(21, 0, 0)));
            var wrongSpecialty = CreatePsychologist(3, "Elena", "Bogotá", "Cundinamarca", true, true,
                new List<Specialty> { couple }, BuildAllWeekSchedules(3, new TimeSpan(18, 0, 0), new TimeSpan(21, 0, 0)));

            SetupRepositories(
                new List<Psychologist> { otherCityMatch, wrongSpecialty, perfectMatch },
                specialties: new List<Specialty> { anxiety, couple },
                departments: new List<Department> { deptBogota },
                cities: new List<City> { cityBogota });

            var service = new MatchingService(_unitOfWorkMock.Object);
            var result = await service.MatchPsychologistsAsync(new MatchPsychologistsRequestDto
            {
                SpecialtyIds = new List<int> { 1 },
                PreferredTimeBands = new List<TimeSlotBand> { TimeSlotBand.Evening },
                DepartmentId = 10,
                CityId = 100,
                AnyLocation = false
            }, CancellationToken.None);

            result.IsSuccess.Should().BeTrue();
            result.Data!.IsFallbackMatch.Should().BeFalse();
            result.Data.Items.First().FirstName.Should().Be("Camila");
            result.Data.Items.First().MatchScore.Should().Be(100);
            result.Data.Items.First().MatchTier.Should().Be("Excellent");
            result.Data.Items.First().NextAvailableSlot.Should().NotBeNull();
            result.Data.Items.First().NextAvailableSlot!.Value.Should().BeAfter(DateTime.UtcNow.AddHours(1.9));
            result.Data.Items.First().NextAvailableSlot!.Value.Should().BeBefore(DateTime.UtcNow.AddDays(30.1));
        }

        [Fact]
        public async Task MatchPsychologistsAsync_OnlineMode_ShouldRedistributeLocationWeightTo100()
        {
            var anxiety = new Specialty { Id = 1, Name = "Ansiedad", IsActive = true };
            var psyInCali = CreatePsychologist(1, "Valentina", "Cali", "Valle del Cauca", true, true,
                new List<Specialty> { anxiety }, BuildAllWeekSchedules(1, new TimeSpan(10, 0, 0), new TimeSpan(14, 0, 0)));

            SetupRepositories(new List<Psychologist> { psyInCali }, specialties: new List<Specialty> { anxiety });
            var service = new MatchingService(_unitOfWorkMock.Object);

            // Schedule 10:00-14:00 overlaps both Morning and Afternoon
            var result = await service.MatchPsychologistsAsync(new MatchPsychologistsRequestDto
            {
                SpecialtyIds = new List<int> { 1 },
                PreferredTimeBands = new List<TimeSlotBand> { TimeSlotBand.Afternoon },
                AnyLocation = true
            }, CancellationToken.None);

            result.IsSuccess.Should().BeTrue();
            var match = result.Data!.Items.Single();
            match.MatchScore.Should().Be(100);
            match.AvailableTimeBands.Should().Contain(TimeSlotBand.Morning);
            match.AvailableTimeBands.Should().Contain(TimeSlotBand.Afternoon);
            match.MatchedCriteria.Should().Contain("Atención 100% online");
        }

        [Fact]
        public async Task MatchPsychologistsAsync_WhenNoCandidateMeetsThreshold_ShouldReturnFallbackResults()
        {
            var anxiety = new Specialty { Id = 1, Name = "Ansiedad", IsActive = true };
            var neuro = new Specialty { Id = 2, Name = "Neuropsicología", IsActive = true };
            var psyMorning = CreatePsychologist(1, "Carlos", "Cali", "Valle del Cauca", true, true,
                new List<Specialty> { neuro }, BuildAllWeekSchedules(1, new TimeSpan(7, 0, 0), new TimeSpan(11, 0, 0)));

            SetupRepositories(new List<Psychologist> { psyMorning }, specialties: new List<Specialty> { anxiety, neuro });
            var service = new MatchingService(_unitOfWorkMock.Object);

            var result = await service.MatchPsychologistsAsync(new MatchPsychologistsRequestDto
            {
                SpecialtyIds = new List<int> { 1 },
                PreferredTimeBands = new List<TimeSlotBand> { TimeSlotBand.Evening },
                AnyLocation = true
            }, CancellationToken.None);

            result.IsSuccess.Should().BeTrue();
            result.Data!.IsFallbackMatch.Should().BeTrue();
            result.Data.FallbackMessage.Should().NotBeNullOrWhiteSpace();
            result.Data.Items.Should().HaveCount(1);
            result.Data.Items[0].IsFallbackMatch.Should().BeTrue();
        }

        [Fact]
        public async Task MatchPsychologistsAsync_ShouldApplyPaginationCorrectly()
        {
            var anxiety = new Specialty { Id = 1, Name = "Ansiedad", IsActive = true };
            var psychologists = Enumerable.Range(1, 5)
                .Select(i => CreatePsychologist(i, $"Psy{i}", "Bogotá", "Cundinamarca", true, true,
                    new List<Specialty> { anxiety }, BuildAllWeekSchedules(i, new TimeSpan(8, 0, 0), new TimeSpan(12, 0, 0)), experienceYears: i))
                .ToList();

            SetupRepositories(psychologists, specialties: new List<Specialty> { anxiety });
            var service = new MatchingService(_unitOfWorkMock.Object);

            var result = await service.MatchPsychologistsAsync(new MatchPsychologistsRequestDto
            {
                SpecialtyIds = new List<int> { 1 },
                PreferredTimeBands = new List<TimeSlotBand> { TimeSlotBand.Morning },
                AnyLocation = true,
                PageNumber = 2,
                PageSize = 2
            }, CancellationToken.None);

            result.IsSuccess.Should().BeTrue();
            result.Data!.TotalCount.Should().Be(5);
            result.Data.TotalPages.Should().Be(3);
            result.Data.Items.Should().HaveCount(2);
            // Ordered by ExperienceYears descending on equal score/slot/rating -> Page 2 should have Psy3 and Psy2
            result.Data.Items[0].FirstName.Should().Be("Psy3");
            result.Data.Items[1].FirstName.Should().Be("Psy2");
        }

        [Fact]
        public async Task Validator_ShouldFailOnInvalidParameters()
        {
            var validator = new MatchPsychologistsRequestValidator();
            var invalidRequest = new MatchPsychologistsRequestDto
            {
                PageNumber = 0,
                PageSize = 100,
                DayPreference = "InvalidValue",
                SpecialtyIds = new List<int> { 1, 2, 3, 4, 5, 6 }
            };

            var validation = await validator.ValidateAsync(invalidRequest);

            validation.IsValid.Should().BeFalse();
            validation.Errors.Should().Contain(e => e.ErrorCode == "InvalidPageNumber");
            validation.Errors.Should().Contain(e => e.ErrorCode == "InvalidPageSize");
            validation.Errors.Should().Contain(e => e.ErrorCode == "InvalidDayPreference");
            validation.Errors.Should().Contain(e => e.ErrorCode == "TooManySpecialties");
        }
    }
}
