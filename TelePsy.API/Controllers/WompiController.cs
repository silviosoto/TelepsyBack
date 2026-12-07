using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using TelePsy.Domain.DTOs;

namespace TelePsy.API.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public sealed class WompiController : ControllerBase
    {
        private readonly IConfiguration _configuration;

        public WompiController(IConfiguration configuration)
        {
            _configuration = configuration;
        }

        [HttpGet("configuration")]
        [AllowAnonymous]
        [ProducesResponseType(typeof(WompiConfigurationStatusDto), StatusCodes.Status200OK)]
        public ActionResult<WompiConfigurationStatusDto> GetConfiguration()
        {
            var environment = _configuration["Wompi:Environment"] ?? "test";
            var publicKey = _configuration["Wompi:PublicKey"] ?? string.Empty;
            var integritySecret = _configuration["Wompi:IntegritySecret"] ?? string.Empty;
            var eventSecret = _configuration["Wompi:EventSecret"] ?? string.Empty;
            var redirectUrl = _configuration["Wompi:RedirectUrl"] ?? string.Empty;

            var publicKeyEnvironment = GetCredentialEnvironment(publicKey, "pub_test_", "pub_prod_");
            var integritySecretEnvironment = GetCredentialEnvironment(
                integritySecret,
                "test_integrity_",
                "prod_integrity_");
            var eventSecretEnvironment = GetCredentialEnvironment(
                eventSecret,
                "test_events_",
                "prod_events_");
            var environmentIsValid = environment is "test" or "prod";
            var redirectUrlIsValid = Uri.TryCreate(redirectUrl, UriKind.Absolute, out var redirectUri) &&
                (redirectUri.Scheme == Uri.UriSchemeHttps || redirectUri.IsLoopback);

            return Ok(new WompiConfigurationStatusDto
            {
                Environment = environment,
                PublicKey = string.IsNullOrWhiteSpace(publicKey) ? null : publicKey,
                PublicKeyEnvironment = publicKeyEnvironment,
                PublicKeyLength = publicKey.Length,
                IntegritySecret = new WompiSecretStatusDto
                {
                    IsConfigured = !string.IsNullOrWhiteSpace(integritySecret),
                    EnvironmentMatches = integritySecretEnvironment == environment
                },
                EventSecret = new WompiSecretStatusDto
                {
                    IsConfigured = !string.IsNullOrWhiteSpace(eventSecret),
                    EnvironmentMatches = eventSecretEnvironment == environment
                },
                RedirectUrlConfigured = !string.IsNullOrWhiteSpace(redirectUrl),
                RedirectUrlHost = redirectUri?.Host,
                RedirectUrlValid = redirectUrlIsValid,
                CheckoutConfigurationValid = environmentIsValid &&
                    publicKeyEnvironment == environment &&
                    integritySecretEnvironment == environment &&
                    redirectUrlIsValid,
                EventConfigurationValid = environmentIsValid &&
                    eventSecretEnvironment == environment
            });
        }

        private static string GetCredentialEnvironment(string value, string testPrefix, string productionPrefix)
        {
            if (value.StartsWith(testPrefix, StringComparison.Ordinal))
            {
                return "test";
            }

            if (value.StartsWith(productionPrefix, StringComparison.Ordinal))
            {
                return "prod";
            }

            return "unknown";
        }
    }
}
