using System;
using System.Collections.Generic;

namespace TelePsy.Domain.DTOs
{
    public class PayoutChargeDto
    {
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public decimal? Percentage { get; set; }
        public decimal Amount { get; set; }
    }

    public class PsychologistPayoutSummaryDto
    {
        public int Id { get; set; }
        public string InvoiceNumber { get; set; } = string.Empty;
        public DateTime IssueDate { get; set; }
        public string Status { get; set; } = string.Empty;
        public int SessionCount { get; set; }
        public int PackageSessionCount { get; set; }
        public int IndividualSessionCount { get; set; }
        public decimal GrossAmount { get; set; }
        public decimal TotalCommission { get; set; }
        public decimal TotalCharges { get; set; }
        public decimal NetAmount { get; set; }
        public string ProcessedByName { get; set; } = string.Empty;
        public string? ProcessedByEmail { get; set; }
        public string? PaymentAccount { get; set; }
    }

    public class PsychologistPayoutListResponseDto
    {
        public List<PsychologistPayoutSummaryDto> Items { get; set; } = new();
        public int TotalCount { get; set; }
        public int Page { get; set; }
        public int PageSize { get; set; }
        public int TotalPages => PageSize > 0 ? (int)Math.Ceiling((double)TotalCount / PageSize) : 0;
        public decimal SummaryGrossAmount { get; set; }
        public decimal SummaryTotalCharges { get; set; }
        public decimal SummaryNetAmount { get; set; }
        public int SummaryTotalSessions { get; set; }
    }

    public class PsychologistPayoutItemDto
    {
        public int DetailId { get; set; }
        public int? AppointmentId { get; set; }
        public string Description { get; set; } = string.Empty;
        public DateTime? SessionDateTime { get; set; }
        public int DurationMinutes { get; set; }
        public int? PatientId { get; set; }
        public string PatientName { get; set; } = string.Empty;
        public string? PatientDocument { get; set; }
        public string TherapyName { get; set; } = string.Empty;

        public bool IsPackage { get; set; }
        public int? SessionPackageId { get; set; }
        public int? PackageTotalSessions { get; set; }
        public decimal? PackageDiscountPercentage { get; set; }
        public decimal? PackageTotalPaid { get; set; }

        public decimal BaseSessionPrice { get; set; }
        public decimal PackageDiscountAmount { get; set; }
        public decimal SessionPrice { get; set; }
        public decimal CommissionPercentage { get; set; }
        public decimal CommissionAmount { get; set; }
        public decimal TotalCharges { get; set; }
        public decimal NetAmount { get; set; }
        public List<PayoutChargeDto> Charges { get; set; } = new();
    }

    public class PsychologistPayoutDetailDto
    {
        public int Id { get; set; }
        public string InvoiceNumber { get; set; } = string.Empty;
        public DateTime IssueDate { get; set; }
        public string Status { get; set; } = string.Empty;
        public int PsychologistId { get; set; }
        public string PsychologistName { get; set; } = string.Empty;
        public string? PaymentAccount { get; set; }

        public string? ProcessedByUserId { get; set; }
        public string ProcessedByName { get; set; } = string.Empty;
        public string? ProcessedByEmail { get; set; }

        public int SessionCount { get; set; }
        public int PackageSessionCount { get; set; }
        public int IndividualSessionCount { get; set; }
        public decimal BaseGrossAmount { get; set; }
        public decimal TotalPackageDiscount { get; set; }
        public decimal GrossAmount { get; set; }
        public decimal TotalCommission { get; set; }
        public decimal TotalCharges { get; set; }
        public decimal NetAmount { get; set; }
        public List<PayoutChargeDto> ChargesSummary { get; set; } = new();
        public List<PsychologistPayoutItemDto> Items { get; set; } = new();
    }
}

