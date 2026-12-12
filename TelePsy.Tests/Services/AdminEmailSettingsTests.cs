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
using TelePsy.BLL.Validators;
using TelePsy.DAL.Repositories;
using TelePsy.Domain.Constants;
using TelePsy.Domain.DTOs;
using TelePsy.Domain.Entities;
using Xunit;

namespace TelePsy.Tests.Services
{
    public class AdminEmailSettingsTests
    {
        private readonly Mock<IUnitOfWork> _unitOfWorkMock = new();
        private readonly Mock<IAuditService> _auditServiceMock = new();
        private readonly Mock<IInvoiceService> _invoiceServiceMock = new();
        private readonly Mock<IEmailService> _emailServiceMock = new();
        private readonly Mock<IVideoService> _videoServiceMock = new();

        private AdminService CreateAdminService(string fallbackFromEmail = "no-reply@salumia.com.co")
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Resend:FromEmail"] = fallbackFromEmail
                })
                .Build();

            return new AdminService(
                _unitOfWorkMock.Object,
                _auditServiceMock.Object,
                _invoiceServiceMock.Object,
                _emailServiceMock.Object,
                _videoServiceMock.Object,
                config);
        }

        [Fact]
        public async Task GetEmailSettingsAsync_WhenEmpty_ReturnsSalumiaDefaultsAndFallbackFromEmail()
        {
            var configRepoMock = new Mock<IGenericRepository<GlobalConfiguration>>();
            configRepoMock.Setup(r => r.GetAsync(
                    It.IsAny<Expression<Func<GlobalConfiguration, bool>>>(),
                    It.IsAny<Func<IQueryable<GlobalConfiguration>, IOrderedQueryable<GlobalConfiguration>>>(),
                    It.IsAny<string>()))
                .ReturnsAsync(new List<GlobalConfiguration>());

            _unitOfWorkMock.Setup(u => u.Repository<GlobalConfiguration>()).Returns(configRepoMock.Object);

            var service = CreateAdminService("fallback@salumia.com.co");
            var result = await service.GetEmailSettingsAsync(CancellationToken.None);

            result.FromName.Should().Be("Salumia");
            result.FromEmail.Should().Be("fallback@salumia.com.co");
            result.ReplyToEmail.Should().BeEmpty();
            result.SupportEmail.Should().BeEmpty();
        }

        [Fact]
        public async Task UpdateEmailSettingsAsync_UpsertsAllEmailKeysAndLogsAudit()
        {
            var existing = new GlobalConfiguration
            {
                Id = 1,
                Key = EmailConfigurationKeys.FromEmail,
                Value = "old@salumia.com.co"
            };
            var added = new List<GlobalConfiguration>();

            var configRepoMock = new Mock<IGenericRepository<GlobalConfiguration>>();
            configRepoMock.Setup(r => r.GetAsync(
                    It.IsAny<Expression<Func<GlobalConfiguration, bool>>>(),
                    It.IsAny<Func<IQueryable<GlobalConfiguration>, IOrderedQueryable<GlobalConfiguration>>>(),
                    It.IsAny<string>()))
                .ReturnsAsync(new List<GlobalConfiguration> { existing });
            configRepoMock.Setup(r => r.AddAsync(It.IsAny<GlobalConfiguration>()))
                .Callback<GlobalConfiguration>(c => added.Add(c))
                .Returns(Task.CompletedTask);

            _unitOfWorkMock.Setup(u => u.Repository<GlobalConfiguration>()).Returns(configRepoMock.Object);

            var service = CreateAdminService();
            var updated = await service.UpdateEmailSettingsAsync(new EmailSettingsDto
            {
                FromName = "  Salumia Bienestar  ",
                FromEmail = "  notificaciones@salumia.com.co  ",
                ReplyToEmail = "soporte@salumia.com.co",
                SupportEmail = "ayuda@salumia.com.co"
            }, CancellationToken.None);

            updated.FromName.Should().Be("Salumia Bienestar");
            updated.FromEmail.Should().Be("notificaciones@salumia.com.co");
            updated.ReplyToEmail.Should().Be("soporte@salumia.com.co");
            updated.SupportEmail.Should().Be("ayuda@salumia.com.co");

            existing.Value.Should().Be("notificaciones@salumia.com.co");
            configRepoMock.Verify(r => r.Update(existing), Times.Once);
            added.Should().HaveCount(3);
            _unitOfWorkMock.Verify(u => u.CompleteAsync(), Times.Once);
            _auditServiceMock.Verify(
                a => a.LogAsync("Admin", "Update", "GlobalConfiguration", "EmailSettings", It.IsAny<string>()),
                Times.Once);
        }

        [Fact]
        public void EmailSettingsValidator_ValidPayload_Passes()
        {
            var validator = new EmailSettingsDtoValidator();
            var result = validator.Validate(new EmailSettingsDto
            {
                FromName = "Salumia",
                FromEmail = "notificaciones@salumia.com.co",
                ReplyToEmail = "soporte@salumia.com.co",
                SupportEmail = "soporte@salumia.com.co"
            });

            result.IsValid.Should().BeTrue();
        }

        [Theory]
        [InlineData("Salumia\r\nBcc:evil@x.com", "notificaciones@salumia.com.co")]
        [InlineData("Salumia <fake>", "notificaciones@salumia.com.co")]
        [InlineData("Salumia", "correo-invalido")]
        [InlineData("", "notificaciones@salumia.com.co")]
        public void EmailSettingsValidator_InvalidPayload_Fails(string fromName, string fromEmail)
        {
            var validator = new EmailSettingsDtoValidator();
            var result = validator.Validate(new EmailSettingsDto
            {
                FromName = fromName,
                FromEmail = fromEmail
            });

            result.IsValid.Should().BeFalse();
        }

        [Fact]
        public async Task EmailService_UsesParameterizedDbSettingsAndSalumiaBranding()
        {
            var dbConfigs = new List<GlobalConfiguration>
            {
                new() { Key = EmailConfigurationKeys.FromName, Value = "Salumia Oficial", LastUpdated = DateTime.UtcNow },
                new() { Key = EmailConfigurationKeys.FromEmail, Value = "hola@salumia.com.co", LastUpdated = DateTime.UtcNow },
                new() { Key = EmailConfigurationKeys.ReplyToEmail, Value = "soporte@salumia.com.co", LastUpdated = DateTime.UtcNow },
                new() { Key = EmailConfigurationKeys.SupportEmail, Value = "ayuda@salumia.com.co", LastUpdated = DateTime.UtcNow },
                new() { Key = "Social_WhatsAppUrl", Value = "https://wa.me/573001234567", LastUpdated = DateTime.UtcNow }
            };

            var configRepoMock = new Mock<IGenericRepository<GlobalConfiguration>>();
            configRepoMock.Setup(r => r.GetAsync(
                    It.IsAny<Expression<Func<GlobalConfiguration, bool>>>(),
                    It.IsAny<Func<IQueryable<GlobalConfiguration>, IOrderedQueryable<GlobalConfiguration>>>(),
                    It.IsAny<string>()))
                .ReturnsAsync(dbConfigs);

            var uowMock = new Mock<IUnitOfWork>();
            uowMock.Setup(u => u.Repository<GlobalConfiguration>()).Returns(configRepoMock.Object);

            var sentMessages = new List<EmailMessage>();
            var resendMock = new Mock<IResend>();
            resendMock
                .Setup(r => r.EmailSendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
                .Callback<EmailMessage, CancellationToken>((msg, _) => sentMessages.Add(msg))
                .Returns(Task.FromResult<ResendResponse<Guid>>(null!));

            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Resend:FromEmail"] = "fallback@example.com",
                    ["FrontendUrl"] = "https://salumia.com.co"
                })
                .Build();

            var emailService = new EmailService(resendMock.Object, config, uowMock.Object);
            var user = new User { Email = "paciente@ejemplo.com" };

            await emailService.SendWelcomeEmailAsync(user, "Camila");
            await emailService.SendPasswordResetEmailAsync(user, "https://salumia.com.co/reset-password?token=abc");
            await emailService.SendTestEmailAsync("admin@salumia.com.co", CancellationToken.None);

            sentMessages.Should().HaveCount(3);
            foreach (var msg in sentMessages)
            {
                msg.From.DisplayName.Should().Be("Salumia Oficial");
                msg.From.Email.Should().Be("hola@salumia.com.co");
                msg.ReplyTo.Should().NotBeNull();
                msg.ReplyTo!.Should().Contain("soporte@salumia.com.co");
                msg.Subject.Should().Contain("Salumia");
                msg.Subject.Should().NotContainEquivalentOf("TelePsy");
                msg.HtmlBody.Should().Contain("Salumia");
                msg.HtmlBody.Should().NotContainEquivalentOf("TelePsy");
                msg.HtmlBody.Should().Contain("ayuda@salumia.com.co");
                msg.HtmlBody.Should().Contain("https://wa.me/573001234567");
            }
        }
    }
}
