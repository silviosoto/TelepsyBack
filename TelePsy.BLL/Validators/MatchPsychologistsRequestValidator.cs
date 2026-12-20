using System;
using System.Linq;
using FluentValidation;
using TelePsy.Domain.DTOs;

namespace TelePsy.BLL.Validators
{
    public class MatchPsychologistsRequestValidator : AbstractValidator<MatchPsychologistsRequestDto>
    {
        private static readonly string[] AllowedDayPreferences = { "Any", "Weekdays", "Weekends" };

        public MatchPsychologistsRequestValidator()
        {
            RuleFor(x => x.PageNumber)
                .GreaterThanOrEqualTo(1)
                .WithErrorCode("InvalidPageNumber")
                .WithMessage("El número de página debe ser mayor o igual a 1.");

            RuleFor(x => x.PageSize)
                .InclusiveBetween(1, 50)
                .WithErrorCode("InvalidPageSize")
                .WithMessage("El tamaño de página debe estar entre 1 y 50.");

            RuleFor(x => x.SpecialtyIds)
                .Must(ids => ids == null || ids.Count <= 5)
                .WithErrorCode("TooManySpecialties")
                .WithMessage("Puedes seleccionar máximo 5 especialidades.");

            RuleForEach(x => x.SpecialtyIds)
                .GreaterThan(0)
                .WithErrorCode("InvalidSpecialtyId")
                .WithMessage("El identificador de especialidad no es válido.");

            RuleForEach(x => x.PreferredTimeBands)
                .IsInEnum()
                .WithErrorCode("InvalidTimeBand")
                .WithMessage("La franja horaria seleccionada no es válida.");

            RuleFor(x => x.DayPreference)
                .Must(pref => string.IsNullOrWhiteSpace(pref) ||
                              AllowedDayPreferences.Contains(pref, StringComparer.OrdinalIgnoreCase))
                .WithErrorCode("InvalidDayPreference")
                .WithMessage("La preferencia de días debe ser Any, Weekdays o Weekends.");

            RuleFor(x => x.DepartmentId)
                .GreaterThan(0)
                .When(x => x.DepartmentId.HasValue)
                .WithErrorCode("InvalidDepartmentId")
                .WithMessage("El departamento seleccionado no es válido.");

            RuleFor(x => x.CityId)
                .GreaterThan(0)
                .When(x => x.CityId.HasValue)
                .WithErrorCode("InvalidCityId")
                .WithMessage("La ciudad seleccionada no es válida.");
        }
    }
}
