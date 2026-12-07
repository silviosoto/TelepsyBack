using System.Text.Json;
using System.Text.Json.Serialization;

namespace TelePsy.Domain.DTOs
{
    public sealed class WompiCheckoutData
    {
        public string PublicKey { get; init; } = string.Empty;
        public string Currency { get; init; } = "COP";
        public long AmountInCents { get; init; }
        public string Reference { get; init; } = string.Empty;
        public string IntegritySignature { get; init; } = string.Empty;
        public string RedirectUrl { get; init; } = string.Empty;
    }

    public sealed class WompiEventRequest
    {
        [JsonPropertyName("event")]
        public string Event { get; init; } = string.Empty;

        [JsonPropertyName("data")]
        public JsonElement Data { get; init; }

        [JsonPropertyName("environment")]
        public string Environment { get; init; } = string.Empty;

        [JsonPropertyName("signature")]
        public WompiEventSignature? Signature { get; init; } = new();

        [JsonPropertyName("timestamp")]
        public long Timestamp { get; init; }
    }

    public sealed class WompiEventSignature
    {
        [JsonPropertyName("properties")]
        public List<string>? Properties { get; init; } = new();

        [JsonPropertyName("checksum")]
        public string Checksum { get; init; } = string.Empty;
    }

    public sealed class PaymentStatusDto
    {
        public string Reference { get; init; } = string.Empty;
        public string Status { get; init; } = string.Empty;
        public decimal Amount { get; init; }
        public string Currency { get; init; } = "COP";
        public string? TransactionId { get; init; }
    }

    public sealed class WompiConfigurationStatusDto
    {
        [JsonPropertyName("Wompi__Environment")]
        public string Environment { get; init; } = string.Empty;

        [JsonPropertyName("Wompi__PublicKey")]
        public string? PublicKey { get; init; }

        public string PublicKeyEnvironment { get; init; } = "unknown";
        public int PublicKeyLength { get; init; }

        [JsonPropertyName("Wompi__IntegritySecret")]
        public WompiSecretStatusDto IntegritySecret { get; init; } = new();

        [JsonPropertyName("Wompi__EventSecret")]
        public WompiSecretStatusDto EventSecret { get; init; } = new();

        public bool RedirectUrlConfigured { get; init; }
        public string? RedirectUrlHost { get; init; }
        public bool RedirectUrlValid { get; init; }
        public bool CheckoutConfigurationValid { get; init; }
        public bool EventConfigurationValid { get; init; }
    }

    public sealed class WompiSecretStatusDto
    {
        public bool IsConfigured { get; init; }
        public bool EnvironmentMatches { get; init; }
        public string Value => "[REDACTED]";
    }
}
