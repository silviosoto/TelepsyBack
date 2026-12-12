using Google.Apis.Auth;
using Microsoft.Extensions.Configuration;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TelePsy.BLL.Interfaces;

namespace TelePsy.BLL.Services
{
    public class ExternalAuthTokenValidator : IExternalAuthTokenValidator
    {
        private readonly IConfiguration _configuration;

        public ExternalAuthTokenValidator(IConfiguration configuration)
        {
            _configuration = configuration;
        }

        public async Task<ExternalAuthPayload> ValidateGoogleTokenAsync(string idToken, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(idToken))
                throw new Exception("El token de Google es obligatorio.");

            var audiences = ParseConfiguredClientIds(_configuration["Authentication:Google:ClientId"], "YOUR_GOOGLE_CLIENT_ID");
            if (audiences.Count == 0)
                throw new Exception("El inicio de sesión con Google no está configurado en el servidor.");

            cancellationToken.ThrowIfCancellationRequested();

            GoogleJsonWebSignature.Payload payload;
            try
            {
                var settings = new GoogleJsonWebSignature.ValidationSettings
                {
                    Audience = audiences
                };

                payload = await GoogleJsonWebSignature.ValidateAsync(idToken, settings);
            }
            catch (InvalidJwtException)
            {
                throw new Exception("El token de Google es inválido o ha expirado.");
            }

            if (string.IsNullOrWhiteSpace(payload.Subject))
                throw new Exception("El token de Google no contiene un identificador de usuario válido.");

            if (!payload.EmailVerified || string.IsNullOrWhiteSpace(payload.Email))
                throw new Exception("La cuenta de Google debe tener un correo electrónico verificado.");

            var firstName = payload.GivenName;
            var lastName = payload.FamilyName;
            if (string.IsNullOrWhiteSpace(firstName) && !string.IsNullOrWhiteSpace(payload.Name))
            {
                var parts = payload.Name.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                firstName = parts.Length > 0 ? parts[0] : null;
                if (string.IsNullOrWhiteSpace(lastName) && parts.Length > 1)
                {
                    lastName = parts[1];
                }
            }

            return new ExternalAuthPayload(
                Provider: "Google",
                ProviderUserId: payload.Subject,
                Email: payload.Email,
                EmailVerified: payload.EmailVerified,
                FirstName: firstName,
                LastName: lastName);
        }

        private static List<string> ParseConfiguredClientIds(string? rawValue, string placeholder)
        {
            if (string.IsNullOrWhiteSpace(rawValue))
                return new List<string>();

            return rawValue
                .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(id => !string.IsNullOrWhiteSpace(id) && !string.Equals(id, placeholder, StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.Ordinal)
                .ToList();
        }
    }
}
