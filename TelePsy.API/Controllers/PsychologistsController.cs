using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TelePsy.BLL.Interfaces;
using TelePsy.Domain.Common;
using TelePsy.Domain.DTOs;

namespace TelePsy.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class PsychologistsController : ControllerBase
    {
        private readonly IMatchingService _matchingService;
        private readonly IValidator<MatchPsychologistsRequestDto> _validator;

        public PsychologistsController(
            IMatchingService matchingService,
            IValidator<MatchPsychologistsRequestDto> validator)
        {
            _matchingService = matchingService;
            _validator = validator;
        }

        [HttpGet("/api/matching/options")]
        [AllowAnonymous]
        public async Task<IActionResult> GetMatchingOptions(CancellationToken cancellationToken)
        {
            var result = await _matchingService.GetMatchingOptionsAsync(cancellationToken);
            if (!result.IsSuccess)
            {
                return BadRequest(result);
            }

            return Ok(result);
        }

        [HttpPost("match")]
        [AllowAnonymous]
        public async Task<IActionResult> MatchPsychologists(
            [FromBody] MatchPsychologistsRequestDto request,
            CancellationToken cancellationToken)
        {
            if (request == null)
            {
                return BadRequest(Result<PagedResult<PsychologistMatchResultDto>>.Failure(
                    "InvalidRequest",
                    "Los criterios de búsqueda son obligatorios."));
            }

            var validationResult = await _validator.ValidateAsync(request, cancellationToken);
            if (!validationResult.IsValid)
            {
                var errors = validationResult.Errors
                    .Select(e => new ErrorDetail(
                        string.IsNullOrWhiteSpace(e.ErrorCode) ? e.PropertyName : e.ErrorCode,
                        e.ErrorMessage))
                    .ToList();

                return UnprocessableEntity(Result<PagedResult<PsychologistMatchResultDto>>.Failure(errors));
            }

            var result = await _matchingService.MatchPsychologistsAsync(request, cancellationToken);
            if (!result.IsSuccess)
            {
                return BadRequest(result);
            }

            return Ok(result);
        }

        [HttpGet("match/{patientId}")]
        [Authorize]
        public async Task<IActionResult> GetMatches(int patientId, CancellationToken cancellationToken)
        {
            var matches = await _matchingService.GetMatchesForPatientAsync(patientId, cancellationToken);
            return Ok(matches);
        }
    }
}
