namespace TelePsy.Domain.Entities
{
    public class PaymentAttempt
    {
        public int Id { get; set; }
        public int PaymentId { get; set; }
        public Payment Payment { get; set; } = null!;
        public string Provider { get; set; } = string.Empty;
        public string ProviderReference { get; set; } = string.Empty;
        public string? GatewayTransactionId { get; set; }
        public decimal Amount { get; set; }
        public string Currency { get; set; } = "COP";
        public string Status { get; set; } = "Pending";
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? UpdatedAt { get; set; }
    }
}
