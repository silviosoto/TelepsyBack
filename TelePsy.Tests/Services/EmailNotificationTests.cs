using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Moq;
using Resend;
using TelePsy.BLL.Interfaces;
using TelePsy.BLL.Services;
using TelePsy.DAL.Repositories;
using TelePsy.Domain.DTOs;
using TelePsy.Domain.Entities;
using TelePsy.Domain.Enums;
using Xunit;

namespace TelePsy.Tests.Services
{
    public class EmailNotificationTests
    {
        private static Appointment BuildAppointment(int usedSessions = 0)
        {
            return new Appointment
            {
                Id = 42,
                PatientId = 1,
                PsychologistId = 2,
                TherapyId = 3,
                ScheduledTime = new DateTime(2026, 12, 20, 15, 0, 0, DateTimeKind.Utc),
                DurationMinutes = 45,
                Status = AppointmentStatus.Confirmed,
                Patient = new Patient
                {
                    Id = 1,
                    Person = new Person
                    {
                        FirstName = "Ana",
                        LastName = "Gomez",
                        UserId = "patient-user-1",
                        User = new User { Id = "patient-user-1", Email = "ana@telepsy.co" }
                    }
                },
                Psychologist = new Psychologist
                {
                    Id = 2,
                    Person = new Person
                    {
                        FirstName = "Laura",
                        LastName = "Perez",
                        UserId = "psych-user-1",
                        User = new User { Id = "psych-user-1", Email = "laura@telepsy.co" }
                    }
                },
                Therapy = new Therapy { Id = 3, Name = "Terapia Individual" },
                SessionPackageId = usedSessions > 0 ? 10 : null,
                SessionPackage = usedSessions > 0 ? new SessionPackage { Id = 10, TotalSessions = 4, UsedSessions = usedSessions, IsActive = true } : null
            };
        }

        private static IConfiguration BuildConfiguration()
        {
            return new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Resend:FromEmail"] = "no-reply@telepsy.co",
                    ["FrontendUrl"] = "https://telepsy.co"
                })
                .Build();
        }

        [Fact]
        public async Task SendAppointmentChangeNotificationAsync_WhenRoleIsBoth_SendsToPsychologistAndPatient()
        {
            var sentMessages = new List<EmailMessage>();
            var resendMock = new Mock<IResend>();
            resendMock
                .Setup(r => r.EmailSendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
                .Callback<EmailMessage, CancellationToken>((msg, _) => sentMessages.Add(msg))
                .Returns(Task.FromResult<ResendResponse<Guid>>(null!));

            var service = new EmailService(resendMock.Object, BuildConfiguration());
            var appointment = BuildAppointment();

            await service.SendAppointmentChangeNotificationAsync(appointment, "Cita Cancelada", "Both");

            sentMessages.Should().HaveCount(2);
            sentMessages.SelectMany(m => m.To).Should().BeEquivalentTo(new[]
            {
                "laura@telepsy.co",
                "ana@telepsy.co"
            });
        }

        [Fact]
        public async Task SendAppointmentChangeNotificationAsync_WhenRoleIsPsychologist_SendsOnlyToPatient()
        {
            var sentMessages = new List<EmailMessage>();
            var resendMock = new Mock<IResend>();
            resendMock
                .Setup(r => r.EmailSendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
                .Callback<EmailMessage, CancellationToken>((msg, _) => sentMessages.Add(msg))
                .Returns(Task.FromResult<ResendResponse<Guid>>(null!));

            var service = new EmailService(resendMock.Object, BuildConfiguration());
            var appointment = BuildAppointment();

            await service.SendAppointmentChangeNotificationAsync(appointment, "Cita Completada", "Psychologist");

            sentMessages.Should().HaveCount(1);
            sentMessages[0].To.Should().ContainSingle("ana@telepsy.co");
        }

        [Fact]
        public async Task SendAppointmentChangeNotificationAsync_WhenRoleIsPatient_SendsOnlyToPsychologist()
        {
            var sentMessages = new List<EmailMessage>();
            var resendMock = new Mock<IResend>();
            resendMock
                .Setup(r => r.EmailSendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
                .Callback<EmailMessage, CancellationToken>((msg, _) => sentMessages.Add(msg))
                .Returns(Task.FromResult<ResendResponse<Guid>>(null!));

            var service = new EmailService(resendMock.Object, BuildConfiguration());
            var appointment = BuildAppointment();

            await service.SendAppointmentChangeNotificationAsync(appointment, "Cita Cancelada", "Patient");

            sentMessages.Should().HaveCount(1);
            sentMessages[0].To.Should().ContainSingle("laura@telepsy.co");
        }

        [Fact]
        public async Task SendPaymentConfirmationAsync_ForActivePackageRedemption_UsesPackageCopyAndFrontendUrl()
        {
            EmailMessage? captured = null;
            var resendMock = new Mock<IResend>();
            resendMock
                .Setup(r => r.EmailSendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
                .Callback<EmailMessage, CancellationToken>((msg, _) => captured = msg)
                .Returns(Task.FromResult<ResendResponse<Guid>>(null!));

            var service = new EmailService(resendMock.Object, BuildConfiguration());
            var appointment = BuildAppointment(usedSessions: 2);

            await service.SendPaymentConfirmationAsync(appointment);

            captured.Should().NotBeNull();
            captured!.To.Should().ContainSingle("ana@telepsy.co");
            captured.HtmlBody.Should().Contain("paquete activo");
            captured.HtmlBody.Should().Contain("https://telepsy.co/session/42");
        }

        [Fact]
        public async Task CancelAppointmentAsync_NotifiesBothParties()
        {
            var appointment = BuildAppointment();
            var appointmentRepo = new Mock<IGenericRepository<Appointment>>();
            appointmentRepo
                .Setup(r => r.GetFirstOrDefaultAsync(
                    It.IsAny<Expression<Func<Appointment, bool>>>(),
                    It.IsAny<string>()))
                .ReturnsAsync(appointment);

            var unitOfWork = new Mock<IUnitOfWork>();
            unitOfWork.Setup(u => u.Repository<Appointment>()).Returns(appointmentRepo.Object);
            unitOfWork.Setup(u => u.CompleteAsync()).ReturnsAsync(1);

            var emailService = new Mock<IEmailService>();
            var videoService = new Mock<IVideoService>();
            var service = new AppointmentService(unitOfWork.Object, emailService.Object, videoService.Object);

            await service.CancelAppointmentAsync(appointment.Id);

            appointment.Status.Should().Be(AppointmentStatus.Cancelled);
            emailService.Verify(
                e => e.SendAppointmentChangeNotificationAsync(appointment, "Cita Cancelada", "Both"),
                Times.Once);
        }

        [Fact]
        public async Task RescheduleAppointmentAsync_NotifiesBothParties()
        {
            var appointment = BuildAppointment();
            var appointmentRepo = new Mock<IGenericRepository<Appointment>>();
            appointmentRepo
                .SetupSequence(r => r.GetFirstOrDefaultAsync(
                    It.IsAny<Expression<Func<Appointment, bool>>>(),
                    It.IsAny<string>()))
                .ReturnsAsync(appointment)
                .ReturnsAsync((Appointment?)null);

            var unitOfWork = new Mock<IUnitOfWork>();
            unitOfWork.Setup(u => u.Repository<Appointment>()).Returns(appointmentRepo.Object);
            unitOfWork.Setup(u => u.CompleteAsync()).ReturnsAsync(1);

            var emailService = new Mock<IEmailService>();
            var videoService = new Mock<IVideoService>();
            var service = new AppointmentService(unitOfWork.Object, emailService.Object, videoService.Object);

            var newDate = DateTime.UtcNow.AddDays(3);
            await service.RescheduleAppointmentAsync(appointment.Id, newDate);

            appointment.ScheduledTime.Should().Be(newDate);
            emailService.Verify(
                e => e.SendAppointmentChangeNotificationAsync(appointment, "Cita Reagendada", "Both"),
                Times.Once);
        }

        [Fact]
        public async Task InitiateBookingAsync_WithActivePackage_SendsEmailsToPsychologistAndPatient()
        {
            var person = new Person
            {
                Id = 10,
                UserId = "patient-user-1",
                FirstName = "Ana",
                LastName = "Gomez",
                User = new User { Id = "patient-user-1", Email = "ana@telepsy.co" }
            };
            var patient = new Patient { Id = 1, PersonId = 10, Person = person };
            var psychologist = new Psychologist
            {
                Id = 2,
                SessionRate = 100000,
                Person = new Person
                {
                    FirstName = "Laura",
                    LastName = "Perez",
                    UserId = "psych-user-1",
                    User = new User { Id = "psych-user-1", Email = "laura@telepsy.co" }
                }
            };
            var activePackage = new SessionPackage
            {
                Id = 10,
                PatientId = 1,
                PsychologistId = 2,
                TherapyId = 3,
                TotalSessions = 4,
                UsedSessions = 1,
                IsActive = true
            };
            var confirmedAppointment = BuildAppointment(usedSessions: 2);

            var personRepo = new Mock<IGenericRepository<Person>>();
            personRepo.Setup(r => r.GetAsync(It.IsAny<Expression<Func<Person, bool>>>(), null!, ""))
                .ReturnsAsync(new[] { person });

            var patientRepo = new Mock<IGenericRepository<Patient>>();
            patientRepo.Setup(r => r.GetAsync(It.IsAny<Expression<Func<Patient, bool>>>(), null!, ""))
                .ReturnsAsync(new[] { patient });

            var appointmentRepo = new Mock<IGenericRepository<Appointment>>();
            appointmentRepo.Setup(r => r.GetAsync(It.IsAny<Expression<Func<Appointment, bool>>>(), null!, ""))
                .ReturnsAsync(Array.Empty<Appointment>());
            appointmentRepo.Setup(r => r.AddAsync(It.IsAny<Appointment>()))
                .Callback<Appointment>(a => a.Id = confirmedAppointment.Id)
                .Returns(Task.CompletedTask);
            appointmentRepo.Setup(r => r.GetFirstOrDefaultAsync(
                    It.IsAny<Expression<Func<Appointment, bool>>>(),
                    It.Is<string>(includes => includes.Contains("Patient.Person.User") && includes.Contains("Psychologist.Person.User"))))
                .ReturnsAsync(confirmedAppointment);

            var psyTherapyRepo = new Mock<IGenericRepository<PsychologistTherapy>>();
            psyTherapyRepo.Setup(r => r.GetFirstOrDefaultAsync(It.IsAny<Expression<Func<PsychologistTherapy, bool>>>(), ""))
                .ReturnsAsync(new PsychologistTherapy { PsychologistId = 2, TherapyId = 3, Rate = 100000, IsActive = true });

            var packageRepo = new Mock<IGenericRepository<SessionPackage>>();
            packageRepo.Setup(r => r.GetAsync(It.IsAny<Expression<Func<SessionPackage, bool>>>(), null!, ""))
                .ReturnsAsync(new[] { activePackage });

            var psyRepo = new Mock<IGenericRepository<Psychologist>>();
            psyRepo.Setup(r => r.GetFirstOrDefaultAsync(It.IsAny<Expression<Func<Psychologist, bool>>>(), It.IsAny<string>()))
                .ReturnsAsync(psychologist);

            var unitOfWork = new Mock<IUnitOfWork>();
            unitOfWork.Setup(u => u.Repository<Person>()).Returns(personRepo.Object);
            unitOfWork.Setup(u => u.Repository<Patient>()).Returns(patientRepo.Object);
            unitOfWork.Setup(u => u.Repository<Appointment>()).Returns(appointmentRepo.Object);
            unitOfWork.Setup(u => u.Repository<PsychologistTherapy>()).Returns(psyTherapyRepo.Object);
            unitOfWork.Setup(u => u.Repository<SessionPackage>()).Returns(packageRepo.Object);
            unitOfWork.Setup(u => u.Repository<Psychologist>()).Returns(psyRepo.Object);
            unitOfWork.Setup(u => u.CompleteAsync()).ReturnsAsync(1);

            var emailService = new Mock<IEmailService>();
            var videoService = new Mock<IVideoService>();
            videoService.Setup(v => v.GenerateMeetingLinkAsync(It.IsAny<Appointment>()))
                .ReturnsAsync("https://meeting.daily.co/session-42");

            var service = new AppointmentService(unitOfWork.Object, emailService.Object, videoService.Object);

            var result = await service.InitiateBookingAsync("patient-user-1", new InitiateBookingDto
            {
                PsychologistId = 2,
                TherapyId = 3,
                ScheduledTime = DateTime.UtcNow.AddDays(2)
            });

            result.AppointmentId.Should().Be(confirmedAppointment.Id);
            activePackage.UsedSessions.Should().Be(2);
            emailService.Verify(e => e.SendAppointmentNotificationAsync(confirmedAppointment), Times.Once);
            emailService.Verify(e => e.SendPaymentConfirmationAsync(confirmedAppointment), Times.Once);
        }
    }
}
