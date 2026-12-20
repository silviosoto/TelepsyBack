using System;
using System.Collections.Generic;

namespace TelePsy.Domain.DTOs
{
    public class CreateReviewDto
    {
        public int AppointmentId { get; set; }
        public int Rating { get; set; }
        public string? Comment { get; set; }
        public bool IsAnonymous { get; set; } = true;
    }

    public class PublicReviewDto
    {
        public int Id { get; set; }
        public int AppointmentId { get; set; }
        public int PsychologistId { get; set; }
        public int Rating { get; set; }
        public string? Comment { get; set; }
        public bool IsAnonymous { get; set; }
        public string AuthorDisplayName { get; set; } = "Paciente Verificado";
        public string AuthorInitials { get; set; } = "PV";
        public string? TherapyName { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class PsychologistReviewsResponseDto
    {
        public int PsychologistId { get; set; }
        public double AverageRating { get; set; }
        public int TotalCount { get; set; }
        public int PageNumber { get; set; }
        public int PageSize { get; set; }
        public int TotalPages { get; set; }
        public Dictionary<int, int> RatingDistribution { get; set; } = new();
        public List<PublicReviewDto> Items { get; set; } = new();
    }

    public class AppointmentReviewEligibilityDto
    {
        public int AppointmentId { get; set; }
        public int PsychologistId { get; set; }
        public string? PsychologistName { get; set; }
        public string? TherapyName { get; set; }
        public bool CanReview { get; set; }
        public bool HasReview { get; set; }
        public string? Reason { get; set; }
        public PublicReviewDto? ExistingReview { get; set; }
    }
}

