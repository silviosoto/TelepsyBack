using System.Net;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Moq;
using TelePsy.BLL.Services;
using TelePsy.DAL.Repositories;
using TelePsy.Domain.Entities;

namespace TelePsy.Tests.Services;

public class AuditServiceTests
{
    [Fact]
    public async Task LogAsync_WithForwardedForHeader_CapturesFirstClientIp()
    {
        AuditLog? captured = null;
        var (uowMock, _) = CreateUnitOfWorkMock(log => captured = log);

        var httpContext = new DefaultHttpContext();
        httpContext.Request.Headers["X-Forwarded-For"] = "181.53.12.44, 10.0.0.5";
        httpContext.Connection.RemoteIpAddress = IPAddress.Parse("10.0.0.1");

        var accessor = new HttpContextAccessor { HttpContext = httpContext };
        var service = new AuditService(uowMock.Object, accessor);

        await service.LogAsync("user-1", "View", "ClinicalRecord", "42", "Opened record");

        captured.Should().NotBeNull();
        captured!.IPAddress.Should().Be("181.53.12.44");
    }

    [Fact]
    public async Task LogAsync_WithIpv4MappedIpv6RemoteIp_NormalizesToIpv4()
    {
        AuditLog? captured = null;
        var (uowMock, _) = CreateUnitOfWorkMock(log => captured = log);

        var httpContext = new DefaultHttpContext();
        httpContext.Connection.RemoteIpAddress = IPAddress.Parse("::ffff:190.24.11.8");

        var accessor = new HttpContextAccessor { HttpContext = httpContext };
        var service = new AuditService(uowMock.Object, accessor);

        await service.LogAsync("user-1", "Update", "ClinicalRecord", "42", "Updated diagnosis");

        captured.Should().NotBeNull();
        captured!.IPAddress.Should().Be("190.24.11.8");
    }

    [Fact]
    public async Task LogAsync_WithoutHttpContext_FallsBackToUnknown()
    {
        AuditLog? captured = null;
        var (uowMock, _) = CreateUnitOfWorkMock(log => captured = log);

        var service = new AuditService(uowMock.Object, new HttpContextAccessor());

        await service.LogAsync("system", "Update", "GlobalConfiguration", "Settings", "Background");

        captured.Should().NotBeNull();
        captured!.IPAddress.Should().Be("Unknown");
    }

    private static (Mock<IUnitOfWork> uowMock, Mock<IGenericRepository<AuditLog>> repoMock) CreateUnitOfWorkMock(
        Action<AuditLog> onAdd)
    {
        var repoMock = new Mock<IGenericRepository<AuditLog>>();
        repoMock.Setup(r => r.AddAsync(It.IsAny<AuditLog>()))
            .Callback(onAdd)
            .Returns(Task.CompletedTask);

        var uowMock = new Mock<IUnitOfWork>();
        uowMock.Setup(u => u.Repository<AuditLog>()).Returns(repoMock.Object);
        uowMock.Setup(u => u.CompleteAsync()).ReturnsAsync(1);

        return (uowMock, repoMock);
    }
}
