using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using TelePsy.BLL.Services;
using TelePsy.Domain.DTOs;

namespace TelePsy.Tests
{
    public class WompiSignatureVerifierTests
    {
        [Fact]
        public void GenerateIntegritySignature_UsesWompiConcatenationAndSha256()
        {
            const string reference = "TP-20-attempt";
            const long amountInCents = 9500000;
            const string currency = "COP";
            const string secret = "integrity-test-secret";
            var input = $"{reference}{amountInCents}{currency}{secret}";
            var expected = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input))).ToLowerInvariant();

            var actual = WompiSignatureVerifier.GenerateIntegritySignature(
                reference,
                amountInCents,
                currency,
                secret);

            actual.Should().Be(expected);
        }

        [Fact]
        public void VerifyEvent_UsesPropertiesInSuppliedOrder()
        {
            const string secret = "events-test-secret";
            using var document = JsonDocument.Parse(
                """{"transaction":{"id":"tx-1","status":"APPROVED","amount_in_cents":10000}}""");
            const long timestamp = 123456;
            var properties = new[] { "transaction.id", "transaction.status", "transaction.amount_in_cents" };
            var input = $"tx-1APPROVED10000{timestamp}{secret}";
            var checksum = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input)));
            var request = new WompiEventRequest
            {
                Event = "transaction.updated",
                Data = document.RootElement,
                Environment = "test",
                Timestamp = timestamp,
                Signature = new WompiEventSignature
                {
                    Properties = properties.ToList(),
                    Checksum = checksum
                }
            };

            WompiSignatureVerifier.VerifyEvent(request, secret).Should().BeTrue();
        }

        [Fact]
        public void VerifyEvent_RejectsChecksumWithChangedPayload()
        {
            const string secret = "events-test-secret";
            using var document = JsonDocument.Parse(
                """{"transaction":{"id":"tx-1","status":"DECLINED","amount_in_cents":10000}}""");
            var originalInput = $"tx-1APPROVED10000{123456}{secret}";
            var originalChecksum = Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(originalInput)));
            var request = new WompiEventRequest
            {
                Event = "transaction.updated",
                Data = document.RootElement,
                Environment = "test",
                Timestamp = 123456,
                Signature = new WompiEventSignature
                {
                    Properties = new List<string> { "transaction.id", "transaction.status", "transaction.amount_in_cents" },
                    Checksum = originalChecksum
                }
            };

            WompiSignatureVerifier.VerifyEvent(request, secret).Should().BeFalse();
        }

        [Fact]
        public void ToAmountInCents_RejectsValuesWithFractionalCent()
        {
            WompiPaymentService.ToAmountInCents(100000m).Should().Be(10000000);
            FluentActions.Invoking(() => WompiPaymentService.ToAmountInCents(0.005m))
                .Should()
                .Throw<ArgumentOutOfRangeException>();
        }
    }
}
