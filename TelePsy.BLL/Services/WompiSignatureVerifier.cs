using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TelePsy.Domain.DTOs;

namespace TelePsy.BLL.Services
{
    public static class WompiSignatureVerifier
    {
        public static string GenerateIntegritySignature(
            string reference,
            long amountInCents,
            string currency,
            string integritySecret)
        {
            var value = string.Concat(
                reference,
                amountInCents.ToString(CultureInfo.InvariantCulture),
                currency,
                integritySecret);

            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
        }

        public static bool VerifyEvent(WompiEventRequest request, string eventSecret)
        {
            var signature = request.Signature;
            if (signature?.Properties == null ||
                signature.Properties.Count == 0 ||
                string.IsNullOrWhiteSpace(signature.Checksum) ||
                string.IsNullOrWhiteSpace(eventSecret))
            {
                return false;
            }

            var values = new StringBuilder();
            foreach (var property in signature.Properties)
            {
                if (string.IsNullOrWhiteSpace(property) ||
                    !TryResolveProperty(request.Data, property, out var value))
                {
                    return false;
                }

                values.Append(value);
            }

            values.Append(request.Timestamp.ToString(CultureInfo.InvariantCulture));
            values.Append(eventSecret);

            if (signature.Checksum.Length != 64)
            {
                return false;
            }

            byte[] suppliedChecksum;
            try
            {
                suppliedChecksum = Convert.FromHexString(signature.Checksum);
            }
            catch (FormatException)
            {
                return false;
            }

            var expectedChecksum = SHA256.HashData(Encoding.UTF8.GetBytes(values.ToString()));
            return CryptographicOperations.FixedTimeEquals(expectedChecksum, suppliedChecksum);
        }

        private static bool TryResolveProperty(JsonElement data, string path, out string value)
        {
            value = string.Empty;
            var current = data;

            foreach (var segment in path.Split('.', StringSplitOptions.RemoveEmptyEntries))
            {
                if (current.ValueKind != JsonValueKind.Object ||
                    !current.TryGetProperty(segment, out current))
                {
                    return false;
                }
            }

            switch (current.ValueKind)
            {
                case JsonValueKind.String:
                    value = current.GetString() ?? string.Empty;
                    return true;
                case JsonValueKind.Number:
                case JsonValueKind.True:
                case JsonValueKind.False:
                    value = current.GetRawText();
                    return true;
                default:
                    return false;
            }
        }
    }
}
