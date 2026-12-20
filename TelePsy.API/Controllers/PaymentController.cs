using System;
using System.Globalization;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using TelePsy.BLL.Interfaces;
using TelePsy.Domain.DTOs;

namespace TelePsy.API.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class PaymentController : ControllerBase
    {
        private readonly IPaymentService _paymentService;
        private readonly ILegacyPayUPaymentService _legacyPayUService;
        private readonly ILogger<PaymentController> _logger;

        public PaymentController(
            IPaymentService paymentService,
            ILegacyPayUPaymentService legacyPayUService,
            ILogger<PaymentController> logger)
        {
            _paymentService = paymentService;
            _legacyPayUService = legacyPayUService;
            _logger = logger;
        }

        [HttpGet("checkout/{invoiceId}")]
        [Authorize(Roles = "Patient")]
        public async Task<IActionResult> GetCheckoutData(int invoiceId)
        {
            try
            {
                var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
                if (string.IsNullOrWhiteSpace(userId))
                {
                    return Unauthorized();
                }

                var checkoutData = await _paymentService.CreatePaymentRequestAsync(invoiceId, userId);
                return Ok(checkoutData);
            }
            catch (KeyNotFoundException)
            {
                return NotFound(new { message = "Invoice not found." });
            }
            catch (UnauthorizedAccessException)
            {
                return Forbid();
            }
            catch (InvalidOperationException exception)
            {
                return Conflict(new { message = exception.Message });
            }
        }

        [HttpGet("status")]
        [Authorize(Roles = "Patient")]
        public async Task<IActionResult> GetPaymentStatus([FromQuery] string reference)
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrWhiteSpace(userId))
            {
                return Unauthorized();
            }

            var status = await _paymentService.GetPaymentStatusAsync(reference, userId);
            return status == null ? NotFound() : Ok(status);
        }

        [HttpPost("events")]
        [AllowAnonymous]
        public async Task<IActionResult> WompiEvent(
            [FromBody] WompiEventRequest request,
            [FromHeader(Name = "X-Event-Checksum")] string? checksum)
        {
            var processed = await _paymentService.ProcessWompiEventAsync(request, checksum);
            return processed
                ? Ok()
                : BadRequest(new { message = "Wompi event validation or processing failed." });
        }

        [HttpPost("confirmation")]
        [AllowAnonymous]
        public async Task<IActionResult> PayUConfirmation([FromForm] PayUWebhookRequest request)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(request.state_pol) ||
                    string.IsNullOrWhiteSpace(request.reference_sale) ||
                    string.IsNullOrWhiteSpace(request.value))
                {
                    return BadRequest(new { message = "Required PayU confirmation fields are missing." });
                }

                var state = int.Parse(request.state_pol, CultureInfo.InvariantCulture);
                var value = request.value.Replace(',', '.');
                var amount = decimal.Parse(value, CultureInfo.InvariantCulture);

                var data = new PayUConfirmationData
                {
                    MerchantId = request.merchant_id ?? string.Empty,
                    ReferenceCode = request.reference_sale,
                    Amount = amount,
                    Currency = request.currency ?? string.Empty,
                    State = state,
                    Signature = request.sign ?? string.Empty,
                    TransactionId = request.transaction_id ?? string.Empty,
                    ResponseMessage = request.response_message_pol ?? string.Empty
                };

                var processed = await _legacyPayUService.ProcessPaymentConfirmationAsync(data);
                return processed
                    ? Ok()
                    : BadRequest(new { message = "PayU confirmation failed signature or payment validation." });
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "PayU confirmation processing failed.");
                return StatusCode(500);
            }
        }
    }

    public sealed class PayUWebhookRequest
    {
        public string? merchant_id { get; set; }
        public string? state_pol { get; set; }
        public string? reference_sale { get; set; }
        public string? reference_pol { get; set; }
        public string? sign { get; set; }
        public string? value { get; set; }
        public string? currency { get; set; }
        public string? transaction_id { get; set; }
        public string? response_message_pol { get; set; }
    }
}
