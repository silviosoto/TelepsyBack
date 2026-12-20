using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using TelePsy.BLL.Services;
using TelePsy.DAL.Repositories;
using TelePsy.Domain.Entities;
using TelePsy.Domain.Enums;
using Xunit;

namespace TelePsy.Tests.Services
{
    public class InvoiceServiceTests
    {
        private readonly Mock<IUnitOfWork> _unitOfWorkMock;
        private readonly InvoiceService _service;

         public InvoiceServiceTests()
        {
            _unitOfWorkMock = new Mock<IUnitOfWork>();
            _service = new InvoiceService(_unitOfWorkMock.Object);
        }

        [Fact]
        public async Task GeneratePatientInvoiceAsync_ValidPayment_CreatesInvoiceAndLinksToPayment()
        {
            // Arrange
            int paymentId = 1;
            var payment = new Payment
            {
                Id = paymentId,
                Amount = 150000,
                AppointmentId = 10,
                PatientInvoiceId = null
            };

            var appointment = new Appointment
            {
                Id = 10,
                PatientId = 5
            };

            var paymentRepoMock = new Mock<IGenericRepository<Payment>>();
            paymentRepoMock.Setup(r => r.GetByIdAsync(paymentId)).ReturnsAsync(payment);

            var appointmentRepoMock = new Mock<IGenericRepository<Appointment>>();
            appointmentRepoMock.Setup(r => r.GetByIdAsync(10)).ReturnsAsync(appointment);

            var invoiceRepoMock = new Mock<IGenericRepository<Invoice>>();

            _unitOfWorkMock.Setup(u => u.Repository<Payment>()).Returns(paymentRepoMock.Object);
            _unitOfWorkMock.Setup(u => u.Repository<Appointment>()).Returns(appointmentRepoMock.Object);
            _unitOfWorkMock.Setup(u => u.Repository<Invoice>()).Returns(invoiceRepoMock.Object);

            // Act
            var result = await _service.GeneratePatientInvoiceAsync(paymentId);

            // Assert
            result.Should().NotBeNull();
            result.TotalAmount.Should().Be(150000);
            result.PatientId.Should().Be(5);
            result.Type.Should().Be(InvoiceType.ClientPurchase);
            
            invoiceRepoMock.Verify(r => r.AddAsync(It.IsAny<Invoice>()), Times.Once);
            paymentRepoMock.Verify(r => r.Update(payment), Times.Once);
            _unitOfWorkMock.Verify(u => u.CompleteAsync(), Times.Exactly(2));
            payment.PatientInvoiceId.Should().NotBeNull();
        }

        [Fact]
        public async Task GeneratePsychologistPayoutAsync_ValidAppointments_CalculatesCorrectPayout()
        {
            // Arrange
            int psychologistId = 1;
            var apptIds = new List<int> { 1, 2 };
            
            var psychologistAppointments = new List<Appointment>
            {
                new Appointment { Id = 1, PsychologistId = psychologistId, PatientJoinedAt = DateTime.UtcNow, PsychologistJoinedAt = DateTime.UtcNow, Payment = new Payment { Amount = 100000 } },
                new Appointment { Id = 2, PsychologistId = psychologistId, PatientJoinedAt = DateTime.UtcNow, PsychologistJoinedAt = DateTime.UtcNow, Payment = new Payment { Amount = 200000 } }
            };

            var configData = new GlobalConfiguration { Key = "CommissionRate", Value = "0.20" };

            var apptRepoMock = new Mock<IGenericRepository<Appointment>>();
            apptRepoMock.Setup(r => r.GetAsync(
                It.IsAny<Expression<Func<Appointment, bool>>>(), 
                It.IsAny<Func<IQueryable<Appointment>, IOrderedQueryable<Appointment>>>(), 
                It.IsAny<string>()))
                .ReturnsAsync(() => new List<Appointment>(psychologistAppointments));
            
            var configRepoMock = new Mock<IGenericRepository<GlobalConfiguration>>();
            configRepoMock.Setup(r => r.GetAsync(
                It.IsAny<Expression<Func<GlobalConfiguration, bool>>>(), 
                It.IsAny<Func<IQueryable<GlobalConfiguration>, IOrderedQueryable<GlobalConfiguration>>>(), 
                It.IsAny<string>()))
                .ReturnsAsync(new List<GlobalConfiguration> { configData });

            var invoiceRepoMock = new Mock<IGenericRepository<Invoice>>();

            _unitOfWorkMock.Setup(u => u.Repository<Appointment>()).Returns(apptRepoMock.Object);
            _unitOfWorkMock.Setup(u => u.Repository<GlobalConfiguration>()).Returns(configRepoMock.Object);
            _unitOfWorkMock.Setup(u => u.Repository<Invoice>()).Returns(invoiceRepoMock.Object);

            // Act
            var result = await _service.GeneratePsychologistPayoutAsync(psychologistId, apptIds);

            // Assert
            result.Should().NotBeNull();
            result.TotalAmount.Should().Be(240000);
            result.Details.Count.Should().Be(2);
            result.Type.Should().Be(InvoiceType.PsychologistPayout);
            
            _unitOfWorkMock.Verify(u => u.CompleteAsync(), Times.Once);
        }

        [Fact]
        public async Task GeneratePsychologistPayoutAsync_MissingAttendance_ThrowsException()
        {
            // Arrange
            var psychologistId = 1;
            var apptIds = new List<int> { 1 };

            var psychologistAppointments = new List<Appointment>
            {
                new Appointment
                {
                    Id = 1,
                    PsychologistId = psychologistId,
                    PatientJoinedAt = DateTime.UtcNow,
                    PsychologistJoinedAt = null,
                    Payment = new Payment { Amount = 100000 }
                }
            };

            var apptRepoMock = new Mock<IGenericRepository<Appointment>>();
            apptRepoMock.Setup(r => r.GetAsync(
                It.IsAny<Expression<Func<Appointment, bool>>>(),
                It.IsAny<Func<IQueryable<Appointment>, IOrderedQueryable<Appointment>>>(),
                It.IsAny<string>()))
                .ReturnsAsync(() => new List<Appointment>(psychologistAppointments));

            var configRepoMock = new Mock<IGenericRepository<GlobalConfiguration>>();
            configRepoMock.Setup(r => r.GetAsync(
                It.IsAny<Expression<Func<GlobalConfiguration, bool>>>(),
                It.IsAny<Func<IQueryable<GlobalConfiguration>, IOrderedQueryable<GlobalConfiguration>>>(),
                It.IsAny<string>()))
                .ReturnsAsync(new List<GlobalConfiguration> { new GlobalConfiguration { Key = "CommissionRate", Value = "0.20" } });

            _unitOfWorkMock.Setup(u => u.Repository<Appointment>()).Returns(apptRepoMock.Object);
            _unitOfWorkMock.Setup(u => u.Repository<GlobalConfiguration>()).Returns(configRepoMock.Object);
            _unitOfWorkMock.Setup(u => u.Repository<Invoice>()).Returns(new Mock<IGenericRepository<Invoice>>().Object);

            // Act
            Func<Task> act = async () => await _service.GeneratePsychologistPayoutAsync(psychologistId, apptIds);

            // Assert
            await act.Should().ThrowAsync<Exception>()
                .WithMessage("*asistencia confirmada del paciente y del psicólogo*");
        }

        [Fact]
        public async Task GeneratePsychologistPayoutAsync_PackageAndAuditMetadata_StoresProcessorAndPerSessionPrice()
        {
            // Arrange
            int psychologistId = 7;
            var package = new SessionPackage
            {
                Id = 3,
                TotalSessions = 4,
                OriginalTotalAmount = 400000m,
                DiscountPercentage = 0.05m,
                FinalAmount = 380000m,
                IsActive = true
            };

            var appointments = new List<Appointment>
            {
                new Appointment
                {
                    Id = 101,
                    PsychologistId = psychologistId,
                    PatientJoinedAt = DateTime.UtcNow,
                    PsychologistJoinedAt = DateTime.UtcNow,
                    Rate = 100000m,
                    SessionPackageId = package.Id,
                    SessionPackage = package,
                    Payment = null, // 2nd session redeemed from active package
                    Therapy = new Therapy { Id = 1, Name = "Terapia Individual" }
                }
            };

            var apptRepoMock = new Mock<IGenericRepository<Appointment>>();
            apptRepoMock.Setup(r => r.GetAsync(
                It.IsAny<Expression<Func<Appointment, bool>>>(),
                It.IsAny<Func<IQueryable<Appointment>, IOrderedQueryable<Appointment>>>(),
                It.IsAny<string>()))
                .ReturnsAsync(appointments);

            var configRepoMock = new Mock<IGenericRepository<GlobalConfiguration>>();
            configRepoMock.Setup(r => r.GetAsync(
                It.IsAny<Expression<Func<GlobalConfiguration, bool>>>(),
                It.IsAny<Func<IQueryable<GlobalConfiguration>, IOrderedQueryable<GlobalConfiguration>>>(),
                It.IsAny<string>()))
                .ReturnsAsync(new List<GlobalConfiguration> { new GlobalConfiguration { Key = "CommissionRate", Value = "0.30" } });

            var psychologistRepoMock = new Mock<IGenericRepository<Psychologist>>();
            psychologistRepoMock.Setup(r => r.GetByIdAsync(psychologistId))
                .ReturnsAsync(new Psychologist { Id = psychologistId, PaymentAccount = "Bancolombia Ahorros 1234" });

            var invoiceRepoMock = new Mock<IGenericRepository<Invoice>>();

            _unitOfWorkMock.Setup(u => u.Repository<Appointment>()).Returns(apptRepoMock.Object);
            _unitOfWorkMock.Setup(u => u.Repository<GlobalConfiguration>()).Returns(configRepoMock.Object);
            _unitOfWorkMock.Setup(u => u.Repository<Psychologist>()).Returns(psychologistRepoMock.Object);
            _unitOfWorkMock.Setup(u => u.Repository<Invoice>()).Returns(invoiceRepoMock.Object);

            // Act
            var result = await _service.GeneratePsychologistPayoutAsync(
                psychologistId,
                new List<int> { 101 },
                processedByUserId: "admin-user-1",
                processedByName: "Laura Admin");

            // Assert
            result.ProcessedByUserId.Should().Be("admin-user-1");
            result.ProcessedByName.Should().Be("Laura Admin");
            result.PaymentAccountSnapshot.Should().Be("Bancolombia Ahorros 1234");
            result.Details.Should().HaveCount(1);
            var detail = result.Details.First();
            detail.UnitPrice.Should().Be(95000m); // 380000 / 4
            detail.CommissionRate.Should().Be(0.30m);
            detail.CommissionAmount.Should().Be(28500m);
            detail.Total.Should().Be(66500m);
            result.TotalAmount.Should().Be(66500m);
        }

        [Fact]
        public async Task GetPsychologistPayoutDetailByUserIdAsync_ValidOwner_ReturnsFullSessionAndChargesBreakdown()
        {
            // Arrange
            const string userId = "psy-user-1";
            var person = new Person { Id = 10, UserId = userId, FirstName = "Ana", LastName = "Gómez" };
            var psychologist = new Psychologist { Id = 20, PersonId = 10, Person = person, PaymentAccount = "Nequi 3001234567" };

            var package = new SessionPackage
            {
                Id = 5,
                TotalSessions = 4,
                OriginalTotalAmount = 400000m,
                DiscountPercentage = 0.05m,
                FinalAmount = 380000m
            };

            var payoutInvoice = new Invoice
            {
                Id = 55,
                InvoiceNumber = "PAY-20261207-20-ABCD",
                IssueDate = new DateTime(2026, 12, 7, 15, 30, 0, DateTimeKind.Utc),
                Type = InvoiceType.PsychologistPayout,
                Status = InvoiceStatus.Issued,
                PsychologistId = 20,
                Psychologist = psychologist,
                ProcessedByUserId = "admin-1",
                ProcessedByName = "Carlos Administrador",
                ProcessedByUser = new User { Id = "admin-1", Email = "carlos@telepsy.co" },
                PaymentAccountSnapshot = "Nequi 3001234567",
                TotalAmount = 136500m,
                Details = new List<InvoiceDetail>
                {
                    new InvoiceDetail
                    {
                        Id = 1,
                        AppointmentId = 201,
                        Description = "Sesión de paquete",
                        UnitPrice = 95000m,
                        CommissionRate = 0.30m,
                        CommissionAmount = 28500m,
                        Total = 66500m,
                        Appointment = new Appointment
                        {
                            Id = 201,
                            PatientId = 301,
                            ScheduledTime = new DateTime(2026, 12, 5, 14, 0, 0, DateTimeKind.Utc),
                            DurationMinutes = 45,
                            Rate = 100000m,
                            SessionPackageId = package.Id,
                            SessionPackage = package,
                            Therapy = new Therapy { Id = 1, Name = "Terapia Cognitiva" },
                            Patient = new Patient
                            {
                                Id = 301,
                                Person = new Person { FirstName = "Sofía", LastName = "Ruiz", DocumentType = "CC", DocumentNumber = "10203040" }
                            }
                        }
                    },
                    new InvoiceDetail
                    {
                        Id = 2,
                        AppointmentId = 202,
                        Description = "Sesión individual",
                        UnitPrice = 100000m,
                        CommissionRate = 0.30m,
                        CommissionAmount = 30000m,
                        Total = 70000m,
                        Appointment = new Appointment
                        {
                            Id = 202,
                            PatientId = 302,
                            ScheduledTime = new DateTime(2026, 12, 6, 16, 0, 0, DateTimeKind.Utc),
                            DurationMinutes = 60,
                            Rate = 100000m,
                            SessionPackageId = null,
                            Therapy = new Therapy { Id = 2, Name = "Terapia de Pareja" },
                            Patient = new Patient
                            {
                                Id = 302,
                                Person = new Person { FirstName = "Mateo", LastName = "López" }
                            }
                        }
                    }
                }
            };

            var personRepoMock = new Mock<IGenericRepository<Person>>();
            personRepoMock.Setup(r => r.GetAsync(
                It.IsAny<Expression<Func<Person, bool>>>(),
                It.IsAny<Func<IQueryable<Person>, IOrderedQueryable<Person>>>(),
                It.IsAny<string>()))
                .ReturnsAsync(new List<Person> { person });

            var psychologistRepoMock = new Mock<IGenericRepository<Psychologist>>();
            psychologistRepoMock.Setup(r => r.GetAsync(
                It.IsAny<Expression<Func<Psychologist, bool>>>(),
                It.IsAny<Func<IQueryable<Psychologist>, IOrderedQueryable<Psychologist>>>(),
                It.IsAny<string>()))
                .ReturnsAsync(new List<Psychologist> { psychologist });

            var invoiceRepoMock = new Mock<IGenericRepository<Invoice>>();
            invoiceRepoMock.Setup(r => r.GetAsync(
                It.IsAny<Expression<Func<Invoice, bool>>>(),
                It.IsAny<Func<IQueryable<Invoice>, IOrderedQueryable<Invoice>>>(),
                It.IsAny<string>()))
                .ReturnsAsync(new List<Invoice> { payoutInvoice });

            _unitOfWorkMock.Setup(u => u.Repository<Person>()).Returns(personRepoMock.Object);
            _unitOfWorkMock.Setup(u => u.Repository<Psychologist>()).Returns(psychologistRepoMock.Object);
            _unitOfWorkMock.Setup(u => u.Repository<Invoice>()).Returns(invoiceRepoMock.Object);

            // Act
            var detail = await _service.GetPsychologistPayoutDetailByUserIdAsync(userId, 55);

            // Assert
            detail.Should().NotBeNull();
            detail!.InvoiceNumber.Should().Be("PAY-20261207-20-ABCD");
            detail.ProcessedByName.Should().Be("Carlos Administrador");
            detail.ProcessedByEmail.Should().Be("carlos@telepsy.co");
            detail.SessionCount.Should().Be(2);
            detail.PackageSessionCount.Should().Be(1);
            detail.IndividualSessionCount.Should().Be(1);
            detail.BaseGrossAmount.Should().Be(200000m);
            detail.TotalPackageDiscount.Should().Be(5000m);
            detail.GrossAmount.Should().Be(195000m);
            detail.TotalCommission.Should().Be(58500m);
            detail.TotalCharges.Should().Be(58500m);
            detail.NetAmount.Should().Be(136500m);
            detail.ChargesSummary.Should().ContainSingle(c => c.Code == "PLATFORM_COMMISSION" && c.Amount == 58500m && c.Percentage == 30m);

            var packageItem = detail.Items.Single(i => i.AppointmentId == 201);
            packageItem.IsPackage.Should().BeTrue();
            packageItem.PatientName.Should().Be("Sofía Ruiz");
            packageItem.PatientDocument.Should().Be("CC 10203040");
            packageItem.PackageTotalSessions.Should().Be(4);
            packageItem.PackageDiscountPercentage.Should().Be(5m);
            packageItem.PackageDiscountAmount.Should().Be(5000m);
            packageItem.SessionPrice.Should().Be(95000m);
            packageItem.CommissionAmount.Should().Be(28500m);
            packageItem.NetAmount.Should().Be(66500m);

            var individualItem = detail.Items.Single(i => i.AppointmentId == 202);
            individualItem.IsPackage.Should().BeFalse();
            individualItem.PatientName.Should().Be("Mateo López");
            individualItem.SessionPrice.Should().Be(100000m);
            individualItem.NetAmount.Should().Be(70000m);
        }

        [Fact]
        public async Task GetPsychologistPayoutsByUserIdAsync_WithSearchFilter_ReturnsMatchingPagedSummaries()
        {
            // Arrange
            const string userId = "psy-user-2";
            var person = new Person { Id = 11, UserId = userId, FirstName = "Luis", LastName = "Mora" };
            var psychologist = new Psychologist { Id = 21, PersonId = 11, Person = person };

            var invoices = new List<Invoice>
            {
                new Invoice
                {
                    Id = 1,
                    InvoiceNumber = "PAY-20261201-21-0001",
                    IssueDate = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc),
                    Type = InvoiceType.PsychologistPayout,
                    Status = InvoiceStatus.Paid,
                    PsychologistId = 21,
                    ProcessedByName = "María Admin",
                    TotalAmount = 70000m,
                    Details = new List<InvoiceDetail>
                    {
                        new InvoiceDetail
                        {
                            Id = 10,
                            AppointmentId = 500,
                            UnitPrice = 100000m,
                            CommissionRate = 0.30m,
                            CommissionAmount = 30000m,
                            Total = 70000m,
                            Appointment = new Appointment
                            {
                                Id = 500,
                                ScheduledTime = new DateTime(2026, 11, 30, 15, 0, 0, DateTimeKind.Utc),
                                Patient = new Patient { Person = new Person { FirstName = "Camila", LastName = "Vega" } }
                            }
                        }
                    }
                },
                new Invoice
                {
                    Id = 2,
                    InvoiceNumber = "PAY-20261205-21-0002",
                    IssueDate = new DateTime(2026, 12, 5, 10, 0, 0, DateTimeKind.Utc),
                    Type = InvoiceType.PsychologistPayout,
                    Status = InvoiceStatus.Issued,
                    PsychologistId = 21,
                    ProcessedByName = "Pedro Admin",
                    TotalAmount = 140000m,
                    Details = new List<InvoiceDetail>
                    {
                        new InvoiceDetail
                        {
                            Id = 11,
                            AppointmentId = 501,
                            UnitPrice = 200000m,
                            CommissionRate = 0.30m,
                            CommissionAmount = 60000m,
                            Total = 140000m,
                            Appointment = new Appointment
                            {
                                Id = 501,
                                ScheduledTime = new DateTime(2026, 12, 4, 15, 0, 0, DateTimeKind.Utc),
                                Patient = new Patient { Person = new Person { FirstName = "Andrés", LastName = "Silva" } }
                            }
                        }
                    }
                }
            };

            var personRepoMock = new Mock<IGenericRepository<Person>>();
            personRepoMock.Setup(r => r.GetAsync(
                It.IsAny<Expression<Func<Person, bool>>>(),
                It.IsAny<Func<IQueryable<Person>, IOrderedQueryable<Person>>>(),
                It.IsAny<string>()))
                .ReturnsAsync(new List<Person> { person });

            var psychologistRepoMock = new Mock<IGenericRepository<Psychologist>>();
            psychologistRepoMock.Setup(r => r.GetAsync(
                It.IsAny<Expression<Func<Psychologist, bool>>>(),
                It.IsAny<Func<IQueryable<Psychologist>, IOrderedQueryable<Psychologist>>>(),
                It.IsAny<string>()))
                .ReturnsAsync(new List<Psychologist> { psychologist });

            var invoiceRepoMock = new Mock<IGenericRepository<Invoice>>();
            invoiceRepoMock.Setup(r => r.GetAsync(
                It.IsAny<Expression<Func<Invoice, bool>>>(),
                It.IsAny<Func<IQueryable<Invoice>, IOrderedQueryable<Invoice>>>(),
                It.IsAny<string>()))
                .ReturnsAsync(invoices);

            _unitOfWorkMock.Setup(u => u.Repository<Person>()).Returns(personRepoMock.Object);
            _unitOfWorkMock.Setup(u => u.Repository<Psychologist>()).Returns(psychologistRepoMock.Object);
            _unitOfWorkMock.Setup(u => u.Repository<Invoice>()).Returns(invoiceRepoMock.Object);

            // Act
            var result = await _service.GetPsychologistPayoutsByUserIdAsync(userId, page: 1, pageSize: 10, search: "Camila");

            // Assert
            result.TotalCount.Should().Be(1);
            result.Items.Should().HaveCount(1);
            result.Items[0].InvoiceNumber.Should().Be("PAY-20261201-21-0001");
            result.Items[0].ProcessedByName.Should().Be("María Admin");
            result.SummaryGrossAmount.Should().Be(100000m);
            result.SummaryTotalCharges.Should().Be(30000m);
            result.SummaryNetAmount.Should().Be(70000m);
        }
    }
}
