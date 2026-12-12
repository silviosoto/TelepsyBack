using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using TelePsy.Domain.Entities;
using TelePsy.Domain.DTOs;

namespace TelePsy.BLL.Interfaces
{
    public interface IAdminService
    {
        Task<IEnumerable<Psychologist>> GetPendingPsychologistsAsync();
        Task ApprovePsychologistAsync(int psychologistId);
        Task RejectPsychologistAsync(int psychologistId, string reason);
        Task<decimal> GetCommissionRateAsync();
        Task UpdateCommissionRateAsync(decimal rate);
        Task<Dictionary<int, decimal>> GetPackageDiscountsAsync();
        Task UpdatePackageDiscountsAsync(Dictionary<int, decimal> discounts);
        Task<SocialLinksDto> GetSocialLinksAsync(CancellationToken cancellationToken = default);
        Task<SocialLinksDto> UpdateSocialLinksAsync(SocialLinksDto dto, CancellationToken cancellationToken = default);
        Task<EmailSettingsDto> GetEmailSettingsAsync(CancellationToken cancellationToken = default);
        Task<EmailSettingsDto> UpdateEmailSettingsAsync(EmailSettingsDto dto, CancellationToken cancellationToken = default);
        Task SendTestEmailAsync(string recipientEmail, CancellationToken cancellationToken = default);
        Task<(IEnumerable<Patient> Patients, int TotalCount)> GetPatientsAsync(int page, int pageSize, string? searchTerm, DateTime? creationDate);
        Task<(IEnumerable<Psychologist> Psychologists, int TotalCount)> GetPsychologistsAsync(int page, int pageSize, string? searchTerm, bool? isVerified, DateTime? creationDate);
        Task<Psychologist?> GetPsychologistDetailsAsync(int id);
        Task<(IEnumerable<Appointment> Appointments, int TotalCount)> GetPsychologistAppointmentsAsync(int psychologistId, int page, int pageSize, string? searchTerm, DateTime? startDate, DateTime? endDate);
        Task<(IEnumerable<Payment> Payments, int TotalCount)> GetPsychologistPaymentsAsync(int psychologistId, int page = 1, int pageSize = 10, string? searchTerm = null, string? status = null, DateTime? startDate = null, DateTime? endDate = null);
        Task<(IEnumerable<PaymentManagementDto> Payments, int TotalCount)> GetPaymentManagementAsync(int? psychologistId = null, int? patientId = null, string? searchTerm = null, string? status = null, DateTime? startDate = null, DateTime? endDate = null, int page = 1, int pageSize = 10);
        Task<(IEnumerable<AdminPaymentViewDto> Payments, int TotalCount)> GetAllPaymentsAsync(int page = 1, int pageSize = 10, string? searchTerm = null, string? patientIdenitification = null, string? status = null, DateTime? startDate = null, DateTime? endDate = null);
        Task ProcessPsychologistPayoutAsync(
            PsychologistPayoutRequestDto request,
            string? processedByUserId = null,
            string? processedByName = null,
            CancellationToken cancellationToken = default);
        Task MarkPaymentAsPaidAsync(int paymentId);
    }
}
