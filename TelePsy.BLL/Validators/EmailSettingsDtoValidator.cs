using FluentValidation;
using TelePsy.Domain.DTOs;

namespace TelePsy.BLL.Validators
{
    public class EmailSettingsDtoValidator : AbstractValidator<EmailSettingsDto>
    {
        public EmailSettingsDtoValidator()
        {
            RuleFor(x => x.FromName)
                .NotEmpty().WithMessage("El nombre del remitente es obligatorio.")
                .MaximumLength(100).WithMessage("El nombre del remitente no puede superar los 100 caracteres.")
                .Must(NotContainHeaderInjectionChars)
                .WithMessage("El nombre del remitente contiene caracteres no permitidos.");

            RuleFor(x => x.FromEmail)
                .NotEmpty().WithMessage("El correo remitente es obligatorio.")
                .EmailAddress().WithMessage("Ingresa un correo remitente válido.")
                .MaximumLength(254).WithMessage("El correo remitente no puede superar los 254 caracteres.");

            RuleFor(x => x.ReplyToEmail)
                .EmailAddress().WithMessage("Ingresa un correo de respuesta (Reply-To) válido.")
                .MaximumLength(254).WithMessage("El correo de respuesta no puede superar los 254 caracteres.")
                .When(x => !string.IsNullOrWhiteSpace(x.ReplyToEmail));

            RuleFor(x => x.SupportEmail)
                .EmailAddress().WithMessage("Ingresa un correo de soporte válido.")
                .MaximumLength(254).WithMessage("El correo de soporte no puede superar los 254 caracteres.")
                .When(x => !string.IsNullOrWhiteSpace(x.SupportEmail));
        }

        private static bool NotContainHeaderInjectionChars(string? value)
        {
            if (string.IsNullOrEmpty(value)) return true;
            return value.IndexOfAny(new[] { '\r', '\n', '<', '>' }) < 0;
        }
    }

    public class TestEmailRequestDtoValidator : AbstractValidator<TestEmailRequestDto>
    {
        public TestEmailRequestDtoValidator()
        {
            RuleFor(x => x.RecipientEmail)
                .NotEmpty().WithMessage("El correo destinatario de prueba es obligatorio.")
                .EmailAddress().WithMessage("Ingresa un correo destinatario válido.")
                .MaximumLength(254).WithMessage("El correo destinatario no puede superar los 254 caracteres.");
        }
    }
}
