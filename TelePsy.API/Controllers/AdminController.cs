using ClosedXML.Excel;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using TelePsy.BLL.Interfaces;
using TelePsy.Domain.DTOs;

namespace TelePsy.API.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize(Roles = "Admin")]
    public class AdminController : ControllerBase
    {
        private readonly IAdminService _adminService;

        public AdminController(IAdminService adminService)
        {
            _adminService = adminService;
        }

        [HttpGet("psychologists/pending")]
        public async Task<IActionResult> GetPendingPsychologists()
        {
            var psychologists = await _adminService.GetPendingPsychologistsAsync();
            return Ok(psychologists);
        }

        [HttpPost("psychologists/{id}/approve")]
        public async Task<IActionResult> ApprovePsychologist(int id)
        {
            try
            {
                await _adminService.ApprovePsychologistAsync(id);
                return Ok();
            }
            catch (System.Exception ex)
            {
                return BadRequest(ex.Message);
            }
        }

        [HttpPost("psychologists/{id}/reject")]
        public async Task<IActionResult> RejectPsychologist(int id, [FromBody] RejectDto dto)
        {
            try
            {
                await _adminService.RejectPsychologistAsync(id, dto.Reason);
                return Ok();
            }
            catch (System.Exception ex)
            {
                return BadRequest(ex.Message);
            }
        }

        [HttpGet("commission")]
        public async Task<IActionResult> GetCommission()
        {
            var rate = await _adminService.GetCommissionRateAsync();
            return Ok(new { Rate = rate });
        }

        [HttpPut("commission")]
        public async Task<IActionResult> UpdateCommission([FromBody] CommissionDto dto)
        {
            await _adminService.UpdateCommissionRateAsync(dto.Rate);
            return Ok();
        }

        [HttpGet("packages/discounts")]
        public async Task<IActionResult> GetPackageDiscounts()
        {
            var discounts = await _adminService.GetPackageDiscountsAsync();
            return Ok(discounts.Select(k => new { Sessions = k.Key, DiscountPercentage = k.Value }));
        }

        [HttpPut("packages/discounts")]
        public async Task<IActionResult> UpdatePackageDiscounts([FromBody] System.Collections.Generic.List<PackageDiscountDto> dto)
        {
            if (dto == null || !dto.Any()) return BadRequest("Invalid discount data");
            var dict = dto.ToDictionary(x => x.Sessions, x => x.DiscountPercentage);
            await _adminService.UpdatePackageDiscountsAsync(dict);
            return Ok();
        }

        [HttpGet("social-links")]
        public async Task<IActionResult> GetSocialLinks(CancellationToken cancellationToken = default)
        {
            var links = await _adminService.GetSocialLinksAsync(cancellationToken);
            return Ok(links);
        }

        [HttpPut("social-links")]
        public async Task<IActionResult> UpdateSocialLinks([FromBody] SocialLinksDto dto, CancellationToken cancellationToken = default)
        {
            if (dto == null)
            {
                return BadRequest(new
                {
                    isSuccess = false,
                    message = "Los datos de redes sociales son obligatorios.",
                    errors = new[] { new { code = "InvalidPayload", message = "Los datos de redes sociales son obligatorios." } }
                });
            }

            var updated = await _adminService.UpdateSocialLinksAsync(dto, cancellationToken);
            return Ok(updated);
        }

        [HttpGet("email-settings")]
        public async Task<IActionResult> GetEmailSettings(CancellationToken cancellationToken = default)
        {
            var settings = await _adminService.GetEmailSettingsAsync(cancellationToken);
            return Ok(settings);
        }

        [HttpPut("email-settings")]
        public async Task<IActionResult> UpdateEmailSettings([FromBody] EmailSettingsDto dto, CancellationToken cancellationToken = default)
        {
            if (dto == null)
            {
                return BadRequest(new
                {
                    isSuccess = false,
                    message = "Los datos de configuración de correo son obligatorios.",
                    errors = new[] { new { code = "InvalidPayload", message = "Los datos de configuración de correo son obligatorios." } }
                });
            }

            var updated = await _adminService.UpdateEmailSettingsAsync(dto, cancellationToken);
            return Ok(updated);
        }

        [HttpPost("email-settings/test")]
        public async Task<IActionResult> SendTestEmail([FromBody] TestEmailRequestDto dto, CancellationToken cancellationToken = default)
        {
            if (dto == null || string.IsNullOrWhiteSpace(dto.RecipientEmail))
            {
                return BadRequest(new
                {
                    isSuccess = false,
                    message = "El correo destinatario es obligatorio.",
                    errors = new[] { new { code = "InvalidPayload", message = "El correo destinatario es obligatorio." } }
                });
            }

            try
            {
                await _adminService.SendTestEmailAsync(dto.RecipientEmail, cancellationToken);
                return Ok(new { message = $"Correo de prueba enviado exitosamente a {dto.RecipientEmail.Trim()}." });
            }
            catch (Exception ex)
            {
                return BadRequest(new { message = $"No se pudo enviar el correo de prueba: {ex.Message}" });
            }
        }

        [HttpGet("patients")]
        public async Task<IActionResult> GetPatients([FromQuery] int page = 1, [FromQuery] int pageSize = 10, [FromQuery] string? search = null, [FromQuery] System.DateTime? date = null)
        {
            try
            {
                var result = await _adminService.GetPatientsAsync(page, pageSize, search, date);
                
                var response = new 
                {
                    Data = result.Patients.Select(p => new
                    {
                        p.Id,
                        FullName = $"{p.Person?.FirstName} {p.Person?.LastName}",
                        Email = p.Person?.User?.Email,
                        Phone = p.Person?.PhoneNumber,
                        CreatedAt = p.Person?.User?.CreatedAt
                    }),
                    TotalCount = result.TotalCount,
                    Page = page,
                    PageSize = pageSize
                };
                return Ok(response);
            }
            catch (System.Exception ex)
            {
                return BadRequest(ex.Message);
            }
        }

        [HttpGet("psychologists")]
        public async Task<IActionResult> GetPsychologists([FromQuery] int page = 1, [FromQuery] int pageSize = 10, [FromQuery] string? search = null, [FromQuery] bool? isVerified = null, [FromQuery] System.DateTime? date = null)
        {
            try
            {
                var result = await _adminService.GetPsychologistsAsync(page, pageSize, search, isVerified, date);
                
                var response = new 
                {
                    Data = result.Psychologists.Select(p => new
                    {
                        p.Id,
                        FullName = $"{p.Person?.FirstName} {p.Person?.LastName}",
                        Email = p.Person?.User?.Email,
                        Phone = p.Person?.PhoneNumber,
                        p.Specialization,
                        p.IsVerified,
                        p.IsActive,
                        CreatedAt = p.Person?.User?.CreatedAt
                    }),
                    TotalCount = result.TotalCount,
                    Page = page,
                    PageSize = pageSize
                };
                return Ok(response);
            }
            catch (System.Exception ex)
            {
                return BadRequest(ex.Message);
            }
        }

        [HttpGet("psychologists/{id}")]
        public async Task<IActionResult> GetPsychologistDetails(int id)
        {
            try
            {
                var p = await _adminService.GetPsychologistDetailsAsync(id);
                if (p == null) return NotFound();

                return Ok(new
                {
                    p.Id,
                    FullName = $"{p.Person?.FirstName} {p.Person?.LastName}",
                    Email = p.Person?.User?.Email,
                    Phone = p.Person?.PhoneNumber,
                    Address = p.Person?.Address,
                    City = p.Person?.City,
                    p.Specialization,
                    p.LicenseNumber,
                    p.University,
                    p.ExperienceYears,
                    p.Bio,
                    p.Hobbies,
                    p.CvPath,
                    p.IsVerified,
                    p.IsActive,
                    CreatedAt = p.Person?.User?.CreatedAt,
                    Specialties = p.Specialties?.Select(s => s.Specialty?.Name),
                    Therapies = p.Therapies?.Select(t => new { t.Therapy?.Name, t.Rate })
                });
            }
            catch (System.Exception ex)
            {
                return BadRequest(ex.Message);
            }
        }

        [HttpGet("psychologists/{id}/appointments")]
        public async Task<IActionResult> GetPsychologistAppointments(int id, [FromQuery] int page = 1, [FromQuery] int pageSize = 10, [FromQuery] string? searchTerm = null, [FromQuery] DateTime? startDate = null, [FromQuery] DateTime? endDate = null)
        {
            try
            {
                var (appointments, totalCount) = await _adminService.GetPsychologistAppointmentsAsync(id, page, pageSize, searchTerm, startDate, endDate);
                return Ok(new
                {
                    Data = appointments.Select(a => new
                    {
                        a.Id,
                        PatientName = $"{a.Patient?.Person?.FirstName} {a.Patient?.Person?.LastName}",
                        TherapyName = a.Therapy?.Name,
                        a.ScheduledTime,
                        a.Status,
                        a.Rate
                    }),
                    TotalCount = totalCount,
                    Page = page,
                    PageSize = pageSize
                });
            }
            catch (System.Exception ex)
            {
                return BadRequest(ex.Message);
            }
        }

        [HttpGet("psychologists/{id}/payments")]
        public async Task<IActionResult> GetPsychologistPayments(int id, [FromQuery] int page = 1, [FromQuery] int pageSize = 10, [FromQuery] string? searchTerm = null, [FromQuery] string? status = null, [FromQuery] DateTime? startDate = null, [FromQuery] DateTime? endDate = null)
        {
            try
            {
                var (payments, totalCount) = await _adminService.GetPsychologistPaymentsAsync(id, page, pageSize, searchTerm, status, startDate, endDate);
                return Ok(new
                {
                    Data = payments.Select(p => new
                    {
                        p.Id,
                        p.Amount,
                        p.Date,
                        p.Status,
                        p.TransactionId,
                        PatientName = $"{p.Appointment?.Patient?.Person?.FirstName} {p.Appointment?.Patient?.Person?.LastName}",
                        AppointmentId = p.AppointmentId
                    }),
                    TotalCount = totalCount,
                    Page = page,
                    PageSize = pageSize
                });
            }
            catch (System.Exception ex)
            {
                return BadRequest(ex.Message);
            }
        }

        [HttpGet("payments")]
        public async Task<IActionResult> GetPaymentManagement([FromQuery] int? psychologistId = null, [FromQuery] int? patientId = null, [FromQuery] string? search = null, [FromQuery] string? status = null, [FromQuery] DateTime? startDate = null, [FromQuery] DateTime? endDate = null, [FromQuery] int page = 1, [FromQuery] int pageSize = 10)
        {
            try
            {
                var (payments, totalCount) = await _adminService.GetPaymentManagementAsync(psychologistId, patientId, search, status, startDate, endDate, page, pageSize);
                return Ok(new
                {
                    Data = payments,
                    TotalCount = totalCount,
                    Page = page,
                    PageSize = pageSize
                });
            }
            catch (System.Exception ex)
            {
                return BadRequest(ex.Message);
            }
        }

        [HttpGet("payments/export")]
        public async Task<IActionResult> ExportPaymentReport([FromQuery] int? psychologistId = null, [FromQuery] int? patientId = null, [FromQuery] string? search = null, [FromQuery] string? status = null, [FromQuery] DateTime? startDate = null, [FromQuery] DateTime? endDate = null)
        {
            try
            {
                var (payments, _) = await _adminService.GetPaymentManagementAsync(psychologistId, patientId, search, status, startDate, endDate, 1, int.MaxValue);
                var orderedPayments = payments
                    .OrderByDescending(p => p.Date)
                    .ToList();

                using var workbook = new XLWorkbook();
                var worksheet = workbook.Worksheets.Add("Reporte de pagos");

                var headers = new[]
                {
                    "Fecha",
                    "Factura",
                    "Paciente",
                    "Psicólogo",
                    "Servicio",
                    "Total",
                    "Comisión",
                    "A pagar",
                    "Paciente asistió",
                    "Psicólogo asistió",
                    "Estado",
                    "Cuenta de pago"
                };

                for (var i = 0; i < headers.Length; i++)
                {
                    worksheet.Cell(1, i + 1).Value = headers[i];
                    worksheet.Cell(1, i + 1).Style.Font.Bold = true;
                    worksheet.Cell(1, i + 1).Style.Fill.BackgroundColor = XLColor.FromHtml("#E7ECFF");
                }

                for (var rowIndex = 0; rowIndex < orderedPayments.Count; rowIndex++)
                {
                    var payment = orderedPayments[rowIndex];
                    var rowNumber = rowIndex + 2;

                    worksheet.Cell(rowNumber, 1).Value = payment.Date.ToString("yyyy-MM-dd");
                    worksheet.Cell(rowNumber, 2).Value = payment.InvoiceNumber ?? string.Empty;
                    worksheet.Cell(rowNumber, 3).Value = payment.PatientName ?? string.Empty;
                    worksheet.Cell(rowNumber, 4).Value = payment.PsychologistName ?? string.Empty;
                    worksheet.Cell(rowNumber, 5).Value = payment.ServiceName ?? string.Empty;
                    worksheet.Cell(rowNumber, 6).Value = (double)payment.TotalAmount;
                    worksheet.Cell(rowNumber, 7).Value = (double)payment.PlatformCommission;
                    worksheet.Cell(rowNumber, 8).Value = (double)payment.PsychologistShare;
                    worksheet.Cell(rowNumber, 9).Value = payment.PatientAttended ? "Sí" : "No";
                    worksheet.Cell(rowNumber, 10).Value = payment.PsychologistAttended ? "Sí" : "No";
                    worksheet.Cell(rowNumber, 11).Value = payment.IsPaidToPsychologist ? "Pagado" : "Pendiente";
                    worksheet.Cell(rowNumber, 12).Value = payment.PsychologistPaymentAccount ?? string.Empty;
                }

                worksheet.Columns(1, 12).AdjustToContents();
                worksheet.Range(1, 1, 1, 12).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                worksheet.Range(1, 1, orderedPayments.Count + 1, 12).Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                worksheet.Range(1, 1, orderedPayments.Count + 1, 12).Style.Border.InsideBorder = XLBorderStyleValues.Thin;

                using var stream = new MemoryStream();
                workbook.SaveAs(stream);
                stream.Position = 0;

                var fileName = $"reporte-pagos-{DateTime.UtcNow:yyyyMMdd-HHmmss}.xlsx";
                return File(stream.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileName);
            }
            catch (System.Exception ex)
            {
                return BadRequest(ex.Message);
            }
        }

        [HttpGet("payments/all")]
        public async Task<IActionResult> GetAllPayments([FromQuery] int page = 1, [FromQuery] int pageSize = 10, [FromQuery] string? search = null, [FromQuery] string? identification = null, [FromQuery] string? status = null, [FromQuery] DateTime? startDate = null, [FromQuery] DateTime? endDate = null)
        {
            try
            {
                var (payments, totalCount) = await _adminService.GetAllPaymentsAsync(page, pageSize, search, identification, status, startDate, endDate);
                return Ok(new
                {
                    Data = payments,
                    TotalCount = totalCount,
                    Page = page,
                    PageSize = pageSize
                });
            }
            catch (System.Exception ex)
            {
                return BadRequest(ex.Message);
            }
        }

        [HttpPost("payments/payout")]
        public async Task<IActionResult> ProcessPsychologistPayout(
            [FromBody] PsychologistPayoutRequestDto request,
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

                await _adminService.ProcessPsychologistPayoutAsync(
                    request,
                    processedByUserId,
                    processedByName,
                    cancellationToken);

                return Ok(new { Message = "Payout processed successfully" });
            }
            catch (System.Exception ex)
            {
                return BadRequest(ex.Message);
            }
        }

        [HttpPost("payments/{id}/mark-paid")]
        public async Task<IActionResult> MarkPaymentAsPaid(int id)
        {
            try
            {
                await _adminService.MarkPaymentAsPaidAsync(id);
                return Ok(new { Message = "Payment marked as paid manually" });
            }
            catch (System.Exception ex)
            {
                return BadRequest(ex.Message);
            }
        }
    }

    public class RejectDto
    {
        public string Reason { get; set; } = string.Empty;
    }

    public class CommissionDto
    {
        public decimal Rate { get; set; }
    }

    public class PackageDiscountDto
    {
        public int Sessions { get; set; }
        public decimal DiscountPercentage { get; set; }
    }
}
