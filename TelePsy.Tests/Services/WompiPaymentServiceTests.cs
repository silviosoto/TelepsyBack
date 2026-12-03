using System.Linq.Expressions;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using TelePsy.BLL.Interfaces;
using TelePsy.BLL.Services;
using TelePsy.DAL.Repositories;
using TelePsy.Domain.Entities;
using TelePsy.Domain.Enums;

namespace TelePsy.Tests
{
    public class WompiPaymentServiceTests
    {
        [Fact]
        public async Task ProcessWompiEventAsync_ApprovesPaymentAndIsIdempotent()
        {
            const string reference = "TP-42-test-attempt";
            const string eventSecret = "test_events_secret";
            var unitOfWork = new Mock<IUnitOfWork>();
            var paymentRepository = new Mock<IGenericRepository<Payment>>();
            var attemptRepository = new Mock<IGenericRepository<PaymentAttempt>>();
            var invoiceRepository = new Mock<IGenericRepository<Invoice>>();
            var appointmentRepository = new Mock<IGenericRepository<Appointment>>();
            var emailService = new Mock<IEmailService>();
            var videoService = new Mock<IVideoService>();
            var payment = new Payment
            {
                Id = 15,
                Amount = 100000m,
                Status = "Pending",
                TransactionId = reference,
                AppointmentId = 7,
                PatientInvoiceId = 42
            };
            var attempt = new PaymentAttempt
            {
                Id = 27,
                PaymentId = payment.Id,
                Payment = payment,
                Provider = "Wompi",
                ProviderReference = reference,
                Amount = payment.Amount,
                Currency = "COP",
                Status = "PENDING"
            };
            var invoice = new Invoice { Id = 42, PaymentId = payment.Id, Status = InvoiceStatus.Issued };
            var appointment = new Appointment
            {
                Id = 7,
                Patient = new Patient { Person = new Person() },
                Psychologist = new Psychologist { Person = new Person { User = new User() } },
                Therapy = new Therapy()
            };

            attemptRepository
                .Setup(repository => repository.GetAsync(
                    It.IsAny<Expression<Func<PaymentAttempt, bool>>>(),
                    It.IsAny<Func<IQueryable<PaymentAttempt>, IOrderedQueryable<PaymentAttempt>>>(),
                    It.IsAny<string>()))
                .ReturnsAsync(new[] { attempt });
            invoiceRepository
                .Setup(repository => repository.GetAsync(
                    It.IsAny<Expression<Func<Invoice, bool>>>(),
                    It.IsAny<Func<IQueryable<Invoice>, IOrderedQueryable<Invoice>>>(),
                    It.IsAny<string>()))
                .ReturnsAsync(new[] { invoice });
            appointmentRepository
                .Setup(repository => repository.GetAsync(
                    It.IsAny<Expression<Func<Appointment, bool>>>(),
                    It.IsAny<Func<IQueryable<Appointment>, IOrderedQueryable<Appointment>>>(),
                    It.IsAny<string>()))
                .ReturnsAsync(new[] { appointment });
            emailService.Setup(service => service.SendAppointmentNotificationAsync(appointment))
                .Returns(Task.CompletedTask);
            emailService.Setup(service => service.SendPaymentConfirmationAsync(appointment))
                .Returns(Task.CompletedTask);
            videoService.Setup(service => service.GenerateMeetingLinkAsync(appointment))
                .ReturnsAsync("https://meeting.example/appointment");
            unitOfWork.Setup(work => work.Repository<PaymentAttempt>()).Returns(attemptRepository.Object);
            unitOfWork.Setup(work => work.Repository<Payment>()).Returns(paymentRepository.Object);
            unitOfWork.Setup(work => work.Repository<Invoice>()).Returns(invoiceRepository.Object);
            unitOfWork.Setup(work => work.Repository<Appointment>()).Returns(appointmentRepository.Object);
            unitOfWork.Setup(work => work.CompleteAsync()).ReturnsAsync(1);

            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Wompi:PublicKey"] = "pub_test_public-key",
                    ["Wompi:IntegritySecret"] = "test_integrity_secret",
                    ["Wompi:EventSecret"] = eventSecret,
                    ["Wompi:Environment"] = "test",
                    ["Wompi:RedirectUrl"] = "http://localhost:3000/payment/response"
                })
                .Build();
            var service = new WompiPaymentService(
                unitOfWork.Object,
                configuration,
                emailService.Object,
                videoService.Object,
                NullLogger<WompiPaymentService>.Instance);
            using var eventData = JsonDocument.Parse(JsonSerializer.Serialize(new
            {
                transaction = new
                {
                    id = "wompi-tx-1",
                    reference,
                    status = "APPROVED",
                    currency = "COP",
                    amount_in_cents = 10_000_000
                }
            }));
            const long timestamp = 123456;
            var checksumInput = $"wompi-tx-1APPROVED10000000{timestamp}{eventSecret}";
            var request = new TelePsy.Domain.DTOs.WompiEventRequest
            {
                Event = "transaction.updated",
                Data = eventData.RootElement,
                Environment = "test",
                Timestamp = timestamp,
                Signature = new TelePsy.Domain.DTOs.WompiEventSignature
                {
                    Properties = new List<string>
                    {
                        "transaction.id",
                        "transaction.status",
                        "transaction.amount_in_cents"
                    },
                    Checksum = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(checksumInput)))
                }
            };

            var firstResult = await service.ProcessWompiEventAsync(request, request.Signature.Checksum);
            var duplicateResult = await service.ProcessWompiEventAsync(request, request.Signature.Checksum);

            firstResult.Should().BeTrue();
            duplicateResult.Should().BeTrue();
            payment.Status.Should().Be("Completed");
            payment.TransactionId.Should().Be("wompi-tx-1");
            attempt.Status.Should().Be("APPROVED");
            attempt.GatewayTransactionId.Should().Be("wompi-tx-1");
            invoice.Status.Should().Be(InvoiceStatus.Paid);
            appointment.Status.Should().Be(AppointmentStatus.Confirmed);
            appointment.VideoLink.Should().Be("https://meeting.example/appointment");
            emailService.Verify(service => service.SendPaymentConfirmationAsync(appointment), Times.Once);
        }

        [Fact]
        public async Task CreatePaymentRequestAsync_CreatesSignedCentsCheckoutForInvoiceOwner()
        {
            var unitOfWork = new Mock<IUnitOfWork>();
            var invoiceRepository = new Mock<IGenericRepository<Invoice>>();
            var paymentRepository = new Mock<IGenericRepository<Payment>>();
            var attemptRepository = new Mock<IGenericRepository<PaymentAttempt>>();
            var emailService = new Mock<IEmailService>();
            var videoService = new Mock<IVideoService>();
            var invoice = new Invoice
            {
                Id = 42,
                InvoiceNumber = "INV-042",
                TotalAmount = 100000m,
                Status = InvoiceStatus.Issued,
                Patient = new Patient { Person = new Person { UserId = "patient-user" } },
                Details = new List<InvoiceDetail> { new() { AppointmentId = 7 } }
            };

            invoiceRepository
                .Setup(repository => repository.GetAsync(
                    It.IsAny<Expression<Func<Invoice, bool>>>(),
                    It.IsAny<Func<IQueryable<Invoice>, IOrderedQueryable<Invoice>>>(),
                    It.IsAny<string>()))
                .ReturnsAsync(new[] { invoice });
            paymentRepository
                .Setup(repository => repository.GetAsync(
                    It.IsAny<Expression<Func<Payment, bool>>>(),
                    It.IsAny<Func<IQueryable<Payment>, IOrderedQueryable<Payment>>>(),
                    It.IsAny<string>()))
                .ReturnsAsync(Array.Empty<Payment>());
            paymentRepository
                .Setup(repository => repository.AddAsync(It.IsAny<Payment>()))
                .Callback<Payment>(payment => payment.Id = 99)
                .Returns(Task.CompletedTask);
            attemptRepository
                .Setup(repository => repository.AddAsync(It.IsAny<PaymentAttempt>()))
                .Returns(Task.CompletedTask);
            unitOfWork.Setup(work => work.Repository<Invoice>()).Returns(invoiceRepository.Object);
            unitOfWork.Setup(work => work.Repository<Payment>()).Returns(paymentRepository.Object);
            unitOfWork.Setup(work => work.Repository<PaymentAttempt>()).Returns(attemptRepository.Object);
            unitOfWork.Setup(work => work.CompleteAsync()).ReturnsAsync(1);

            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Wompi:PublicKey"] = "pub_test_public-key",
                    ["Wompi:IntegritySecret"] = "test_integrity_secret",
                    ["Wompi:EventSecret"] = "test_events_secret",
                    ["Wompi:Environment"] = "test",
                    ["Wompi:RedirectUrl"] = "http://localhost:3000/payment/response"
                })
                .Build();
            var service = new WompiPaymentService(
                unitOfWork.Object,
                configuration,
                emailService.Object,
                videoService.Object,
                NullLogger<WompiPaymentService>.Instance);

            var checkout = await service.CreatePaymentRequestAsync(invoice.Id, "patient-user");

            checkout.AmountInCents.Should().Be(10_000_000);
            checkout.Currency.Should().Be("COP");
            checkout.PublicKey.Should().Be("pub_test_public-key");
            checkout.Reference.Should().StartWith("TP-42-");
            checkout.IntegritySignature.Should().Be(
                WompiSignatureVerifier.GenerateIntegritySignature(
                    checkout.Reference,
                    10_000_000,
                    "COP",
                    "test_integrity_secret"));
            checkout.RedirectUrl.Should().Contain($"reference={checkout.Reference}");
            attemptRepository.Verify(repository => repository.AddAsync(
                It.Is<PaymentAttempt>(attempt =>
                    attempt.Provider == "Wompi" &&
                    attempt.ProviderReference == checkout.Reference &&
                    attempt.Amount == invoice.TotalAmount &&
                    attempt.Status == "PENDING")), Times.Once);
        }

        [Fact]
        public async Task CreatePaymentRequestAsync_RejectsInvoiceOwnedByAnotherPatient()
        {
            var unitOfWork = new Mock<IUnitOfWork>();
            var invoiceRepository = new Mock<IGenericRepository<Invoice>>();
            var invoice = new Invoice
            {
                Id = 4,
                Patient = new Patient { Person = new Person { UserId = "different-user" } }
            };
            invoiceRepository
                .Setup(repository => repository.GetAsync(
                    It.IsAny<Expression<Func<Invoice, bool>>>(),
                    It.IsAny<Func<IQueryable<Invoice>, IOrderedQueryable<Invoice>>>(),
                    It.IsAny<string>()))
                .ReturnsAsync(new[] { invoice });
            unitOfWork.Setup(work => work.Repository<Invoice>()).Returns(invoiceRepository.Object);

            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Wompi:PublicKey"] = "pub_test_public-key",
                    ["Wompi:IntegritySecret"] = "test_integrity_secret",
                    ["Wompi:EventSecret"] = "test_events_secret",
                    ["Wompi:Environment"] = "test",
                    ["Wompi:RedirectUrl"] = "http://localhost:3000/payment/response"
                })
                .Build();
            var service = new WompiPaymentService(
                unitOfWork.Object,
                configuration,
                new Mock<IEmailService>().Object,
                new Mock<IVideoService>().Object,
                NullLogger<WompiPaymentService>.Instance);

            await FluentActions.Invoking(() => service.CreatePaymentRequestAsync(invoice.Id, "patient-user"))
                .Should()
                .ThrowAsync<UnauthorizedAccessException>();
        }
    }
}
