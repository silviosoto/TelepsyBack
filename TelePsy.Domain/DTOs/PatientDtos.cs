using System;

namespace TelePsy.Domain.DTOs
{
    public class PatientListItemDto
    {
        public int Id { get; set; }
        public string FullName { get; set; } = string.Empty;
        public string? Email { get; set; }
        public string? Phone { get; set; }
        public string? ProfilePicturePath { get; set; }
        public DateTime? LastAppointmentDate { get; set; }
        public int SessionCount { get; set; }
    }

    public class PatientProfileDto
    {
        public string FirstName { get; set; } = string.Empty;
        public string LastName { get; set; } = string.Empty;
        public DateTime? DateOfBirth { get; set; }
        public string? Gender { get; set; }
        public string? DocumentType { get; set; }
        public string? DocumentNumber { get; set; }
        public string? City { get; set; }
        public string? State { get; set; }
        public string? Hobbies { get; set; }
    }

    public class PatientDetailDto
    {
        public int Id { get; set; }
        public string FullName { get; set; } = string.Empty;
        public string FirstName { get; set; } = string.Empty;
        public string LastName { get; set; } = string.Empty;
        public string? Email { get; set; }
        public string? Phone { get; set; }
        public DateTime? DateOfBirth { get; set; }
        public string? Gender { get; set; }
        public string? DocumentType { get; set; }
        public string? DocumentNumber { get; set; }
        public string? City { get; set; }
        public string? Address { get; set; }
        public string? Occupation { get; set; }
        public string? EmergencyContact { get; set; }
    }
}
