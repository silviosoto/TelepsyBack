namespace TelePsy.Domain.DTOs
{
    public class EmailSettingsDto
    {
        public string FromName { get; set; } = "Salumia";
        public string FromEmail { get; set; } = string.Empty;
        public string ReplyToEmail { get; set; } = string.Empty;
        public string SupportEmail { get; set; } = string.Empty;
    }

    public class TestEmailRequestDto
    {
        public string RecipientEmail { get; set; } = string.Empty;
    }
}
