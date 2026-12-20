using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TelePsy.BLL.Interfaces;
using TelePsy.DAL.Repositories;
using TelePsy.Domain.DTOs;
using TelePsy.Domain.Entities;
using TelePsy.Domain.Enums;

namespace TelePsy.BLL.Services
{
    public class ReviewDomainException : Exception
    {
        public string Code { get; }
        public int StatusCode { get; }

        public ReviewDomainException(string code, string message, int statusCode = 400)
            : base(message)
        {
            Code = code;
            StatusCode = statusCode;
        }
    }

    public class ReviewService : IReviewService
    {
        private readonly IUnitOfWork _unitOfWork;

        public ReviewService(IUnitOfWork unitOfWork)
        {
            _unitOfWork = unitOfWork;
        }

        public async Task<PublicReviewDto> CreateReviewAsync(string userId, CreateReviewDto dto, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (dto == null)
            {
                throw new ReviewDomainException("InvalidRequest", "Los datos de la reseña son obligatorios.", 400);
            }

            if (dto.Rating < 1 || dto.Rating > 5)
            {
                throw new ReviewDomainException("InvalidRating", "La puntuación debe estar entre 1 y 5 estrellas.", 422);
            }

            var normalizedComment = string.IsNullOrWhiteSpace(dto.Comment) ? null : dto.Comment.Trim();
            if (normalizedComment != null && normalizedComment.Length > 1000)
            {
                throw new ReviewDomainException("CommentTooLong", "El comentario no puede superar los 1000 caracteres.", 422);
            }

            var patient = await _unitOfWork.Repository<Patient>().GetFirstOrDefaultAsync(
                p => p.Person.UserId == userId,
                includeProperties: "Person"
            );

            if (patient == null)
            {
                throw new ReviewDomainException("PatientNotFound", "No se encontró el perfil de paciente asociado a tu cuenta.", 404);
            }

            var appointment = await _unitOfWork.Repository<Appointment>().GetFirstOrDefaultAsync(
                a => a.Id == dto.AppointmentId,
                includeProperties: "Therapy,Review"
            );

            if (appointment == null)
            {
                throw new ReviewDomainException("AppointmentNotFound", "La cita indicada no existe.", 404);
            }

            if (appointment.PatientId != patient.Id)
            {
                throw new ReviewDomainException("ForbiddenAppointment", "Solo puedes calificar tus propias consultas.", 403);
            }

            if (appointment.Status != AppointmentStatus.Completed)
            {
                throw new ReviewDomainException("AppointmentNotCompleted", "Solo es posible calificar consultas que ya fueron completadas.", 422);
            }

            var existingReview = appointment.Review ?? await _unitOfWork.Repository<Review>().GetFirstOrDefaultAsync(
                r => r.AppointmentId == appointment.Id
            );

            if (existingReview != null)
            {
                throw new ReviewDomainException("ReviewAlreadyExists", "Esta consulta ya fue calificada anteriormente.", 409);
            }

            var review = new Review
            {
                AppointmentId = appointment.Id,
                PatientId = patient.Id,
                PsychologistId = appointment.PsychologistId,
                Rating = dto.Rating,
                Comment = normalizedComment,
                IsAnonymous = dto.IsAnonymous,
                CreatedAt = DateTime.UtcNow,
                Patient = patient,
                Appointment = appointment
            };

            await _unitOfWork.Repository<Review>().AddAsync(review);
            await _unitOfWork.CompleteAsync();

            return MapToPublicDto(review);
        }

        public async Task<PsychologistReviewsResponseDto> GetPsychologistReviewsAsync(
            int psychologistId,
            int pageNumber = 1,
            int pageSize = 10,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var safePageNumber = Math.Max(1, pageNumber);
            var safePageSize = Math.Clamp(pageSize, 1, 50);

            var allReviews = (await _unitOfWork.Repository<Review>().GetAsync(
                r => r.PsychologistId == psychologistId,
                orderBy: q => q.OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id),
                includeProperties: "Patient.Person,Appointment.Therapy"
            )).ToList();

            var totalCount = allReviews.Count;
            var averageRating = totalCount > 0
                ? Math.Round(allReviews.Average(r => r.Rating), 1)
                : 0.0;

            var distribution = new Dictionary<int, int>
            {
                [5] = 0,
                [4] = 0,
                [3] = 0,
                [2] = 0,
                [1] = 0
            };

            foreach (var review in allReviews)
            {
                if (distribution.ContainsKey(review.Rating))
                {
                    distribution[review.Rating]++;
                }
            }

            var totalPages = totalCount > 0 ? (int)Math.Ceiling(totalCount / (double)safePageSize) : 0;
            var pagedItems = allReviews
                .Skip((safePageNumber - 1) * safePageSize)
                .Take(safePageSize)
                .Select(MapToPublicDto)
                .ToList();

            return new PsychologistReviewsResponseDto
            {
                PsychologistId = psychologistId,
                AverageRating = averageRating,
                TotalCount = totalCount,
                PageNumber = safePageNumber,
                PageSize = safePageSize,
                TotalPages = totalPages,
                RatingDistribution = distribution,
                Items = pagedItems
            };
        }

        public async Task<AppointmentReviewEligibilityDto> GetAppointmentReviewEligibilityAsync(
            int appointmentId,
            string userId,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var patient = await _unitOfWork.Repository<Patient>().GetFirstOrDefaultAsync(
                p => p.Person.UserId == userId,
                includeProperties: "Person"
            );

            if (patient == null)
            {
                throw new ReviewDomainException("PatientNotFound", "No se encontró el perfil de paciente asociado a tu cuenta.", 404);
            }

            var appointment = await _unitOfWork.Repository<Appointment>().GetFirstOrDefaultAsync(
                a => a.Id == appointmentId,
                includeProperties: "Psychologist.Person,Therapy,Review"
            );

            if (appointment == null)
            {
                throw new ReviewDomainException("AppointmentNotFound", "La cita indicada no existe.", 404);
            }

            if (appointment.PatientId != patient.Id)
            {
                throw new ReviewDomainException("ForbiddenAppointment", "No tienes permiso para consultar esta cita.", 403);
            }

            var existingReview = appointment.Review ?? await _unitOfWork.Repository<Review>().GetFirstOrDefaultAsync(
                r => r.AppointmentId == appointment.Id,
                includeProperties: "Patient.Person,Appointment.Therapy"
            );

            var psychologistName = appointment.Psychologist?.Person != null
                ? $"{appointment.Psychologist.Person.FirstName} {appointment.Psychologist.Person.LastName}".Trim()
                : null;

            if (existingReview != null)
            {
                if (existingReview.Patient == null) existingReview.Patient = patient;
                if (existingReview.Appointment == null) existingReview.Appointment = appointment;

                return new AppointmentReviewEligibilityDto
                {
                    AppointmentId = appointment.Id,
                    PsychologistId = appointment.PsychologistId,
                    PsychologistName = psychologistName,
                    TherapyName = appointment.Therapy?.Name,
                    CanReview = false,
                    HasReview = true,
                    Reason = "Ya calificaste esta consulta.",
                    ExistingReview = MapToPublicDto(existingReview)
                };
            }

            if (appointment.Status != AppointmentStatus.Completed)
            {
                return new AppointmentReviewEligibilityDto
                {
                    AppointmentId = appointment.Id,
                    PsychologistId = appointment.PsychologistId,
                    PsychologistName = psychologistName,
                    TherapyName = appointment.Therapy?.Name,
                    CanReview = false,
                    HasReview = false,
                    Reason = "La consulta aún no figura como completada."
                };
            }

            return new AppointmentReviewEligibilityDto
            {
                AppointmentId = appointment.Id,
                PsychologistId = appointment.PsychologistId,
                PsychologistName = psychologistName,
                TherapyName = appointment.Therapy?.Name,
                CanReview = true,
                HasReview = false
            };
        }

        internal static PublicReviewDto MapToPublicDto(Review review)
        {
            var (displayName, initials) = BuildAuthorIdentity(review.IsAnonymous, review.Patient?.Person);

            return new PublicReviewDto
            {
                Id = review.Id,
                AppointmentId = review.AppointmentId,
                PsychologistId = review.PsychologistId,
                Rating = review.Rating,
                Comment = review.Comment,
                IsAnonymous = review.IsAnonymous,
                AuthorDisplayName = displayName,
                AuthorInitials = initials,
                TherapyName = review.Appointment?.Therapy?.Name,
                CreatedAt = review.CreatedAt
            };
        }

        private static (string DisplayName, string Initials) BuildAuthorIdentity(bool isAnonymous, Person? person)
        {
            if (isAnonymous || person == null)
            {
                return ("Paciente Verificado", "PV");
            }

            var firstInitial = ExtractInitial(person.FirstName);
            var lastInitial = ExtractInitial(person.LastName);

            if (!string.IsNullOrEmpty(firstInitial) && !string.IsNullOrEmpty(lastInitial))
            {
                return ($"{firstInitial}. {lastInitial}.", $"{firstInitial}{lastInitial}");
            }

            if (!string.IsNullOrEmpty(firstInitial))
            {
                return ($"{firstInitial}.", firstInitial);
            }

            return ("Paciente Verificado", "PV");
        }

        private static string ExtractInitial(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return string.Empty;
            var trimmed = value.Trim();
            return char.ToUpperInvariant(trimmed[0]).ToString();
        }
    }
}

