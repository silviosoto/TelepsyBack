using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using TelePsy.API.Controllers;
using TelePsy.Domain.DTOs;

namespace TelePsy.Tests.Controllers
{
    public class WompiControllerTests
    {
        [Fact]
        public void GetConfiguration_ReturnsEnvironmentStatusWithoutExposingSecrets()
        {
            const string publicKey = "pub_test_public-key";
            const string integritySecret = "test_integrity_secret";
            const string eventSecret = "test_events_secret";
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Wompi:PublicKey"] = publicKey,
                    ["Wompi:IntegritySecret"] = integritySecret,
                    ["Wompi:EventSecret"] = eventSecret,
                    ["Wompi:Environment"] = "test",
                    ["Wompi:RedirectUrl"] = "http://localhost:3000/payment/response"
                })
                .Build();

            var result = new WompiController(configuration).GetConfiguration();
            var status = result.Result.Should().BeOfType<OkObjectResult>()
                .Which.Value.Should().BeOfType<WompiConfigurationStatusDto>()
                .Subject;

            status.Environment.Should().Be("test");
            status.CheckoutConfigurationValid.Should().BeTrue();
            status.EventConfigurationValid.Should().BeTrue();
            status.PublicKey.Should().Be(publicKey);
            status.IntegritySecret.IsConfigured.Should().BeTrue();
            status.IntegritySecret.EnvironmentMatches.Should().BeTrue();
            status.IntegritySecret.Value.Should().Be("[REDACTED]");
            status.EventSecret.IsConfigured.Should().BeTrue();
            status.EventSecret.EnvironmentMatches.Should().BeTrue();
            status.EventSecret.Value.Should().Be("[REDACTED]");

            var serialized = JsonSerializer.Serialize(status);
            serialized.Should().Contain(publicKey);
            serialized.Should().Contain("Wompi__PublicKey");
            serialized.Should().Contain("Wompi__IntegritySecret");
            serialized.Should().Contain("Wompi__EventSecret");
            serialized.Should().Contain("Wompi__Environment");
            serialized.Should().NotContain(integritySecret);
            serialized.Should().NotContain(eventSecret);
        }

        [Fact]
        public void GetConfiguration_ReportsMismatchedEnvironmentAsInvalid()
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Wompi:PublicKey"] = "pub_test_public-key",
                    ["Wompi:IntegritySecret"] = "prod_integrity_secret",
                    ["Wompi:EventSecret"] = "test_events_secret",
                    ["Wompi:Environment"] = "test",
                    ["Wompi:RedirectUrl"] = "https://telepsy.example/payment/response"
                })
                .Build();

            var result = new WompiController(configuration).GetConfiguration();
            var status = result.Result.Should().BeOfType<OkObjectResult>()
                .Which.Value.Should().BeOfType<WompiConfigurationStatusDto>()
                .Subject;

            status.CheckoutConfigurationValid.Should().BeFalse();
            status.IntegritySecret.EnvironmentMatches.Should().BeFalse();
            status.EventConfigurationValid.Should().BeTrue();
        }
    }
}
