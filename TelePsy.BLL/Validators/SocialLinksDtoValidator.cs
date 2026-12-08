using System;
using FluentValidation;
using TelePsy.Domain.DTOs;

namespace TelePsy.BLL.Validators
{
    public class SocialLinksDtoValidator : AbstractValidator<SocialLinksDto>
    {
        public SocialLinksDtoValidator()
        {
            ConfigureUrlRule(RuleFor(x => x.WhatsAppUrl), "WhatsApp");
            ConfigureUrlRule(RuleFor(x => x.InstagramUrl), "Instagram");
            ConfigureUrlRule(RuleFor(x => x.FacebookUrl), "Facebook");
            ConfigureUrlRule(RuleFor(x => x.TwitterUrl), "X / Twitter");
            ConfigureUrlRule(RuleFor(x => x.LinkedInUrl), "LinkedIn");
            ConfigureUrlRule(RuleFor(x => x.TikTokUrl), "TikTok");
            ConfigureUrlRule(RuleFor(x => x.YouTubeUrl), "YouTube");
        }

        private static void ConfigureUrlRule(IRuleBuilderInitial<SocialLinksDto, string?> ruleBuilder, string networkName)
        {
            ruleBuilder
                .MaximumLength(500)
                .WithMessage($"La URL de {networkName} no puede superar los 500 caracteres.")
                .Must(BeValidHttpOrHttpsUrl)
                .When(x => true)
                .WithMessage($"La URL de {networkName} debe ser una dirección válida que inicie con http:// o https://.");
        }

        private static bool BeValidHttpOrHttpsUrl(string? url)
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                return true;
            }

            return Uri.TryCreate(url.Trim(), UriKind.Absolute, out var parsed)
                && (parsed.Scheme == Uri.UriSchemeHttp || parsed.Scheme == Uri.UriSchemeHttps);
        }
    }
}
