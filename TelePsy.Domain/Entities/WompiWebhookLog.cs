namespace TelePsy.Domain.Entities
{
    public class WompiWebhookLog
    {
        public int Id { get; set; }
        public string EventType { get; set; } = string.Empty;
        public string Environment { get; set; } = string.Empty;
        public string? Reference { get; set; }
        public string? TransactionId { get; set; }
        public string? TransactionStatus { get; set; }
        public string? Currency { get; set; }
        public long? AmountInCents { get; set; }
        public long EventTimestamp { get; set; }
        public DateTime ReceivedAt { get; set; } = DateTime.UtcNow;
        public bool? SignatureValid { get; set; }
        public bool? ChecksumHeaderMatches { get; set; }
        public string ProcessingStatus { get; set; } = "Received";
        public string? ProcessingMessage { get; set; }
    }
}
