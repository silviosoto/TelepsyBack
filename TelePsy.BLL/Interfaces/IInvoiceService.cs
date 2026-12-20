using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using TelePsy.Domain.DTOs;
using TelePsy.Domain.Entities;

namespace TelePsy.BLL.Interfaces
{
    public interface IInvoiceService
    {
        Task<Invoice> GeneratePatientInvoiceAsync(int paymentId);
        Task<Invoice> GeneratePsychologistPayoutAsync(
            int psychologistId,
            List<int> appointmentIds,
            string? processedByUserId = null,
            string? processedByName = null,
            CancellationToken cancellationToken = default);
        Task<Invoice> GetInvoiceByIdAsync(int id);
        Task<IEnumerable<Invoice>> GetPatientInvoicesByUserIdAsync(string userId);
        Task<PsychologistPayoutListResponseDto> GetPsychologistPayoutsByUserIdAsync(
            string userId,
            int page = 1,
            int pageSize = 10,
            DateTime? startDate = null,
            DateTime? endDate = null,
            string? search = null,
            CancellationToken cancellationToken = default);
        Task<PsychologistPayoutDetailDto?> GetPsychologistPayoutDetailByUserIdAsync(
            string userId,
            int invoiceId,
            CancellationToken cancellationToken = default);
        Task<IEnumerable<Appointment>> GetUnpaidAppointmentsForPsychologistAsync(int psychologistId);
        Task UpdateGlobalCommissionAsync(decimal rate);
        Task<decimal> GetGlobalCommissionAsync();
    }
}
