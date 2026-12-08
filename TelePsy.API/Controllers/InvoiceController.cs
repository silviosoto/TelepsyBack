using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using TelePsy.BLL.Interfaces;

namespace TelePsy.API.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class InvoiceController : ControllerBase
    {
        private readonly IInvoiceService _invoiceService;

        public InvoiceController(IInvoiceService invoiceService)
        {
            _invoiceService = invoiceService;
        }

        [HttpGet("my-invoices")]
        [Authorize(Roles = "Patient")]
        public async Task<IActionResult> GetMyInvoices()
        {
            try
            {
                var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                if (string.IsNullOrEmpty(userId)) return Unauthorized();

                var result = await _invoiceService.GetPatientInvoicesByUserIdAsync(userId);
                return Ok(result);
            }
            catch (Exception ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        [HttpGet("my-payouts")]
        [Authorize(Roles = "Psychologist")]
        public async Task<IActionResult> GetMyPayouts(
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 10,
            [FromQuery] DateTime? startDate = null,
            [FromQuery] DateTime? endDate = null,
            [FromQuery] string? search = null,
            CancellationToken cancellationToken = default)
        {
            try
            {
                var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                if (string.IsNullOrEmpty(userId)) return Unauthorized();

                var result = await _invoiceService.GetPsychologistPayoutsByUserIdAsync(
                    userId,
                    page,
                    pageSize,
                    startDate,
                    endDate,
                    search,
                    cancellationToken);

                return Ok(result);
            }
            catch (Exception ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        [HttpGet("my-payouts/{id:int}")]
        [Authorize(Roles = "Psychologist")]
        public async Task<IActionResult> GetMyPayoutDetail(int id, CancellationToken cancellationToken = default)
        {
            try
            {
                var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                if (string.IsNullOrEmpty(userId)) return Unauthorized();

                var detail = await _invoiceService.GetPsychologistPayoutDetailByUserIdAsync(userId, id, cancellationToken);
                if (detail == null)
                {
                    return NotFound(new { message = "Liquidación no encontrada." });
                }

                return Ok(detail);
            }
            catch (Exception ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        [HttpPost("patient/generate/{paymentId}")]
        public async Task<IActionResult> GeneratePatientInvoice(int paymentId)
        {
            try
            {
                var invoice = await _invoiceService.GeneratePatientInvoiceAsync(paymentId);
                return Ok(invoice);
            }
            catch (Exception ex)
            {
                return BadRequest(ex.Message);
            }
        }

        [HttpGet("{id:int}")]
        public async Task<IActionResult> GetInvoiceById(int id)
        {
            var invoice = await _invoiceService.GetInvoiceByIdAsync(id);
            if (invoice == null) return NotFound();
            return Ok(invoice);
        }

        [HttpGet("psychologist/{psychologistId}/unpaid-sessions")]
        public async Task<IActionResult> GetUnpaidSessions(int psychologistId)
        {
            var sessions = await _invoiceService.GetUnpaidAppointmentsForPsychologistAsync(psychologistId);
            return Ok(sessions);
        }

        [HttpPost("psychologist/payout")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> GeneratePsychologistPayout(
            [FromBody] PayoutRequestDto request,
            CancellationToken cancellationToken = default)
        {
            try
            {
                var processedByUserId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                var firstName = User.FindFirst("FirstName")?.Value;
                var lastName = User.FindFirst("LastName")?.Value;
                var fullName = $"{firstName} {lastName}".Trim();
                var processedByName = !string.IsNullOrWhiteSpace(fullName)
                    ? fullName
                    : User.FindFirst(ClaimTypes.Name)?.Value;

                var invoice = await _invoiceService.GeneratePsychologistPayoutAsync(
                    request.PsychologistId,
                    request.AppointmentIds,
                    processedByUserId,
                    processedByName,
                    cancellationToken);

                return Ok(invoice);
            }
            catch (Exception ex)
            {
                return BadRequest(ex.Message);
            }
        }

        [HttpPost("admin/config/commission")]
        public async Task<IActionResult> UpdateCommission([FromBody] CommissionUpdateDto request)
        {
            await _invoiceService.UpdateGlobalCommissionAsync(request.Rate);
            return Ok();
        }

        [HttpGet("admin/config/commission")]
        public async Task<IActionResult> GetCommission()
        {
            var rate = await _invoiceService.GetGlobalCommissionAsync();
            return Ok(new { Rate = rate });
        }
    }

    public class PayoutRequestDto
    {
        public int PsychologistId { get; set; }
        public List<int> AppointmentIds { get; set; } = new();
    }

    public class CommissionUpdateDto
    {
        public decimal Rate { get; set; }
    }
}
