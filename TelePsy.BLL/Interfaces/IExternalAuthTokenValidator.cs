using System.Threading;
using System.Threading.Tasks;

namespace TelePsy.BLL.Interfaces
{
    public record ExternalAuthPayload(
        string Provider,
        string ProviderUserId,
        string? Email,
        bool EmailVerified,
        string? FirstName,
        string? LastName);

    public interface IExternalAuthTokenValidator
    {
        Task<ExternalAuthPayload> ValidateGoogleTokenAsync(string idToken, CancellationToken cancellationToken = default);
    }
}
