using System.Linq.Expressions;
using System.Net;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using TelePsy.BLL.Configuration;
using TelePsy.BLL.Interfaces;
using TelePsy.BLL.Services;
using TelePsy.DAL.Repositories;
using TelePsy.Domain.Entities;
using TelePsy.Domain.Enums;

namespace TelePsy.Tests.Services;

public class DailyVideoServiceTests
{
    [Fact]
    public async Task GenerateMeetingLinkAsync_CreatesPrivateDailyRoomWithExpiration()
    {
        var handler = new StubHttpMessageHandler(
            (HttpStatusCode.OK, """{"url":"https://telepsy.daily.co/room-123"}"""));
        var service = CreateService(handler);
        var scheduledUtc = DateTime.UtcNow.AddDays(3);

        var link = await service.GenerateMeetingLinkAsync(new Appointment
        {
            Id = 123,
            ScheduledTime = scheduledUtc,
            DurationMinutes = 50
        });

        link.Should().Be("https://telepsy.daily.co/room-123");
        handler.RequestUri.Should().Be("https://api.daily.co/v1/rooms");
        handler.Authorization.Should().Be("Bearer daily-test-key");
        using var requestBody = JsonDocument.Parse(handler.RequestBody!);
        requestBody.RootElement.GetProperty("privacy").GetString().Should().Be("private");
        requestBody.RootElement.GetProperty("name").GetString().Should().StartWith("telepsy-123-");
        var properties = requestBody.RootElement.GetProperty("properties");
        properties.GetProperty("enable_knocking").GetBoolean().Should().BeTrue();
        var expectedExp = new DateTimeOffset(scheduledUtc, TimeSpan.Zero)
            .AddMinutes(50)
            .AddHours(24)
            .ToUnixTimeSeconds();
        properties.GetProperty("exp").GetInt64().Should().BeCloseTo(expectedExp, 5);
    }

    [Fact]
    public async Task GenerateMeetingLinkAsync_WithoutScheduledTime_UsesMinimum24HourExpiration()
    {
        var handler = new StubHttpMessageHandler(
            (HttpStatusCode.OK, """{"url":"https://telepsy.daily.co/room-124"}"""));
        var service = CreateService(handler);

        await service.GenerateMeetingLinkAsync(new Appointment { Id = 124 });

        using var requestBody = JsonDocument.Parse(handler.RequestBody!);
        var exp = requestBody.RootElement.GetProperty("properties").GetProperty("exp").GetInt64();
        exp.Should().BeCloseTo(DateTimeOffset.UtcNow.AddHours(24).ToUnixTimeSeconds(), 10);
    }

    [Fact]
    public async Task EnsureWaitingRoomEnabledAsync_EnablesKnockingForExistingRoom()
    {
        var handler = new StubHttpMessageHandler(
            (HttpStatusCode.OK, """{"url":"https://telepsy.daily.co/room-123"}"""));
        var service = CreateService(handler);

        await service.EnsureWaitingRoomEnabledAsync("https://telepsy.daily.co/room-123");

        handler.RequestUri.Should().Be("https://api.daily.co/v1/rooms/room-123");
        using var requestBody = JsonDocument.Parse(handler.RequestBody!);
        var properties = requestBody.RootElement.GetProperty("properties");
        properties.GetProperty("enable_knocking").GetBoolean().Should().BeTrue();
        properties.TryGetProperty("exp", out _).Should().BeFalse();
    }

    [Fact]
    public async Task EnsureRoomReadyAsync_WhenRoomExists_UpdatesWaitingRoomAndExtendsExpiration()
    {
        var handler = new StubHttpMessageHandler(
            (HttpStatusCode.OK, """{"url":"https://telepsy.daily.co/room-existing"}"""));
        var service = CreateService(handler);
        var rescheduledUtc = DateTime.UtcNow.AddDays(7);

        var url = await service.EnsureRoomReadyAsync(new Appointment
        {
            Id = 200,
            ScheduledTime = rescheduledUtc,
            DurationMinutes = 45,
            VideoLink = "https://telepsy.daily.co/room-existing"
        });

        url.Should().Be("https://telepsy.daily.co/room-existing");
        handler.Requests.Should().HaveCount(1);
        handler.Requests[0].Uri.Should().Be("https://api.daily.co/v1/rooms/room-existing");
        using var body = JsonDocument.Parse(handler.Requests[0].Body);
        var props = body.RootElement.GetProperty("properties");
        props.GetProperty("enable_knocking").GetBoolean().Should().BeTrue();
        var expectedExp = new DateTimeOffset(rescheduledUtc, TimeSpan.Zero)
            .AddMinutes(45)
            .AddHours(24)
            .ToUnixTimeSeconds();
        props.GetProperty("exp").GetInt64().Should().BeCloseTo(expectedExp, 5);
    }

    [Fact]
    public async Task EnsureRoomReadyAsync_WhenRoomReturns404_RecreatesRoomAutomatically()
    {
        var handler = new StubHttpMessageHandler(
            (HttpStatusCode.NotFound, """{"error":"not-found"}"""),
            (HttpStatusCode.OK, """{"url":"https://telepsy.daily.co/room-recreated"}"""));
        var service = CreateService(handler);
        var scheduledUtc = DateTime.UtcNow.AddDays(5);

        var url = await service.EnsureRoomReadyAsync(new Appointment
        {
            Id = 201,
            ScheduledTime = scheduledUtc,
            DurationMinutes = 50,
            VideoLink = "https://telepsy.daily.co/room-expired"
        });

        url.Should().Be("https://telepsy.daily.co/room-recreated");
        handler.Requests.Should().HaveCount(2);
        handler.Requests[0].Uri.Should().Be("https://api.daily.co/v1/rooms/room-expired");
        handler.Requests[1].Uri.Should().Be("https://api.daily.co/v1/rooms");
    }

    [Fact]
    public async Task EnsureRoomReadyAsync_WhenDailyReturnsUnauthorized_ThrowsInsteadOfRecreating()
    {
        var handler = new StubHttpMessageHandler(
            (HttpStatusCode.Unauthorized, """{"error":"authentication-error"}"""));
        var service = CreateService(handler);

        var act = async () => await service.EnsureRoomReadyAsync(new Appointment
        {
            Id = 202,
            ScheduledTime = DateTime.UtcNow.AddDays(2),
            VideoLink = "https://telepsy.daily.co/room-202"
        });

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*HTTP 401*");
        handler.Requests.Should().HaveCount(1);
    }

    [Fact]
    public async Task RescheduleAppointmentAsync_WhenConfirmedWithDailyLink_RefreshesRoomAndPersistsNewLink()
    {
        var appointment = new Appointment
        {
            Id = 300,
            PsychologistId = 5,
            PatientId = 8,
            Status = AppointmentStatus.Confirmed,
            ScheduledTime = DateTime.UtcNow.AddDays(1),
            DurationMinutes = 45,
            VideoLink = "https://telepsy.daily.co/old-room"
        };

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
        videoService.Setup(v => v.IsMeetingLink("https://telepsy.daily.co/old-room")).Returns(true);
        videoService.Setup(v => v.EnsureRoomReadyAsync(appointment))
            .ReturnsAsync("https://telepsy.daily.co/new-room");

        var service = new AppointmentService(unitOfWork.Object, emailService.Object, videoService.Object);
        var newDate = DateTime.UtcNow.AddDays(10);

        await service.RescheduleAppointmentAsync(appointment.Id, newDate);

        appointment.ScheduledTime.Should().Be(newDate);
        appointment.VideoLink.Should().Be("https://telepsy.daily.co/new-room");
        videoService.Verify(v => v.EnsureRoomReadyAsync(appointment), Times.Once);
    }

    [Fact]
    public async Task GenerateMeetingTokenAsync_RequestsTokenForCorrectRoomAndRole()
    {
        var handler = new StubHttpMessageHandler(
            (HttpStatusCode.OK, """{"token":"daily-meeting-token"}"""));
        var service = CreateService(handler);

        var token = await service.GenerateMeetingTokenAsync(
            "https://telepsy.daily.co/room-123",
            "Patient Name",
            false,
            DateTimeOffset.FromUnixTimeSeconds(1_800_000_000));

        token.Should().Be("daily-meeting-token");
        handler.RequestUri.Should().Be("https://api.daily.co/v1/meeting-tokens");
        using var requestBody = JsonDocument.Parse(handler.RequestBody!);
        var properties = requestBody.RootElement.GetProperty("properties");
        properties.GetProperty("room_name").GetString().Should().Be("room-123");
        properties.GetProperty("user_name").GetString().Should().Be("Patient Name");
        properties.GetProperty("is_owner").GetBoolean().Should().BeFalse();
        properties.GetProperty("exp").GetInt64().Should().Be(1_800_000_000);
    }

    private static DailyVideoService CreateService(StubHttpMessageHandler handler)
    {
        var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://api.daily.co/v1/")
        };
        return new DailyVideoService(
            httpClient,
            Options.Create(new DailySettings { ApiKey = "daily-test-key" }),
            NullLogger<DailyVideoService>.Instance);
    }

    private sealed class StubHttpMessageHandler(params (HttpStatusCode StatusCode, string Body)[] responses)
        : HttpMessageHandler
    {
        private int _index;

        public List<(string Uri, string Body)> Requests { get; } = [];
        public string? RequestUri => Requests.LastOrDefault().Uri;
        public string? Authorization { get; private set; }
        public string? RequestBody => Requests.LastOrDefault().Body;

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            Requests.Add((request.RequestUri?.ToString() ?? string.Empty, body));
            Authorization = request.Headers.Authorization?.ToString();

            var response = _index < responses.Length ? responses[_index++] : responses[^1];
            return new HttpResponseMessage(response.StatusCode)
            {
                Content = new StringContent(response.Body)
            };
        }
    }
}
