using System;

namespace TelePsy.Domain.Entities
{
    public class Review
    {
        public int Id { get; set; }

        public int AppointmentId { get; set; }
        public Appointment Appointment { get; set; } = null!;

        public int PatientId { get; set; }
        public Patient Patient { get; set; } = null!;

        public int PsychologistId { get; set; }
        public Psychologist Psychologist { get; set; } = null!;

        public int Rating { get; set; } // 1 to 5
        public string? Comment { get; set; }
        public bool IsAnonymous { get; set; } = true;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}

