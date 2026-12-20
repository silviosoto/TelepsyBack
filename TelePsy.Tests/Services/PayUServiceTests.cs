using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Moq;
using TelePsy.BLL.Interfaces;
using TelePsy.BLL.Services;
using TelePsy.DAL.Repositories;
using TelePsy.Domain.Entities;
using TelePsy.Domain.Enums;
using Xunit;

namespace TelePsy.Tests
{
    public class PayUServiceTests
    {
        private readonly Mock<IUnitOfWork> _mockUnitOfWork;
        private readonly Mock<IConfiguration> _mockConfiguration;
        private readonly Mock<IEmailService> _mockEmailService;
        private readonly Mock<IVideoService> _mockVideoService;
        private readonly Mock<IGenericRepository<Invoice>> _mockInvoiceRepository;
        private readonly Mock<IGenericRepository<Payment>> _mockPaymentRepository;
        private readonly Mock<IGenericRepository<Appointment>> _mockAppointmentRepository;
        private readonly PayUService _payUService;

        public PayUServiceTests()
        {
            _mockUnitOfWork = new Mock<IUnitOfWork>();
            _mockConfiguration = new Mock<IConfiguration>();
            _mockEmailService = new Mock<IEmailService>();
            _mockVideoService = new Mock<IVideoService>();
            _mockInvoiceRepository = new Mock<IGenericRepository<Invoice>>();
            _mockPaymentRepository = new Mock<IGenericRepository<Payment>>();
            _mockAppointmentRepository = new Mock<IGenericRepository<Appointment>>();

            _mockConfiguration.Setup(c => c["PayU:MerchantId"]).Returns("test-merchant-id");
            _mockConfiguration.Setup(c => c["PayU:ApiKey"]).Returns("test-api-key");

            _mockUnitOfWork.Setup(u => u.Repository<Invoice>()).Returns(_mockInvoiceRepository.Object);
            _mockUnitOfWork.Setup(u => u.Repository<Payment>()).Returns(_mockPaymentRepository.Object);
            _mockUnitOfWork.Setup(u => u.Repository<Appointment>()).Returns(_mockAppointmentRepository.Object);

            _payUService = new PayUService(
                _mockUnitOfWork.Object, 
                _mockConfiguration.Object, 
                _mockEmailService.Object, 
                _mockVideoService.Object
            );
        }

        [Fact]
        public async Task ProcessPaymentConfirmationAsync_ShouldUpdatePaymentWhenApproved()
        {
            // Arrange
            var referenceCode = "INV-1-638500000000000000";
            var confirmationData = new PayUConfirmationData
            {
                ReferenceCode = referenceCode,
                Amount = 100000,
                Currency = "COP",
                State = 4, // Approved
                TransactionId = "PAYU-123",
                Signature = "INVALID_SIGNATURE" 
            };

            var payment = new Payment { TransactionId = referenceCode, Status = "Pending", Id = 50 };
            
            _mockPaymentRepository.Setup(r => r.GetAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<Payment, bool>>>(),
                null, ""))
                .ReturnsAsync(new List<Payment> { payment });

            _mockInvoiceRepository.Setup(r => r.GetAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<Invoice, bool>>>(),
                null, ""))
                .ReturnsAsync(new List<Invoice>()); // No invoice for simplicity

            var appointment = new Appointment 
            { 
                Id = 10, 
                Status = AppointmentStatus.Pending,
                Patient = new Patient { Person = new Person() },
                Psychologist = new Psychologist { Person = new Person { User = new User() } },
                Therapy = new Therapy()
            };

            _mockAppointmentRepository.Setup(r => r.GetAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<Appointment, bool>>>(),
                It.IsAny<Func<IQueryable<Appointment>, IOrderedQueryable<Appointment>>>(),
                It.IsAny<string>()))
                .ReturnsAsync(new List<Appointment> { appointment });

            _mockVideoService.Setup(v => v.GenerateMeetingLinkAsync(It.IsAny<Appointment>()))
                .ReturnsAsync("https://meeting.daily.co/appointment");

            // Calculate valid signature for the test
            string apiKey = "test-api-key";
            string merchantId = "test-merchant-id";
            string amountStr = confirmationData.Amount.ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
            string rawSignature = $"{apiKey}~{merchantId}~{confirmationData.ReferenceCode}~{amountStr}~{confirmationData.Currency}~{confirmationData.State}";
            
            using (var md5 = System.Security.Cryptography.MD5.Create())
            {
                byte[] inputBytes = System.Text.Encoding.UTF8.GetBytes(rawSignature);
                byte[] hashBytes = md5.ComputeHash(inputBytes);
                var sb = new System.Text.StringBuilder();
                foreach (byte b in hashBytes) sb.Append(b.ToString("x2"));
                confirmationData.Signature = sb.ToString();
            }

            // Act
            var result = await _payUService.ProcessPaymentConfirmationAsync(confirmationData);

            // Assert
            result.Should().BeTrue();
            payment.Status.Should().Be("Completed");
            appointment.Status.Should().Be(AppointmentStatus.Confirmed);
            appointment.VideoLink.Should().Be("https://meeting.daily.co/appointment");
            _mockPaymentRepository.Verify(r => r.Update(payment), Times.Once);
            _mockEmailService.Verify(e => e.SendAppointmentNotificationAsync(It.IsAny<Appointment>()), Times.AtLeastOnce);
            _mockUnitOfWork.Verify(u => u.CompleteAsync(), Times.AtLeastOnce);
        }
    }
}