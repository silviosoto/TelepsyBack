using System.Threading;
using System.Threading.Tasks;
using TelePsy.Domain.DTOs;

namespace TelePsy.BLL.Interfaces
{
    public interface IReviewService
    {
        Task<PublicReviewDto> CreateReviewAsync(string userId, CreateReviewDto dto, CancellationToken cancellationToken = default);
        Task<PsychologistReviewsResponseDto> GetPsychologistReviewsAsync(int psychologistId, int pageNumber = 1, int pageSize = 10, CancellationToken cancellationToken = default);
        Task<AppointmentReviewEligibilityDto> GetAppointmentReviewEligibilityAsync(int appointmentId, string userId, CancellationToken cancellationToken = default);
    }
}

