using System;
using System.Collections.Generic;

namespace TelePsy.Domain.Entities
{
    public class Payment
    {
        public int Id { get; set; }
        public decimal Amount { get; set; }
        public DateTime Date { get; set; }
        public string Status { get; set; } // Pending, Completed, Failed, Voided, Refunded
        public string TransactionId { get; set; } // Latest gateway transaction ID or pending reference

        public int AppointmentId { get; set; }
        public Appointment Appointment { get; set; }

        public int? PatientInvoiceId { get; set; }
        public Invoice PatientInvoice { get; set; }

        public ICollection<PaymentAttempt> Attempts { get; set; } = new List<PaymentAttempt>();
    }
}
