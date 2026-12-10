using System;
using System.Collections.Generic;
using TelePsy.Domain.Enums;

namespace TelePsy.Domain.DTOs
{
    public class MatchPsychologistsRequestDto
    {
        public List<int> SpecialtyIds { get; set; } = new();
        public List<TimeSlotBand> PreferredTimeBands { get; set; } = new();
        public string? DayPreference { get; set; } = "Any"; // "Weekdays" | "Weekends" | "Any"
        public int? DepartmentId { get; set; }
        public int? CityId { get; set; }
        public bool AnyLocation { get; set; } = true;
        public int PageNumber { get; set; } = 1;
        public int PageSize { get; set; } = 9;
    }

    public class PsychologistMatchResultDto
    {
        public int Id { get; set; }
        public string FirstName { get; set; } = string.Empty;
        public string LastName { get; set; } = string.Empty;
        public string Specialization { get; set; } = string.Empty;
        public string Bio { get; set; } = string.Empty;
        public string City { get; set; } = string.Empty;
        public string State { get; set; } = string.Empty;
        public int ExperienceYears { get; set; }
        public decimal SessionRate { get; set; }
        public double AverageRating { get; set; }
        public int ReviewsCount { get; set; }
        public string? ProfilePicturePath { get; set; }
        public bool IsVerified { get; set; }

        public List<string> Specialties { get; set; } = new();
        public List<string> Services { get; set; } = new();
        public List<TimeSlotBand> AvailableTimeBands { get; set; } = new();

        public int MatchScore { get; set; }
        public string MatchTier { get; set; } = "Good"; // "Excellent" | "Great" | "Good"
        public bool IsFallbackMatch { get; set; }
        public List<string> MatchedCriteria { get; set; } = new();
        public List<string> UnmatchedCriteria { get; set; } = new();
        public DateTime? NextAvailableSlot { get; set; }
    }

    public class MatchingOptionsDto
    {
        public List<MatchingSpecialtyOptionDto> Specialties { get; set; } = new();
        public List<MatchingDepartmentOptionDto> Departments { get; set; } = new();
        public List<MatchingTimeBandOptionDto> TimeBands { get; set; } = new();
    }

    public class MatchingSpecialtyOptionDto
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? Description { get; set; }
    }

    public class MatchingDepartmentOptionDto
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
    }

    public class MatchingTimeBandOptionDto
    {
        public TimeSlotBand Band { get; set; }
        public string Label { get; set; } = string.Empty;
        public string RangeLabel { get; set; } = string.Empty;
    }
}
