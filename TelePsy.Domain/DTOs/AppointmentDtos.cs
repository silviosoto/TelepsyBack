using System;

namespace TelePsy.Domain.DTOs
{
    public class InitiateBookingDto
    {
        public int PsychologistId { get; set; }
        public int TherapyId { get; set; }
        public DateTime ScheduledTime { get; set; }
        public int? PackageSessions { get; set; }
        public string? ReasonForConsultation { get; set; }
    }

    public class BookingResponseDto
    {
        public int AppointmentId { get; set; }
        public string Message { get; set; }
    }

    public class JoinAppointmentSessionDto
    {
        public string Link { get; set; } = string.Empty;
        public string RoomUrl { get; set; } = string.Empty;
        public string Token { get; set; } = string.Empty;
        public string RoomName { get; set; } = string.Empty;
        public bool IsOwner { get; set; }
        public int AppointmentId { get; set; }
        public int PsychologistId { get; set; }
        public int AppointmentStatus { get; set; }
        public bool HasReview { get; set; }
        public DateTime ScheduledTime { get; set; }
        public int DurationMinutes { get; set; }
        public string TherapyName { get; set; } = string.Empty;
        public string ParticipantDisplayName { get; set; } = string.Empty;
        public string CounterpartName { get; set; } = string.Empty;
    }

    public class CheckoutSummaryDto
    {
        public int AppointmentId { get; set; }
        public int InvoiceId { get; set; }
        public string PsychologistName { get; set; }
        public string TherapyName { get; set; }
        public DateTime ScheduledTime { get; set; }
        public decimal Amount { get; set; }
    }

    public class PatientAppointmentDto
    {
        public int Id { get; set; }
        public int PsychologistId { get; set; }
        public string? PsychologistName { get; set; }
        public string? PsychologistSpecialty { get; set; }
        public int TherapyId { get; set; }
        public string? TherapyName { get; set; }
        public DateTime ScheduledTime { get; set; }
        public int DurationMinutes { get; set; }
        public int Status { get; set; }
        public string? VideoLink { get; set; }
        public bool IsPackage { get; set; }
        public int? SessionPackageId { get; set; }
        public string? ReasonForConsultation { get; set; }
        public bool HasReview { get; set; }
        public int? ReviewRating { get; set; }
        public string? ReviewComment { get; set; }
        public bool? ReviewIsAnonymous { get; set; }
    }

    public class PersonSummaryDto
    {
        public string? FirstName { get; set; }
        public string? LastName { get; set; }
    }

    public class PatientSummaryDto
    {
        public int Id { get; set; }
        public PersonSummaryDto? Person { get; set; }
    }

    public class PsychologistAppointmentDto
    {
        public int Id { get; set; }
        public int PatientId { get; set; }
        public PatientSummaryDto? Patient { get; set; }
        public int TherapyId { get; set; }
        public string? TherapyName { get; set; }
        public DateTime ScheduledTime { get; set; }
        public int DurationMinutes { get; set; }
        public int Status { get; set; }
        public string? VideoLink { get; set; }
        public bool IsPackage { get; set; }
        public int? SessionPackageId { get; set; }
        public string? ReasonForConsultation { get; set; }
        public bool HasClinicalHistory { get; set; }
        public bool HasServiceAttentionRecord { get; set; }
        public int? ServiceAttentionRecordId { get; set; }
        public bool HasEvolutionNote { get; set; }
        public int? EvolutionNoteId { get; set; }
        public int? PsychologistInvoiceId { get; set; }
        public bool IsPaidToPsychologist { get; set; }
        public decimal PsychologistPayoutAmount { get; set; }
    }
}
