using System;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TelePsy.BLL.Interfaces;
using TelePsy.BLL.Services;
using TelePsy.Domain.DTOs;

namespace TelePsy.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class ReviewsController : ControllerBase
    {
        private readonly IReviewService _reviewService;

        public ReviewsController(IReviewService reviewService)
        {
            _reviewService = reviewService;
        }

        private string? GetCurrentUserId()
        {
            return User.FindFirstValue(ClaimTypes.NameIdentifier);
        }

        [HttpPost]
        [Authorize(Roles = "Patient")]
        public async Task<IActionResult> Create([FromBody] CreateReviewDto dto, CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId();
            if (string.IsNullOrEmpty(userId))
            {
                return Unauthorized(new
                {
                    isSuccess = false,
                    message = "Usuario no autenticado.",
                    errors = new[] { new { code = "Unauthorized", message = "Usuario no autenticado." } }
                });
            }

            try
            {
                var created = await _reviewService.CreateReviewAsync(userId, dto, cancellationToken);
                return StatusCode(201, created);
            }
            catch (ReviewDomainException ex)
            {
                return StatusCode(ex.StatusCode, new
                {
                    isSuccess = false,
                    message = ex.Message,
                    errors = new[] { new { code = ex.Code, message = ex.Message } }
                });
            }
            catch (Exception)
            {
                return BadRequest(new
                {
                    isSuccess = false,
                    message = "No se pudo guardar la reseña. Inténtalo nuevamente.",
                    errors = new[] { new { code = "UnexpectedError", message = "No se pudo guardar la reseña. Inténtalo nuevamente." } }
                });
            }
        }

        [HttpGet("psychologist/{psychologistId:int}")]
        [AllowAnonymous]
        public async Task<IActionResult> GetForPsychologist(
            int psychologistId,
            [FromQuery] int pageNumber = 1,
            [FromQuery] int pageSize = 10,
            CancellationToken cancellationToken = default)
        {
            var result = await _reviewService.GetPsychologistReviewsAsync(psychologistId, pageNumber, pageSize, cancellationToken);
            return Ok(result);
        }

        [HttpGet("appointment/{appointmentId:int}/eligibility")]
        [Authorize(Roles = "Patient")]
        public async Task<IActionResult> GetAppointmentEligibility(int appointmentId, CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId();
            if (string.IsNullOrEmpty(userId))
            {
                return Unauthorized(new
                {
                    isSuccess = false,
                    message = "Usuario no autenticado.",
                    errors = new[] { new { code = "Unauthorized", message = "Usuario no autenticado." } }
                });
            }

            try
            {
                var eligibility = await _reviewService.GetAppointmentReviewEligibilityAsync(appointmentId, userId, cancellationToken);
                return Ok(eligibility);
            }
            catch (ReviewDomainException ex)
            {
                return StatusCode(ex.StatusCode, new
                {
                    isSuccess = false,
                    message = ex.Message,
                    errors = new[] { new { code = ex.Code, message = ex.Message } }
                });
            }
        }
    }
}

