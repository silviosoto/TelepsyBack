using System.Threading.Tasks;
using TelePsy.Domain.Entities;

namespace TelePsy.BLL.Interfaces
{
    public interface IVideoService
    {
        Task<string> GenerateMeetingLinkAsync(Appointment appointment);
        Task EnsureWaitingRoomEnabledAsync(string roomUrl);
        Task<string> EnsureRoomReadyAsync(Appointment appointment);
        Task<string> GenerateMeetingTokenAsync(
            string roomUrl,
            string userName,
            bool isOwner,
            DateTimeOffset expiresAt);
        bool IsMeetingLink(string? link);
    }
}
