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

        private AdminService CreateAdminService(string fallbackFromEmail = "no-reply@salumiaapp.com")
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

            var service = CreateAdminService("fallback@salumiaapp.com");
            var result = await service.GetEmailSettingsAsync(CancellationToken.None);

            result.FromName.Should().Be("Salumia");
            result.FromEmail.Should().Be("fallback@salumiaapp.com");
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
                Value = "old@salumiaapp.com"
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
                FromEmail = "  notificaciones@salumiaapp.com  ",
                ReplyToEmail = "soporte@salumiaapp.com",
                SupportEmail = "ayuda@salumiaapp.com"
            }, CancellationToken.None);

            updated.FromName.Should().Be("Salumia Bienestar");
            updated.FromEmail.Should().Be("notificaciones@salumiaapp.com");
            updated.ReplyToEmail.Should().Be("soporte@salumiaapp.com");
            updated.SupportEmail.Should().Be("ayuda@salumiaapp.com");

            existing.Value.Should().Be("notificaciones@salumiaapp.com");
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
                FromEmail = "notificaciones@salumiaapp.com",
                ReplyToEmail = "soporte@salumiaapp.com",
                SupportEmail = "soporte@salumiaapp.com"
            });

            result.IsValid.Should().BeTrue();
        }

        [Theory]
        [InlineData("Salumia\r\nBcc:evil@x.com", "notificaciones@salumiaapp.com")]
        [InlineData("Salumia <fake>", "notificaciones@salumiaapp.com")]
        [InlineData("Salumia", "correo-invalido")]
        [InlineData("", "notificaciones@salumiaapp.com")]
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
                new() { Key = EmailConfigurationKeys.FromEmail, Value = "hola@salumiaapp.com", LastUpdated = DateTime.UtcNow },
                new() { Key = EmailConfigurationKeys.ReplyToEmail, Value = "soporte@salumiaapp.com", LastUpdated = DateTime.UtcNow },
                new() { Key = EmailConfigurationKeys.SupportEmail, Value = "ayuda@salumiaapp.com", LastUpdated = DateTime.UtcNow },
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
                    ["FrontendUrl"] = "https://salumiaapp.com"
                })
                .Build();

            var emailService = new EmailService(resendMock.Object, config, uowMock.Object);
            var user = new User { Email = "paciente@ejemplo.com" };

            await emailService.SendWelcomeEmailAsync(user, "Camila");
            await emailService.SendPasswordResetEmailAsync(user, "https://salumiaapp.com/reset-password?token=abc");
            await emailService.SendTestEmailAsync("admin@salumiaapp.com", CancellationToken.None);

            sentMessages.Should().HaveCount(3);
            foreach (var msg in sentMessages)
            {
                msg.From.DisplayName.Should().Be("Salumia Oficial");
                msg.From.Email.Should().Be("hola@salumiaapp.com");
                msg.ReplyTo.Should().NotBeNull();
                msg.ReplyTo!.Should().Contain("soporte@salumiaapp.com");
                msg.Subject.Should().Contain("Salumia");
                msg.Subject.Should().NotContainEquivalentOf("TelePsy");
                msg.HtmlBody.Should().Contain("Salumia");
                msg.HtmlBody.Should().NotContainEquivalentOf("TelePsy");
                msg.HtmlBody.Should().Contain("ayuda@salumiaapp.com");
                msg.HtmlBody.Should().Contain("https://wa.me/573001234567");
            }
        }
    }
}
