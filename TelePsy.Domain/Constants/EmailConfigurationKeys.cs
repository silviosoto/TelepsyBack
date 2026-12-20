namespace TelePsy.Domain.Constants
{
    public static class EmailConfigurationKeys
    {
        public const string FromName = "Email_FromName";
        public const string FromEmail = "Email_FromEmail";
        public const string ReplyToEmail = "Email_ReplyToEmail";
        public const string SupportEmail = "Email_SupportEmail";

        public static readonly string[] All =
        {
            FromName,
            FromEmail,
            ReplyToEmail,
            SupportEmail
        };
    }
}
