using FluentValidation;
using TelePsy.Domain.DTOs;

namespace TelePsy.BLL.Validators
{
    public class CreateReviewDtoValidator : AbstractValidator<CreateReviewDto>
    {
        public CreateReviewDtoValidator()
        {
            RuleFor(x => x.AppointmentId)
                .GreaterThan(0)
                .WithMessage("El identificador de la cita es obligatorio.");

            RuleFor(x => x.Rating)
                .InclusiveBetween(1, 5)
                .WithMessage("La puntuación debe estar entre 1 y 5 estrellas.");

            RuleFor(x => x.Comment)
                .MaximumLength(1000)
                .When(x => !string.IsNullOrEmpty(x.Comment))
                .WithMessage("El comentario no puede superar los 1000 caracteres.");
        }
    }
}

