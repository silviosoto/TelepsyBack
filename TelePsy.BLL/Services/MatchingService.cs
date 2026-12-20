using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using TelePsy.BLL.Interfaces;
using TelePsy.DAL.Repositories;
using TelePsy.Domain.Common;
using TelePsy.Domain.DTOs;
using TelePsy.Domain.Entities;
using TelePsy.Domain.Enums;

namespace TelePsy.BLL.Services
{
    public class MatchingService : IMatchingService
    {
        private readonly IUnitOfWork _unitOfWork;
        private readonly IFileStorageService? _fileStorageService;

        private const int SlotDurationMinutes = 45;
        private const int MinAdvanceHours = 2;
        private const int MaxAdvanceDays = 30;
        private const int FallbackScoreThreshold = 50;
        private const double BayesianPriorWeight = 3.0;
        private const double BayesianPriorMean = 4.5;

        private static readonly Dictionary<TimeSlotBand, (TimeSpan Start, TimeSpan End, string Label, string RangeLabel)> TimeBandDefinitions = new()
        {
            [TimeSlotBand.Morning] = (new TimeSpan(6, 0, 0), new TimeSpan(12, 0, 0), "Mañana", "06:00 – 12:00"),
            [TimeSlotBand.Afternoon] = (new TimeSpan(12, 0, 0), new TimeSpan(18, 0, 0), "Tarde", "12:00 – 18:00"),
            [TimeSlotBand.Evening] = (new TimeSpan(18, 0, 0), new TimeSpan(22, 0, 0), "Noche", "18:00 – 22:00")
        };

        public MatchingService(IUnitOfWork unitOfWork, IFileStorageService? fileStorageService = null)
        {
            _unitOfWork = unitOfWork;
            _fileStorageService = fileStorageService;
        }

        public async Task<IEnumerable<Psychologist>> GetMatchesForPatientAsync(int patientId, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var patient = await _unitOfWork.Repository<Patient>()
                .GetFirstOrDefaultAsync(p => p.Id == patientId, includeProperties: "Person");
            if (patient == null) throw new Exception("Patient not found");

            var psychologists = await _unitOfWork.Repository<Psychologist>().GetAsync(
                p => p.IsVerified && p.IsActive,
                includeProperties: "Person"
            );

            var scoredMatches = psychologists.Select(p => new
                {
                    Psychologist = p,
                    Score = CalculateLegacyMatchScore(patient, p)
                })
                .OrderByDescending(x => x.Score)
                .Select(x => x.Psychologist);

            return scoredMatches;
        }

        public async Task<Result<MatchingOptionsDto>> GetMatchingOptionsAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var specialties = (await _unitOfWork.Repository<Specialty>().GetAsync(s => s.IsActive))
                .OrderBy(s => s.Name)
                .Select(s => new MatchingSpecialtyOptionDto
                {
                    Id = s.Id,
                    Name = s.Name,
                    Description = s.Description
                })
                .ToList();

            cancellationToken.ThrowIfCancellationRequested();

            var departments = (await _unitOfWork.Repository<Department>().GetAllAsync())
                .OrderBy(d => d.Name)
                .Select(d => new MatchingDepartmentOptionDto
                {
                    Id = d.Id,
                    Name = d.Name
                })
                .ToList();

            var timeBands = TimeBandDefinitions.Select(kvp => new MatchingTimeBandOptionDto
            {
                Band = kvp.Key,
                Label = kvp.Value.Label,
                RangeLabel = kvp.Value.RangeLabel
            }).ToList();

            return Result<MatchingOptionsDto>.Success(new MatchingOptionsDto
            {
                Specialties = specialties,
                Departments = departments,
                TimeBands = timeBands
            });
        }

        public async Task<Result<PagedResult<PsychologistMatchResultDto>>> MatchPsychologistsAsync(
            MatchPsychologistsRequestDto request,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var nowUtc = DateTime.UtcNow;
            var requestedSpecialtyIds = (request.SpecialtyIds ?? new List<int>()).Distinct().ToList();
            var requestedTimeBands = (request.PreferredTimeBands ?? new List<TimeSlotBand>()).Distinct().ToList();
            var dayPreference = NormalizeDayPreference(request.DayPreference);

            // Resolve requested specialty names for explainability & text fallback
            var requestedSpecialtyMap = new Dictionary<int, string>();
            if (requestedSpecialtyIds.Count > 0)
            {
                var specialties = await _unitOfWork.Repository<Specialty>()
                    .FindAsync(s => s.IsActive && requestedSpecialtyIds.Contains(s.Id));
                requestedSpecialtyMap = specialties.ToDictionary(s => s.Id, s => s.Name);
            }

            // Resolve target department / city names when location matters
            string? targetCityName = null;
            string? targetDepartmentName = null;

            if (!request.AnyLocation)
            {
                if (request.CityId.HasValue)
                {
                    var city = await _unitOfWork.Repository<City>()
                        .GetFirstOrDefaultAsync(c => c.Id == request.CityId.Value, includeProperties: "Department");
                    if (city != null)
                    {
                        targetCityName = city.Name;
                        targetDepartmentName = city.Department?.Name;
                    }
                }

                if (string.IsNullOrWhiteSpace(targetDepartmentName) && request.DepartmentId.HasValue)
                {
                    var department = await _unitOfWork.Repository<Department>()
                        .GetByIdAsync(request.DepartmentId.Value);
                    if (department != null)
                    {
                        targetDepartmentName = department.Name;
                    }
                }
            }

            bool useLocationWeight = !request.AnyLocation &&
                                     (!string.IsNullOrWhiteSpace(targetCityName) || !string.IsNullOrWhiteSpace(targetDepartmentName));

            cancellationToken.ThrowIfCancellationRequested();

            // Load verified and active psychologists with navigation properties
            var verifiedPsychologists = (await _unitOfWork.Repository<Psychologist>().GetAsync(
                p => p.IsVerified && p.IsActive,
                includeProperties: "Person,Specialties.Specialty,Therapies.Therapy,WorkSchedules"
            )).ToList();

            if (verifiedPsychologists.Count == 0)
            {
                return Result<PagedResult<PsychologistMatchResultDto>>.Success(new PagedResult<PsychologistMatchResultDto>
                {
                    Items = new List<PsychologistMatchResultDto>(),
                    PageNumber = request.PageNumber,
                    PageSize = request.PageSize,
                    TotalCount = 0,
                    IsFallbackMatch = false
                });
            }

            var psychologistIds = verifiedPsychologists.Select(p => p.Id).Distinct().ToList();

            // Batch-load Reviews, Appointments and BlockedSlots (eliminates N+1 queries)
            var reviews = (await _unitOfWork.Repository<Review>()
                .FindAsync(r => psychologistIds.Contains(r.PsychologistId)))
                .GroupBy(r => r.PsychologistId)
                .ToDictionary(
                    g => g.Key,
                    g => (Average: Math.Round(g.Average(r => r.Rating), 1), Count: g.Count())
                );

            cancellationToken.ThrowIfCancellationRequested();

            var windowStartUtc = nowUtc.AddHours(MinAdvanceHours);
            var windowEndUtc = nowUtc.AddDays(MaxAdvanceDays);
            var pendingExpirationUtc = nowUtc.AddMinutes(-15);

            var activeAppointments = (await _unitOfWork.Repository<Appointment>()
                .FindAsync(a =>
                    psychologistIds.Contains(a.PsychologistId) &&
                    a.ScheduledTime >= nowUtc.AddHours(-2) &&
                    a.ScheduledTime <= windowEndUtc.AddDays(1) &&
                    a.Status != AppointmentStatus.Cancelled &&
                    !(a.Status == AppointmentStatus.Pending && a.CreatedAt < pendingExpirationUtc)))
                .GroupBy(a => a.PsychologistId)
                .ToDictionary(g => g.Key, g => g.ToList());

            var blockedSlots = (await _unitOfWork.Repository<BlockedSlot>()
                .FindAsync(b =>
                    psychologistIds.Contains(b.PsychologistId) &&
                    b.EndDateTime >= windowStartUtc &&
                    b.StartDateTime <= windowEndUtc))
                .GroupBy(b => b.PsychologistId)
                .ToDictionary(g => g.Key, g => g.ToList());

            // Evaluate every candidate
            var evaluated = new List<(Psychologist Psychologist, PsychologistMatchResultDto Dto, bool HasActiveSchedule, double BayesianRating)>();

            foreach (var psy in verifiedPsychologists)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var activeSchedules = (psy.WorkSchedules ?? Enumerable.Empty<WorkSchedule>())
                    .Where(w => w.IsActive && w.EndTime > w.StartTime)
                    .ToList();

                var psyAppointments = activeAppointments.TryGetValue(psy.Id, out var appts) ? appts : new List<Appointment>();
                var psyBlocked = blockedSlots.TryGetValue(psy.Id, out var blocked) ? blocked : new List<BlockedSlot>();
                var reviewStats = reviews.TryGetValue(psy.Id, out var stats) ? stats : (Average: 0.0, Count: 0);

                var dto = EvaluatePsychologist(
                    psy,
                    activeSchedules,
                    psyAppointments,
                    psyBlocked,
                    reviewStats.Average,
                    reviewStats.Count,
                    requestedSpecialtyIds,
                    requestedSpecialtyMap,
                    requestedTimeBands,
                    dayPreference,
                    useLocationWeight,
                    targetCityName,
                    targetDepartmentName,
                    windowStartUtc,
                    windowEndUtc);

                double bayesianRating = CalculateBayesianRating(reviewStats.Average, reviewStats.Count);
                evaluated.Add((psy, dto, activeSchedules.Count > 0, bayesianRating));
            }

            // Hard filter: active schedules + score >= threshold
            var primaryCandidates = evaluated
                .Where(e => e.HasActiveSchedule && e.Dto.MatchScore >= FallbackScoreThreshold)
                .ToList();

            bool isFallback = false;
            string? fallbackMessage = null;
            List<(Psychologist Psychologist, PsychologistMatchResultDto Dto, bool HasActiveSchedule, double BayesianRating)> rankedSource;

            if (primaryCandidates.Count > 0)
            {
                rankedSource = primaryCandidates;
            }
            else
            {
                isFallback = true;
                fallbackMessage = "No encontramos coincidencia exacta con todos tus criterios, pero estos especialistas verificados son las opciones más cercanas.";
                rankedSource = evaluated;
                foreach (var item in rankedSource)
                {
                    item.Dto.IsFallbackMatch = true;
                }
            }

            var ordered = rankedSource
                .OrderByDescending(x => x.Dto.MatchScore)
                .ThenByDescending(x => x.Dto.NextAvailableSlot.HasValue)
                .ThenBy(x => x.Dto.NextAvailableSlot ?? DateTime.MaxValue)
                .ThenByDescending(x => x.BayesianRating)
                .ThenByDescending(x => x.Dto.ExperienceYears)
                .ToList();

            var totalCount = ordered.Count;
            var pageItems = ordered
                .Skip((request.PageNumber - 1) * request.PageSize)
                .Take(request.PageSize)
                .Select(x => x.Dto)
                .ToList();

            // Resolve profile picture URLs only for the current page
            if (_fileStorageService != null)
            {
                foreach (var item in pageItems)
                {
                    if (!string.IsNullOrEmpty(item.ProfilePicturePath) && !item.ProfilePicturePath.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                    {
                        item.ProfilePicturePath = await _fileStorageService.GetFileUrlAsync(item.ProfilePicturePath, "profile-pictures");
                    }
                }
            }

            return Result<PagedResult<PsychologistMatchResultDto>>.Success(new PagedResult<PsychologistMatchResultDto>
            {
                Items = pageItems,
                PageNumber = request.PageNumber,
                PageSize = request.PageSize,
                TotalCount = totalCount,
                IsFallbackMatch = isFallback,
                FallbackMessage = fallbackMessage
            });
        }

        private PsychologistMatchResultDto EvaluatePsychologist(
            Psychologist psy,
            List<WorkSchedule> activeSchedules,
            List<Appointment> psyAppointments,
            List<BlockedSlot> psyBlocked,
            double averageRating,
            int reviewsCount,
            List<int> requestedSpecialtyIds,
            Dictionary<int, string> requestedSpecialtyMap,
            List<TimeSlotBand> requestedTimeBands,
            string dayPreference,
            bool useLocationWeight,
            string? targetCityName,
            string? targetDepartmentName,
            DateTime windowStartUtc,
            DateTime windowEndUtc)
        {
            double specialtyWeight = useLocationWeight ? 45.0 : 55.0;
            double availabilityScheduleWeight = useLocationWeight ? 25.0 : 32.0;
            double availabilityRealSlotWeight = useLocationWeight ? 10.0 : 13.0;
            double locationWeight = useLocationWeight ? 20.0 : 0.0;

            var matchedCriteria = new List<string>();
            var unmatchedCriteria = new List<string>();

            var activeSpecialtyEntries = (psy.Specialties ?? Enumerable.Empty<PsychologistSpecialty>())
                .Where(ps => ps.IsActive && ps.Specialty != null)
                .ToList();

            var specialtyNames = activeSpecialtyEntries
                .Select(ps => ps.Specialty!.Name)
                .Distinct()
                .ToList();

            var serviceNames = (psy.Therapies ?? Enumerable.Empty<PsychologistTherapy>())
                .Where(pt => pt.IsActive && pt.Therapy != null)
                .Select(pt => pt.Therapy.Name)
                .Distinct()
                .ToList();

            // 1. Specialty Scoring
            double specialtyScore;
            if (requestedSpecialtyIds.Count == 0)
            {
                bool isGeneralClinical = !string.IsNullOrWhiteSpace(psy.Specialization) &&
                                         NormalizeText(psy.Specialization).Contains("clinica");
                specialtyScore = isGeneralClinical ? specialtyWeight : specialtyWeight * 0.85;
                matchedCriteria.Add("Orientación psicológica general");
            }
            else
            {
                var matchedNames = new List<string>();
                double partialTextMatches = 0;
                var normalizedSpecialization = NormalizeText(psy.Specialization);

                foreach (var reqId in requestedSpecialtyIds)
                {
                    var exact = activeSpecialtyEntries.FirstOrDefault(ps => ps.SpecialtyId == reqId);
                    if (exact?.Specialty != null)
                    {
                        matchedNames.Add(exact.Specialty.Name);
                    }
                    else if (requestedSpecialtyMap.TryGetValue(reqId, out var reqName) &&
                             !string.IsNullOrWhiteSpace(normalizedSpecialization) &&
                             normalizedSpecialization.Contains(NormalizeText(reqName)))
                    {
                        partialTextMatches += 0.6;
                        matchedNames.Add(reqName);
                    }
                }

                int exactCount = matchedNames.Count - (int)Math.Ceiling(partialTextMatches);
                double effectiveMatches = Math.Min(requestedSpecialtyIds.Count, Math.Max(0, exactCount) + partialTextMatches);
                specialtyScore = (effectiveMatches / requestedSpecialtyIds.Count) * specialtyWeight;

                if (matchedNames.Count > 0)
                {
                    matchedCriteria.Add($"Especialista en {string.Join(", ", matchedNames.Take(2))}");
                }
                else
                {
                    unmatchedCriteria.Add("Especialidad diferente a la seleccionada");
                }
            }

            // 2. Availability Scoring
            var availableBands = GetAvailableBandsFromSchedules(activeSchedules);
            double availabilityScore = 0;
            DateTime? nextPreferredSlot = null;
            DateTime? nextAnySlot = null;

            if (activeSchedules.Count == 0)
            {
                unmatchedCriteria.Add("Sin horarios configurados aún");
            }
            else
            {
                var matchingDaySchedules = activeSchedules
                    .Where(w => MatchesDayPreference(w.DayOfWeek, dayPreference))
                    .ToList();

                if (requestedTimeBands.Count == 0)
                {
                    bool hasDayMatch = matchingDaySchedules.Count > 0;
                    availabilityScore += hasDayMatch ? availabilityScheduleWeight : availabilityScheduleWeight * 0.4;
                    nextPreferredSlot = FindNextAvailableSlot(
                        hasDayMatch ? matchingDaySchedules : activeSchedules,
                        psyAppointments,
                        psyBlocked,
                        null,
                        windowStartUtc,
                        windowEndUtc);
                    nextAnySlot = nextPreferredSlot;

                    if (nextPreferredSlot.HasValue)
                    {
                        availabilityScore += availabilityRealSlotWeight;
                        matchedCriteria.Add("Con disponibilidad próxima");
                    }
                }
                else
                {
                    var matchedBandNamesInDay = requestedTimeBands
                        .Where(b => matchingDaySchedules.Any(w => ScheduleOverlapsBand(w, b)))
                        .Select(b => TimeBandDefinitions[b].Label)
                        .ToList();

                    var matchedBandNamesAnyDay = requestedTimeBands
                        .Where(b => activeSchedules.Any(w => ScheduleOverlapsBand(w, b)))
                        .Select(b => TimeBandDefinitions[b].Label)
                        .ToList();

                    if (matchedBandNamesInDay.Count > 0)
                    {
                        availabilityScore += availabilityScheduleWeight;
                        matchedCriteria.Add($"Disponible en {string.Join(" y ", matchedBandNamesInDay)}");

                        nextPreferredSlot = FindNextAvailableSlot(
                            matchingDaySchedules,
                            psyAppointments,
                            psyBlocked,
                            requestedTimeBands,
                            windowStartUtc,
                            windowEndUtc);

                        if (nextPreferredSlot.HasValue)
                        {
                            availabilityScore += availabilityRealSlotWeight;
                        }
                        else
                        {
                            unmatchedCriteria.Add("Agenda llena en tu franja durante los próximos 30 días");
                        }
                    }
                    else if (matchedBandNamesAnyDay.Count > 0)
                    {
                        availabilityScore += availabilityScheduleWeight * 0.45;
                        matchedCriteria.Add($"Disponible en {string.Join(" y ", matchedBandNamesAnyDay)} (otros días)");
                        unmatchedCriteria.Add(dayPreference == "Weekends"
                            ? "Solo atiende entre semana"
                            : "Solo atiende fines de semana");

                        nextPreferredSlot = FindNextAvailableSlot(
                            activeSchedules,
                            psyAppointments,
                            psyBlocked,
                            requestedTimeBands,
                            windowStartUtc,
                            windowEndUtc);

                        if (nextPreferredSlot.HasValue)
                        {
                            availabilityScore += availabilityRealSlotWeight * 0.5;
                        }
                    }
                    else
                    {
                        unmatchedCriteria.Add("Horario fuera de tu franja preferida");
                    }

                    nextAnySlot = nextPreferredSlot ?? FindNextAvailableSlot(
                        activeSchedules,
                        psyAppointments,
                        psyBlocked,
                        null,
                        windowStartUtc,
                        windowEndUtc);
                }
            }

            // 3. Location Scoring
            double locationScore = 0;
            var psyCity = psy.Person?.City ?? string.Empty;
            var psyState = psy.Person?.State ?? string.Empty;
            var psyCountry = psy.Person?.Country ?? string.Empty;

            if (!useLocationWeight)
            {
                matchedCriteria.Add("Atención 100% online");
            }
            else
            {
                var normPsyCity = NormalizeText(psyCity);
                var normPsyState = NormalizeText(psyState);
                var normTargetCity = NormalizeText(targetCityName);
                var normTargetDept = NormalizeText(targetDepartmentName);

                if (!string.IsNullOrEmpty(normTargetCity) &&
                    !string.IsNullOrEmpty(normPsyCity) &&
                    (normPsyCity == normTargetCity || normPsyCity.Contains(normTargetCity) || normTargetCity.Contains(normPsyCity)))
                {
                    locationScore = locationWeight; // 20 pts
                    matchedCriteria.Add($"Ubicado en {psyCity}");
                }
                else if (!string.IsNullOrEmpty(normTargetDept) &&
                         !string.IsNullOrEmpty(normPsyState) &&
                         (normPsyState == normTargetDept || normPsyState.Contains(normTargetDept) || normTargetDept.Contains(normPsyState)))
                {
                    locationScore = locationWeight * 0.6; // 12 pts
                    matchedCriteria.Add($"En tu departamento ({psyCity})");
                }
                else if (NormalizeText(psyCountry) == "colombia")
                {
                    locationScore = locationWeight * 0.3; // 6 pts
                    if (!string.IsNullOrWhiteSpace(psyCity))
                    {
                        unmatchedCriteria.Add($"Ubicado en {psyCity} (atención online disponible)");
                    }
                }
                else
                {
                    unmatchedCriteria.Add("Ubicación diferente a la seleccionada");
                }
            }

            int totalScore = (int)Math.Clamp(Math.Round(specialtyScore + availabilityScore + locationScore), 0, 100);
            string matchTier = totalScore >= 85 ? "Excellent" : totalScore >= 65 ? "Great" : "Good";

            return new PsychologistMatchResultDto
            {
                Id = psy.Id,
                FirstName = psy.Person?.FirstName ?? string.Empty,
                LastName = psy.Person?.LastName ?? string.Empty,
                Specialization = psy.Specialization ?? string.Empty,
                Bio = psy.Bio ?? string.Empty,
                City = string.IsNullOrWhiteSpace(psyCity) ? "Online" : psyCity,
                State = psyState,
                ExperienceYears = psy.ExperienceYears,
                SessionRate = psy.SessionRate,
                AverageRating = averageRating,
                ReviewsCount = reviewsCount,
                ProfilePicturePath = psy.ProfilePicturePath,
                IsVerified = psy.IsVerified,
                Specialties = specialtyNames,
                Services = serviceNames,
                AvailableTimeBands = availableBands,
                MatchScore = totalScore,
                MatchTier = matchTier,
                IsFallbackMatch = false,
                MatchedCriteria = matchedCriteria,
                UnmatchedCriteria = unmatchedCriteria,
                NextAvailableSlot = nextPreferredSlot ?? nextAnySlot
            };
        }

        private static List<TimeSlotBand> GetAvailableBandsFromSchedules(List<WorkSchedule> schedules)
        {
            var bands = new List<TimeSlotBand>();
            foreach (var band in TimeBandDefinitions.Keys)
            {
                if (schedules.Any(w => ScheduleOverlapsBand(w, band)))
                {
                    bands.Add(band);
                }
            }
            return bands;
        }

        private static bool ScheduleOverlapsBand(WorkSchedule schedule, TimeSlotBand band)
        {
            var (bandStart, bandEnd, _, _) = TimeBandDefinitions[band];
            return schedule.StartTime < bandEnd && schedule.EndTime > bandStart;
        }

        private static DateTime? FindNextAvailableSlot(
            List<WorkSchedule> schedules,
            List<Appointment> appointments,
            List<BlockedSlot> blockedSlots,
            List<TimeSlotBand>? allowedBands,
            DateTime windowStartUtc,
            DateTime windowEndUtc)
        {
            if (schedules.Count == 0) return null;

            // Colombia Standard Time is UTC-5 year-round (no DST)
            var colombiaOffset = TimeSpan.FromHours(-5);
            var startLocal = windowStartUtc.Add(colombiaOffset);
            var endLocal = windowEndUtc.Add(colombiaOffset);

            var currentDate = startLocal.Date;
            var lastDate = endLocal.Date;

            while (currentDate <= lastDate)
            {
                var daySchedules = schedules
                    .Where(s => s.DayOfWeek == currentDate.DayOfWeek)
                    .OrderBy(s => s.StartTime)
                    .ToList();

                foreach (var schedule in daySchedules)
                {
                    var slotTime = schedule.StartTime;
                    while (slotTime.Add(TimeSpan.FromMinutes(SlotDurationMinutes)) <= schedule.EndTime)
                    {
                        var slotEndLocalTime = slotTime.Add(TimeSpan.FromMinutes(SlotDurationMinutes));

                        if (allowedBands != null && allowedBands.Count > 0)
                        {
                            bool fitsBand = allowedBands.Any(band =>
                            {
                                var (bStart, bEnd, _, _) = TimeBandDefinitions[band];
                                return slotTime < bEnd && slotEndLocalTime > bStart;
                            });

                            if (!fitsBand)
                            {
                                slotTime = slotEndLocalTime;
                                continue;
                            }
                        }

                        var slotStartLocal = currentDate.Add(slotTime);
                        var slotStartUtc = DateTime.SpecifyKind(slotStartLocal.Subtract(colombiaOffset), DateTimeKind.Utc);
                        var slotEndUtc = slotStartUtc.AddMinutes(SlotDurationMinutes);

                        if (slotStartUtc < windowStartUtc)
                        {
                            slotTime = slotEndLocalTime;
                            continue;
                        }

                        if (slotStartUtc > windowEndUtc)
                        {
                            return null;
                        }

                        bool isBlocked = blockedSlots.Any(b => b.StartDateTime < slotEndUtc && b.EndDateTime > slotStartUtc);
                        if (!isBlocked)
                        {
                            bool hasAppointment = appointments.Any(a =>
                            {
                                var duration = a.DurationMinutes > 0 ? a.DurationMinutes : SlotDurationMinutes;
                                return a.ScheduledTime < slotEndUtc && a.ScheduledTime.AddMinutes(duration) > slotStartUtc;
                            });

                            if (!hasAppointment)
                            {
                                return slotStartUtc;
                            }
                        }

                        slotTime = slotEndLocalTime;
                    }
                }

                currentDate = currentDate.AddDays(1);
            }

            return null;
        }

        private static bool MatchesDayPreference(DayOfWeek day, string dayPreference)
        {
            return dayPreference switch
            {
                "Weekdays" => day >= DayOfWeek.Monday && day <= DayOfWeek.Friday,
                "Weekends" => day == DayOfWeek.Saturday || day == DayOfWeek.Sunday,
                _ => true
            };
        }

        private static string NormalizeDayPreference(string? preference)
        {
            if (string.IsNullOrWhiteSpace(preference)) return "Any";
            if (preference.Equals("Weekdays", StringComparison.OrdinalIgnoreCase)) return "Weekdays";
            if (preference.Equals("Weekends", StringComparison.OrdinalIgnoreCase)) return "Weekends";
            return "Any";
        }

        private static double CalculateBayesianRating(double averageRating, int reviewsCount)
        {
            return ((reviewsCount / (reviewsCount + BayesianPriorWeight)) * averageRating) +
                   ((BayesianPriorWeight / (reviewsCount + BayesianPriorWeight)) * BayesianPriorMean);
        }

        private static string NormalizeText(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return string.Empty;

            var normalized = value.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(normalized.Length);
            foreach (var ch in normalized)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                {
                    sb.Append(ch);
                }
            }
            return sb.ToString().Normalize(NormalizationForm.FormC);
        }

        private static int CalculateLegacyMatchScore(Patient patient, Psychologist psychologist)
        {
            int score = 0;

            if (!string.IsNullOrEmpty(patient.Interests) && !string.IsNullOrEmpty(psychologist.Hobbies))
            {
                var patientInterests = patient.Interests.Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Select(i => i.Trim().ToLowerInvariant());
                var psychHobbies = psychologist.Hobbies.Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Select(h => h.Trim().ToLowerInvariant());

                var common = patientInterests.Intersect(psychHobbies).Count();
                score += common * 10;
            }

            return score;
        }
    }
}
