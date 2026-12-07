using System.Net;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TelePsy.BLL.Configuration;
using TelePsy.BLL.Services;
using TelePsy.Domain.Entities;

namespace TelePsy.Tests.Services;

public class DailyVideoServiceTests
{
    [Fact]
    public async Task GenerateMeetingLinkAsync_CreatesPrivateDailyRoom()
    {
        var handler = new StubHttpMessageHandler(
            """{"url":"https://telepsy.daily.co/room-123"}""");
        var service = CreateService(handler);

        var link = await service.GenerateMeetingLinkAsync(new Appointment { Id = 123 });

        link.Should().Be("https://telepsy.daily.co/room-123");
        handler.RequestUri.Should().Be("https://api.daily.co/v1/rooms");
        handler.Authorization.Should().Be("Bearer daily-test-key");
        using var requestBody = JsonDocument.Parse(handler.RequestBody!);
        requestBody.RootElement.GetProperty("privacy").GetString().Should().Be("private");
        requestBody.RootElement.GetProperty("name").GetString().Should().StartWith("telepsy-123-");
        requestBody.RootElement.GetProperty("properties").GetProperty("enable_knocking").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task EnsureWaitingRoomEnabledAsync_EnablesKnockingForExistingRoom()
    {
        var handler = new StubHttpMessageHandler("""{"url":"https://telepsy.daily.co/room-123"}""");
        var service = CreateService(handler);

        await service.EnsureWaitingRoomEnabledAsync("https://telepsy.daily.co/room-123");

        handler.RequestUri.Should().Be("https://api.daily.co/v1/rooms/room-123");
        using var requestBody = JsonDocument.Parse(handler.RequestBody!);
        requestBody.RootElement.GetProperty("properties").GetProperty("enable_knocking").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task GenerateMeetingTokenAsync_RequestsTokenForCorrectRoomAndRole()
    {
        var handler = new StubHttpMessageHandler("""{"token":"daily-meeting-token"}""");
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

    private sealed class StubHttpMessageHandler(string responseBody) : HttpMessageHandler
    {
        public string? RequestUri { get; private set; }
        public string? Authorization { get; private set; }
        public string? RequestBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestUri = request.RequestUri?.ToString();
            Authorization = request.Headers.Authorization?.ToString();
            RequestBody = await request.Content!.ReadAsStringAsync(cancellationToken);

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responseBody)
            };
        }
    }
}
