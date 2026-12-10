using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using TelePsy.Domain.Common;
using TelePsy.Domain.DTOs;
using TelePsy.Domain.Entities;

namespace TelePsy.BLL.Interfaces
{
    public interface IMatchingService
    {
        Task<IEnumerable<Psychologist>> GetMatchesForPatientAsync(int patientId, CancellationToken cancellationToken = default);
        Task<Result<MatchingOptionsDto>> GetMatchingOptionsAsync(CancellationToken cancellationToken = default);
        Task<Result<PagedResult<PsychologistMatchResultDto>>> MatchPsychologistsAsync(
            MatchPsychologistsRequestDto request,
            CancellationToken cancellationToken = default);
    }
}
