using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TelePsy.BLL.Configuration;
using TelePsy.BLL.Interfaces;
using TelePsy.Domain.Entities;

namespace TelePsy.BLL.Services
{
    public class DailyVideoService : IVideoService
    {
        private readonly HttpClient _httpClient;
        private readonly DailySettings _dailySettings;
        private readonly ILogger<DailyVideoService> _logger;

        public DailyVideoService(
            HttpClient httpClient,
            IOptions<DailySettings> dailySettings,
            ILogger<DailyVideoService> logger)
        {
            _httpClient = httpClient;
            _dailySettings = dailySettings.Value;
            _logger = logger;
        }

        public async Task<string> GenerateMeetingLinkAsync(Appointment appointment)
        {
            var roomExpiration = CalculateRoomExpiration(appointment);

            var room = await PostAsync<DailyRoomResponse>(
                "rooms",
                new DailyRoomRequest
                {
                    Name = $"telepsy-{appointment.Id}-{Guid.NewGuid():N}",
                    Privacy = "private",
                    Properties = new DailyRoomProperties
                    {
                        EnableKnocking = true,
                        ExpiresAt = roomExpiration.ToUnixTimeSeconds()
                    }
                });

            if (string.IsNullOrWhiteSpace(room.Url))
            {
                throw new InvalidOperationException("Daily no devolvió la URL de la sala.");
            }

            _logger.LogInformation(
                "Created Daily room for appointment {AppointmentId} expiring at {ExpiresAtUtc}",
                appointment.Id,
                roomExpiration);
            return room.Url;
        }

        private static DateTimeOffset CalculateRoomExpiration(Appointment appointment)
        {
            var minimumExpiration = DateTimeOffset.UtcNow.AddHours(24);
            if (appointment.ScheduledTime == default)
            {
                return minimumExpiration;
            }

            var scheduledUtc = appointment.ScheduledTime.Kind == DateTimeKind.Unspecified
                ? DateTime.SpecifyKind(appointment.ScheduledTime, DateTimeKind.Utc)
                : appointment.ScheduledTime.ToUniversalTime();

            var durationMinutes = appointment.DurationMinutes > 0 ? appointment.DurationMinutes : 60;
            var scheduledExpiration = new DateTimeOffset(scheduledUtc, TimeSpan.Zero)
                .AddMinutes(durationMinutes)
                .AddHours(24);

            return scheduledExpiration > minimumExpiration ? scheduledExpiration : minimumExpiration;
        }

        public async Task EnsureWaitingRoomEnabledAsync(string roomUrl)
        {
            var roomName = GetRoomName(roomUrl);
            await PostAsync<DailyRoomResponse>(
                $"rooms/{Uri.EscapeDataString(roomName)}",
                new DailyRoomUpdateRequest
                {
                    Properties = new DailyRoomProperties
                    {
                        EnableKnocking = true
                    }
                });
        }

        public async Task<string> EnsureRoomReadyAsync(Appointment appointment)
        {
            if (!IsMeetingLink(appointment.VideoLink))
            {
                return await GenerateMeetingLinkAsync(appointment);
            }

            var roomName = GetRoomName(appointment.VideoLink);
            var roomExpiration = CalculateRoomExpiration(appointment);

            var updatedRoom = await TryPostAsync<DailyRoomResponse>(
                $"rooms/{Uri.EscapeDataString(roomName)}",
                new DailyRoomUpdateRequest
                {
                    Properties = new DailyRoomProperties
                    {
                        EnableKnocking = true,
                        ExpiresAt = roomExpiration.ToUnixTimeSeconds()
                    }
                });

            if (updatedRoom.IsNotFound)
            {
                _logger.LogWarning(
                    "Daily room {RoomName} for appointment {AppointmentId} was not found (likely expired). Recreating room.",
                    roomName,
                    appointment.Id);
                return await GenerateMeetingLinkAsync(appointment);
            }

            return !string.IsNullOrWhiteSpace(updatedRoom.Value?.Url)
                ? updatedRoom.Value.Url
                : appointment.VideoLink;
        }

        public async Task<string> GenerateMeetingTokenAsync(
            string roomUrl,
            string userName,
            bool isOwner,
            DateTimeOffset expiresAt)
        {
            var roomName = GetRoomName(roomUrl);

            var response = await PostAsync<DailyTokenResponse>(
                "meeting-tokens",
                new DailyTokenRequest
                {
                    Properties = new DailyTokenProperties
                    {
                        RoomName = roomName,
                        UserName = userName,
                        IsOwner = isOwner,
                        ExpiresAt = expiresAt.ToUnixTimeSeconds()
                    }
                });

            if (string.IsNullOrWhiteSpace(response.Token))
            {
                throw new InvalidOperationException("Daily no devolvió un token para la sala.");
            }

            return response.Token;
        }

        public bool IsMeetingLink(string? link)
        {
            return Uri.TryCreate(link, UriKind.Absolute, out var uri)
                && uri.Scheme == Uri.UriSchemeHttps
                && uri.Host.EndsWith(".daily.co", StringComparison.OrdinalIgnoreCase);
        }

        private string GetRoomName(string roomUrl)
        {
            if (!Uri.TryCreate(roomUrl, UriKind.Absolute, out var uri) || !IsMeetingLink(roomUrl))
            {
                throw new InvalidOperationException("La URL de la sala de Daily no es válida.");
            }

            var roomName = uri.AbsolutePath.Trim('/');
            if (string.IsNullOrWhiteSpace(roomName) || roomName.Contains('/'))
            {
                throw new InvalidOperationException("No se pudo determinar el nombre de la sala de Daily.");
            }

            return roomName;
        }

        private async Task<TResponse> PostAsync<TResponse>(string endpoint, object payload)
        {
            var response = await TryPostAsync<TResponse>(endpoint, payload, allowNotFound: false);
            return response.Value!;
        }

        private async Task<(bool IsNotFound, TResponse? Value)> TryPostAsync<TResponse>(
            string endpoint,
            object payload,
            bool allowNotFound = true)
        {
            if (string.IsNullOrWhiteSpace(_dailySettings.ApiKey))
            {
                throw new InvalidOperationException(
                    "No está configurada la API key de Daily. Configura Daily:ApiKey en user secrets o variables de entorno.");
            }

            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _dailySettings.ApiKey);
            request.Content = JsonContent.Create(payload);

            using var response = await _httpClient.SendAsync(request);
            if (allowNotFound && response.StatusCode == HttpStatusCode.NotFound)
            {
                return (true, default);
            }

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError(
                    "Daily API request to {Endpoint} failed with status {StatusCode}",
                    endpoint,
                    (int)response.StatusCode);

                throw new InvalidOperationException(
                    $"Falló la solicitud a Daily (HTTP {(int)response.StatusCode}). Verifica la API key y la configuración.");
            }

            var result = await response.Content.ReadFromJsonAsync<TResponse>();
            if (result == null)
            {
                throw new InvalidOperationException($"Daily devolvió una respuesta vacía para {endpoint}.");
            }

            return (false, result);
        }

        private sealed class DailyRoomRequest
        {
            [JsonPropertyName("name")]
            public string Name { get; init; } = string.Empty;

            [JsonPropertyName("privacy")]
            public string Privacy { get; init; } = "private";

            [JsonPropertyName("properties")]
            public DailyRoomProperties Properties { get; init; } = new();
        }

        private sealed class DailyRoomUpdateRequest
        {
            [JsonPropertyName("properties")]
            public DailyRoomProperties Properties { get; init; } = new();
        }

        private sealed class DailyRoomProperties
        {
            [JsonPropertyName("enable_knocking")]
            public bool EnableKnocking { get; init; }

            [JsonPropertyName("exp")]
            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
            public long? ExpiresAt { get; init; }
        }

        private sealed class DailyRoomResponse
        {
            [JsonPropertyName("url")]
            public string? Url { get; init; }
        }

        private sealed class DailyTokenRequest
        {
            [JsonPropertyName("properties")]
            public DailyTokenProperties Properties { get; init; } = new();
        }

        private sealed class DailyTokenProperties
        {
            [JsonPropertyName("room_name")]
            public string RoomName { get; init; } = string.Empty;

            [JsonPropertyName("user_name")]
            public string UserName { get; init; } = string.Empty;

            [JsonPropertyName("is_owner")]
            public bool IsOwner { get; init; }

            [JsonPropertyName("exp")]
            public long ExpiresAt { get; init; }
        }

        private sealed class DailyTokenResponse
        {
            [JsonPropertyName("token")]
            public string? Token { get; init; }
        }
    }
}
