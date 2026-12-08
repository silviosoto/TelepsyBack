using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Moq;
using TelePsy.API.Controllers;
using TelePsy.BLL.Interfaces;
using TelePsy.BLL.Services;
using TelePsy.BLL.Validators;
using TelePsy.DAL.Repositories;
using TelePsy.Domain.DTOs;
using TelePsy.Domain.Entities;
using Xunit;

namespace TelePsy.Tests.Services
{
    public class AdminSocialLinksTests
    {
        private readonly Mock<IUnitOfWork> _unitOfWorkMock;
        private readonly Mock<IAuditService> _auditServiceMock;
        private readonly Mock<IInvoiceService> _invoiceServiceMock;
        private readonly Mock<IEmailService> _emailServiceMock;
        private readonly Mock<IVideoService> _videoServiceMock;
        private readonly AdminService _service;

        public AdminSocialLinksTests()
        {
            _unitOfWorkMock = new Mock<IUnitOfWork>();
            _auditServiceMock = new Mock<IAuditService>();
            _invoiceServiceMock = new Mock<IInvoiceService>();
            _emailServiceMock = new Mock<IEmailService>();
            _videoServiceMock = new Mock<IVideoService>();

            _service = new AdminService(
                _unitOfWorkMock.Object,
                _auditServiceMock.Object,
                _invoiceServiceMock.Object,
                _emailServiceMock.Object,
                _videoServiceMock.Object);
        }

        [Fact]
        public async Task GetSocialLinksAsync_WhenEmpty_ReturnsEmptyStrings()
        {
            var configRepoMock = new Mock<IGenericRepository<GlobalConfiguration>>();
            configRepoMock.Setup(r => r.GetAsync(
                    It.IsAny<Expression<Func<GlobalConfiguration, bool>>>(),
                    It.IsAny<Func<IQueryable<GlobalConfiguration>, IOrderedQueryable<GlobalConfiguration>>>(),
                    It.IsAny<string>()))
                .ReturnsAsync(new List<GlobalConfiguration>());

            _unitOfWorkMock.Setup(u => u.Repository<GlobalConfiguration>()).Returns(configRepoMock.Object);

            var result = await _service.GetSocialLinksAsync(CancellationToken.None);

            result.Should().NotBeNull();
            result.WhatsAppUrl.Should().BeEmpty();
            result.InstagramUrl.Should().BeEmpty();
            result.FacebookUrl.Should().BeEmpty();
            result.TwitterUrl.Should().BeEmpty();
            result.LinkedInUrl.Should().BeEmpty();
            result.TikTokUrl.Should().BeEmpty();
            result.YouTubeUrl.Should().BeEmpty();
        }

        [Fact]
        public async Task GetSocialLinksAsync_WhenConfigured_ReturnsSavedUrls()
        {
            var configs = new List<GlobalConfiguration>
            {
                new GlobalConfiguration { Key = "Social_WhatsAppUrl", Value = "https://wa.me/573001234567" },
                new GlobalConfiguration { Key = "Social_InstagramUrl", Value = "https://instagram.com/salumia" },
                new GlobalConfiguration { Key = "Social_FacebookUrl", Value = "https://facebook.com/salumia" },
                new GlobalConfiguration { Key = "Social_LinkedInUrl", Value = "https://linkedin.com/company/salumia" }
            };

            var configRepoMock = new Mock<IGenericRepository<GlobalConfiguration>>();
            configRepoMock.Setup(r => r.GetAsync(
                    It.IsAny<Expression<Func<GlobalConfiguration, bool>>>(),
                    It.IsAny<Func<IQueryable<GlobalConfiguration>, IOrderedQueryable<GlobalConfiguration>>>(),
                    It.IsAny<string>()))
                .ReturnsAsync(configs);

            _unitOfWorkMock.Setup(u => u.Repository<GlobalConfiguration>()).Returns(configRepoMock.Object);

            var result = await _service.GetSocialLinksAsync(CancellationToken.None);

            result.WhatsAppUrl.Should().Be("https://wa.me/573001234567");
            result.InstagramUrl.Should().Be("https://instagram.com/salumia");
            result.FacebookUrl.Should().Be("https://facebook.com/salumia");
            result.LinkedInUrl.Should().Be("https://linkedin.com/company/salumia");
            result.TwitterUrl.Should().BeEmpty();
        }

        [Fact]
        public async Task UpdateSocialLinksAsync_UpsertsConfigurationsAndLogsAudit()
        {
            var existing = new GlobalConfiguration
            {
                Id = 1,
                Key = "Social_WhatsAppUrl",
                Value = "https://wa.me/570000000000"
            };

            var addedConfigs = new List<GlobalConfiguration>();

            var configRepoMock = new Mock<IGenericRepository<GlobalConfiguration>>();
            configRepoMock.Setup(r => r.GetAsync(
                    It.IsAny<Expression<Func<GlobalConfiguration, bool>>>(),
                    It.IsAny<Func<IQueryable<GlobalConfiguration>, IOrderedQueryable<GlobalConfiguration>>>(),
                    It.IsAny<string>()))
                .ReturnsAsync(new List<GlobalConfiguration> { existing });

            configRepoMock.Setup(r => r.AddAsync(It.IsAny<GlobalConfiguration>()))
                .Callback<GlobalConfiguration>(c => addedConfigs.Add(c))
                .Returns(Task.CompletedTask);

            _unitOfWorkMock.Setup(u => u.Repository<GlobalConfiguration>()).Returns(configRepoMock.Object);

            var dto = new SocialLinksDto
            {
                WhatsAppUrl = "  https://wa.me/573001234567  ",
                InstagramUrl = "https://instagram.com/salumia",
                FacebookUrl = "https://facebook.com/salumia",
                TwitterUrl = "",
                LinkedInUrl = null,
                TikTokUrl = "https://tiktok.com/@salumia",
                YouTubeUrl = "https://youtube.com/@salumia"
            };

            var updated = await _service.UpdateSocialLinksAsync(dto, CancellationToken.None);

            updated.WhatsAppUrl.Should().Be("https://wa.me/573001234567");
            updated.LinkedInUrl.Should().BeEmpty();

            existing.Value.Should().Be("https://wa.me/573001234567");
            configRepoMock.Verify(r => r.Update(existing), Times.Once);
            addedConfigs.Should().HaveCount(6);
            _unitOfWorkMock.Verify(u => u.CompleteAsync(), Times.Once);
            _auditServiceMock.Verify(
                a => a.LogAsync("Admin", "Update", "GlobalConfiguration", "SocialLinks", It.IsAny<string>()),
                Times.Once);
        }

        [Fact]
        public void Validator_AcceptsValidUrlsAndEmptyFields()
        {
            var validator = new SocialLinksDtoValidator();
            var dto = new SocialLinksDto
            {
                WhatsAppUrl = "https://wa.me/573001234567?text=Hola",
                InstagramUrl = "https://instagram.com/salumia",
                FacebookUrl = "",
                TwitterUrl = null,
                LinkedInUrl = "http://linkedin.com/company/salumia",
                TikTokUrl = "https://www.tiktok.com/@salumia",
                YouTubeUrl = "https://www.youtube.com/@salumia"
            };

            var validationResult = validator.Validate(dto);

            validationResult.IsValid.Should().BeTrue();
        }

        [Theory]
        [InlineData("javascript:alert(1)")]
        [InlineData("not-a-url")]
        [InlineData("ftp://example.com")]
        public void Validator_RejectsInvalidUrls(string invalidUrl)
        {
            var validator = new SocialLinksDtoValidator();
            var dto = new SocialLinksDto
            {
                WhatsAppUrl = invalidUrl
            };

            var validationResult = validator.Validate(dto);

            validationResult.IsValid.Should().BeFalse();
            validationResult.Errors.Should().Contain(e => e.PropertyName == nameof(SocialLinksDto.WhatsAppUrl));
        }

        [Fact]
        public async Task SettingsController_GetSocialLinks_ReturnsOkWithLinks()
        {
            var adminServiceMock = new Mock<IAdminService>();
            var expected = new SocialLinksDto
            {
                WhatsAppUrl = "https://wa.me/573001234567",
                InstagramUrl = "https://instagram.com/salumia"
            };

            adminServiceMock
                .Setup(s => s.GetSocialLinksAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(expected);

            var controller = new SettingsController(adminServiceMock.Object);

            var actionResult = await controller.GetSocialLinks(CancellationToken.None);

            var okResult = actionResult.Should().BeOfType<OkObjectResult>().Subject;
            okResult.Value.Should().BeEquivalentTo(expected);
        }
    }
}
