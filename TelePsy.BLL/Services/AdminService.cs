using Microsoft.Extensions.Configuration;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TelePsy.BLL.Interfaces;
using TelePsy.DAL.Repositories;
using TelePsy.Domain.Constants;
using TelePsy.Domain.Entities;
using TelePsy.Domain.Enums;
using TelePsy.Domain.DTOs;

namespace TelePsy.BLL.Services
{
    public class AdminService : IAdminService
    {
        private readonly IUnitOfWork _unitOfWork;
        private readonly IAuditService _auditService;
        private readonly IInvoiceService _invoiceService;
        private readonly IEmailService _emailService;
        private readonly IVideoService _videoService;
        private readonly IConfiguration? _configuration;

        public AdminService(
            IUnitOfWork unitOfWork,
            IAuditService auditService,
            IInvoiceService invoiceService,
            IEmailService emailService,
            IVideoService videoService,
            IConfiguration? configuration = null)
        {
            _unitOfWork = unitOfWork;
            _auditService = auditService;
            _invoiceService = invoiceService;
            _emailService = emailService;
            _videoService = videoService;
            _configuration = configuration;
        }

        public async Task<IEnumerable<Psychologist>> GetPendingPsychologistsAsync()
        {
            return await _unitOfWork.Repository<Psychologist>().GetAsync(
                p => !p.IsVerified && p.IsActive,
                includeProperties: "Person"
            );
        }

        public async Task ApprovePsychologistAsync(int psychologistId)
        {
            var psychologist = await _unitOfWork.Repository<Psychologist>().GetByIdAsync(psychologistId);
            if (psychologist == null) throw new Exception("Psychologist not found");

            psychologist.IsVerified = true;
            _unitOfWork.Repository<Psychologist>().Update(psychologist);
            await _unitOfWork.CompleteAsync();

            await _auditService.LogAsync("Admin", "Approve", "Psychologist", 
                psychologistId.ToString(), "Psychologist approved");
        }

        public async Task RejectPsychologistAsync(int psychologistId, string reason)
        {
            var psychologist = await _unitOfWork.Repository<Psychologist>().GetByIdAsync(psychologistId);
            if (psychologist == null) throw new Exception("Psychologist not found");

            psychologist.IsActive = false;
            _unitOfWork.Repository<Psychologist>().Update(psychologist);
            await _unitOfWork.CompleteAsync();

            await _auditService.LogAsync("Admin", "Reject", "Psychologist", 
                psychologistId.ToString(), $"Psychologist rejected: {reason}");
        }

        public async Task<decimal> GetCommissionRateAsync()
        {
            var config = (await _unitOfWork.Repository<GlobalConfiguration>().GetAsync(
                c => c.Key == "CommissionRate"
            )).FirstOrDefault();

            if (config != null && decimal.TryParse(config.Value, out var rate))
            {
                return rate;
            }

            return 0.30m; // Default
        }

        public async Task UpdateCommissionRateAsync(decimal rate)
        {
            var config = (await _unitOfWork.Repository<GlobalConfiguration>().GetAsync(
                c => c.Key == "CommissionRate"
            )).FirstOrDefault();

            if (config == null)
            {
                config = new GlobalConfiguration
                {
                    Key = "CommissionRate",
                    Value = rate.ToString()
                };
                await _unitOfWork.Repository<GlobalConfiguration>().AddAsync(config);
            }
            else
            {
                config.Value = rate.ToString();
                config.LastUpdated = DateTime.UtcNow;
                _unitOfWork.Repository<GlobalConfiguration>().Update(config);
            }

            await _unitOfWork.CompleteAsync();

            await _auditService.LogAsync("Admin", "Update", "GlobalConfiguration", 
                "CommissionRate", $"Commission rate updated to {rate}");
        }

        public async Task<Dictionary<int, decimal>> GetPackageDiscountsAsync()
        {
            var keys = new[] { "PackageDiscount4Sessions", "PackageDiscount8Sessions", "PackageDiscount12Sessions" };
            var configs = await _unitOfWork.Repository<GlobalConfiguration>().GetAsync(c => keys.Contains(c.Key));
            
            var result = new Dictionary<int, decimal>
            {
                { 4, 0.05m },
                { 8, 0.08m },
                { 12, 0.12m }
            };

            foreach (var config in configs)
            {
                if (config.Key == "PackageDiscount4Sessions" && decimal.TryParse(config.Value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var val4)) result[4] = val4;
                if (config.Key == "PackageDiscount8Sessions" && decimal.TryParse(config.Value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var val8)) result[8] = val8;
                if (config.Key == "PackageDiscount12Sessions" && decimal.TryParse(config.Value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var val12)) result[12] = val12;
            }

            return result;
        }

        public async Task UpdatePackageDiscountsAsync(Dictionary<int, decimal> discounts)
        {
            var keysMap = new Dictionary<int, string>
            {
                { 4, "PackageDiscount4Sessions" },
                { 8, "PackageDiscount8Sessions" },
                { 12, "PackageDiscount12Sessions" }
            };

            foreach (var kvp in discounts)
            {
                if (!keysMap.ContainsKey(kvp.Key)) continue;

                var key = keysMap[kvp.Key];
                var config = (await _unitOfWork.Repository<GlobalConfiguration>().GetAsync(c => c.Key == key)).FirstOrDefault();

                if (config == null)
                {
                    config = new GlobalConfiguration
                    {
                        Key = key,
                        Value = kvp.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    };
                    await _unitOfWork.Repository<GlobalConfiguration>().AddAsync(config);
                }
                else
                {
                    config.Value = kvp.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    config.LastUpdated = DateTime.UtcNow;
                    _unitOfWork.Repository<GlobalConfiguration>().Update(config);
                }
            }

            await _unitOfWork.CompleteAsync();
            await _auditService.LogAsync("Admin", "Update", "GlobalConfiguration", "PackageDiscounts", "Package discounts updated");
        }

        private const string WhatsAppUrlKey = "Social_WhatsAppUrl";
        private const string InstagramUrlKey = "Social_InstagramUrl";
        private const string FacebookUrlKey = "Social_FacebookUrl";
        private const string TwitterUrlKey = "Social_TwitterUrl";
        private const string LinkedInUrlKey = "Social_LinkedInUrl";
        private const string TikTokUrlKey = "Social_TikTokUrl";
        private const string YouTubeUrlKey = "Social_YouTubeUrl";

        private static readonly string[] SocialLinkKeys =
        {
            WhatsAppUrlKey,
            InstagramUrlKey,
            FacebookUrlKey,
            TwitterUrlKey,
            LinkedInUrlKey,
            TikTokUrlKey,
            YouTubeUrlKey
        };

        public async Task<SocialLinksDto> GetSocialLinksAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var configs = await _unitOfWork.Repository<GlobalConfiguration>()
                .GetAsync(c => SocialLinkKeys.Contains(c.Key));

            var map = configs
                .GroupBy(c => c.Key)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.LastUpdated).First().Value ?? string.Empty);

            return new SocialLinksDto
            {
                WhatsAppUrl = map.GetValueOrDefault(WhatsAppUrlKey, string.Empty),
                InstagramUrl = map.GetValueOrDefault(InstagramUrlKey, string.Empty),
                FacebookUrl = map.GetValueOrDefault(FacebookUrlKey, string.Empty),
                TwitterUrl = map.GetValueOrDefault(TwitterUrlKey, string.Empty),
                LinkedInUrl = map.GetValueOrDefault(LinkedInUrlKey, string.Empty),
                TikTokUrl = map.GetValueOrDefault(TikTokUrlKey, string.Empty),
                YouTubeUrl = map.GetValueOrDefault(YouTubeUrlKey, string.Empty)
            };
        }

        public async Task<SocialLinksDto> UpdateSocialLinksAsync(SocialLinksDto dto, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (dto == null)
            {
                throw new ArgumentNullException(nameof(dto));
            }

            var normalized = new SocialLinksDto
            {
                WhatsAppUrl = dto.WhatsAppUrl?.Trim() ?? string.Empty,
                InstagramUrl = dto.InstagramUrl?.Trim() ?? string.Empty,
                FacebookUrl = dto.FacebookUrl?.Trim() ?? string.Empty,
                TwitterUrl = dto.TwitterUrl?.Trim() ?? string.Empty,
                LinkedInUrl = dto.LinkedInUrl?.Trim() ?? string.Empty,
                TikTokUrl = dto.TikTokUrl?.Trim() ?? string.Empty,
                YouTubeUrl = dto.YouTubeUrl?.Trim() ?? string.Empty
            };

            var updates = new Dictionary<string, string>
            {
                { WhatsAppUrlKey, normalized.WhatsAppUrl },
                { InstagramUrlKey, normalized.InstagramUrl },
                { FacebookUrlKey, normalized.FacebookUrl },
                { TwitterUrlKey, normalized.TwitterUrl },
                { LinkedInUrlKey, normalized.LinkedInUrl },
                { TikTokUrlKey, normalized.TikTokUrl },
                { YouTubeUrlKey, normalized.YouTubeUrl }
            };

            var existingConfigs = (await _unitOfWork.Repository<GlobalConfiguration>()
                .GetAsync(c => SocialLinkKeys.Contains(c.Key)))
                .GroupBy(c => c.Key)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.LastUpdated).First());

            foreach (var kvp in updates)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (!existingConfigs.TryGetValue(kvp.Key, out var config))
                {
                    config = new GlobalConfiguration
                    {
                        Key = kvp.Key,
                        Value = kvp.Value,
                        LastUpdated = DateTime.UtcNow
                    };
                    await _unitOfWork.Repository<GlobalConfiguration>().AddAsync(config);
                }
                else
                {
                    config.Value = kvp.Value;
                    config.LastUpdated = DateTime.UtcNow;
                    _unitOfWork.Repository<GlobalConfiguration>().Update(config);
                }
            }

            await _unitOfWork.CompleteAsync();
            await _auditService.LogAsync("Admin", "Update", "GlobalConfiguration", "SocialLinks", "Social media and WhatsApp support links updated");

            return normalized;
        }

        public async Task<EmailSettingsDto> GetEmailSettingsAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var configs = await _unitOfWork.Repository<GlobalConfiguration>()
                .GetAsync(c => EmailConfigurationKeys.All.Contains(c.Key));

            var map = configs
                .GroupBy(c => c.Key)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.LastUpdated).First().Value ?? string.Empty);

            var defaultFromEmail = _configuration?["Resend:FromEmail"] ?? "onboarding@resend.dev";
            var configuredFromName = map.GetValueOrDefault(EmailConfigurationKeys.FromName, string.Empty).Trim();
            var configuredFromEmail = map.GetValueOrDefault(EmailConfigurationKeys.FromEmail, string.Empty).Trim();

            return new EmailSettingsDto
            {
                FromName = string.IsNullOrWhiteSpace(configuredFromName) ? "Salumia" : configuredFromName,
                FromEmail = string.IsNullOrWhiteSpace(configuredFromEmail) ? defaultFromEmail : configuredFromEmail,
                ReplyToEmail = map.GetValueOrDefault(EmailConfigurationKeys.ReplyToEmail, string.Empty).Trim(),
                SupportEmail = map.GetValueOrDefault(EmailConfigurationKeys.SupportEmail, string.Empty).Trim()
            };
        }

        public async Task<EmailSettingsDto> UpdateEmailSettingsAsync(EmailSettingsDto dto, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (dto == null)
            {
                throw new ArgumentNullException(nameof(dto));
            }

            var normalized = new EmailSettingsDto
            {
                FromName = string.IsNullOrWhiteSpace(dto.FromName) ? "Salumia" : dto.FromName.Trim(),
                FromEmail = dto.FromEmail?.Trim() ?? string.Empty,
                ReplyToEmail = dto.ReplyToEmail?.Trim() ?? string.Empty,
                SupportEmail = dto.SupportEmail?.Trim() ?? string.Empty
            };

            var updates = new Dictionary<string, string>
            {
                { EmailConfigurationKeys.FromName, normalized.FromName },
                { EmailConfigurationKeys.FromEmail, normalized.FromEmail },
                { EmailConfigurationKeys.ReplyToEmail, normalized.ReplyToEmail },
                { EmailConfigurationKeys.SupportEmail, normalized.SupportEmail }
            };

            var existingConfigs = (await _unitOfWork.Repository<GlobalConfiguration>()
                .GetAsync(c => EmailConfigurationKeys.All.Contains(c.Key)))
                .GroupBy(c => c.Key)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.LastUpdated).First());

            foreach (var kvp in updates)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (!existingConfigs.TryGetValue(kvp.Key, out var config))
                {
                    config = new GlobalConfiguration
                    {
                        Key = kvp.Key,
                        Value = kvp.Value,
                        LastUpdated = DateTime.UtcNow
                    };
                    await _unitOfWork.Repository<GlobalConfiguration>().AddAsync(config);
                }
                else
                {
                    config.Value = kvp.Value;
                    config.LastUpdated = DateTime.UtcNow;
                    _unitOfWork.Repository<GlobalConfiguration>().Update(config);
                }
            }

            await _unitOfWork.CompleteAsync();
            await _auditService.LogAsync("Admin", "Update", "GlobalConfiguration", "EmailSettings",
                $"Email settings updated (FromName={normalized.FromName}, FromEmail={normalized.FromEmail})");

            return normalized;
        }

        public async Task SendTestEmailAsync(string recipientEmail, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (string.IsNullOrWhiteSpace(recipientEmail))
            {
                throw new ArgumentException("El correo destinatario de prueba es obligatorio.", nameof(recipientEmail));
            }

            await _emailService.SendTestEmailAsync(recipientEmail.Trim(), cancellationToken);
        }

        public async Task<(IEnumerable<Patient> Patients, int TotalCount)> GetPatientsAsync(int page, int pageSize, string? searchTerm, DateTime? creationDate)
        {
            var query = await _unitOfWork.Repository<Patient>().GetAsync(includeProperties: "Person,Person.User");

            if (!string.IsNullOrEmpty(searchTerm))
            {
                var lowerSearch = searchTerm.ToLower();
                query = query.Where(p => 
                    p.Person.FirstName.ToLower().Contains(lowerSearch) ||
                    p.Person.LastName.ToLower().Contains(lowerSearch) ||
                    (p.Person.User != null && p.Person.User.Email != null && p.Person.User.Email.ToLower().Contains(lowerSearch))
                );
            }

            // Filtering by a specific date
            if (creationDate.HasValue)
            {
                query = query.Where(p => p.Person.User != null && p.Person.User.CreatedAt.Date == creationDate.Value.Date);
            }

            int totalCount = query.Count();

            // Pagination
            var pagedData = query
                .OrderByDescending(p => p.Person.User != null ? p.Person.User.CreatedAt : DateTime.MinValue)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToList();

            return (pagedData, totalCount);
        }

        public async Task<(IEnumerable<Psychologist> Psychologists, int TotalCount)> GetPsychologistsAsync(int page, int pageSize, string? searchTerm, bool? isVerified, DateTime? creationDate)
        {
            var query = await _unitOfWork.Repository<Psychologist>().GetAsync(includeProperties: "Person,Person.User");

            if (!string.IsNullOrEmpty(searchTerm))
            {
                var lowerSearch = searchTerm.ToLower();
                query = query.Where(p => 
                    p.Person.FirstName.ToLower().Contains(lowerSearch) ||
                    p.Person.LastName.ToLower().Contains(lowerSearch) ||
                    (p.Person.User != null && p.Person.User.Email != null && p.Person.User.Email.ToLower().Contains(lowerSearch))
                );
            }

            if (isVerified.HasValue)
            {
                query = query.Where(p => p.IsVerified == isVerified.Value);
            }

            // Filtering by a specific date
            if (creationDate.HasValue)
            {
                query = query.Where(p => p.Person.User != null && p.Person.User.CreatedAt.Date == creationDate.Value.Date);
            }

            int totalCount = query.Count();

            var pagedData = query
                .OrderByDescending(p => p.Person.User != null ? p.Person.User.CreatedAt : DateTime.MinValue)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToList();

            return (pagedData, totalCount);
        }

        public async Task<Psychologist?> GetPsychologistDetailsAsync(int id)
        {
            var psychologist = (await _unitOfWork.Repository<Psychologist>().GetAsync(
                p => p.Id == id,
                includeProperties: "Person,Person.User,Specialties,Specialties.Specialty,Therapies,Therapies.Therapy"
            )).FirstOrDefault();

            return psychologist;
        }

        public async Task<(IEnumerable<Appointment> Appointments, int TotalCount)> GetPsychologistAppointmentsAsync(int psychologistId, int page, int pageSize, string? searchTerm, DateTime? startDate, DateTime? endDate)
        {
            var query = await _unitOfWork.Repository<Appointment>().GetAsync(
                a => a.PsychologistId == psychologistId,
                includeProperties: "Patient,Patient.Person,Therapy"
            );

            if (!string.IsNullOrEmpty(searchTerm))
            {
                var lowerSearch = searchTerm.ToLower();
                query = query.Where(a => 
                    (a.Patient?.Person?.FirstName?.ToLower() ?? "").Contains(lowerSearch) ||
                    (a.Patient?.Person?.LastName?.ToLower() ?? "").Contains(lowerSearch)
                );
            }

            if (startDate.HasValue)
            {
                query = query.Where(a => a.ScheduledTime.Date >= startDate.Value.Date);
            }

            if (endDate.HasValue)
            {
                query = query.Where(a => a.ScheduledTime.Date <= endDate.Value.Date);
            }

            int totalCount = query.Count();

            var pagedData = query
                .OrderByDescending(a => a.ScheduledTime)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToList();

            return (pagedData, totalCount);
        }

        public async Task<(IEnumerable<Payment> Payments, int TotalCount)> GetPsychologistPaymentsAsync(int psychologistId, int page = 1, int pageSize = 10, string? searchTerm = null, string? status = null, DateTime? startDate = null, DateTime? endDate = null)
        {
            var query = await _unitOfWork.Repository<Payment>().GetAsync(
                p => p.Appointment.PsychologistId == psychologistId,
                includeProperties: "Appointment,Appointment.Patient,Appointment.Patient.Person"
            );

            if (!string.IsNullOrEmpty(searchTerm))
            {
                var lowerSearch = searchTerm.ToLower();
                query = query.Where(p => 
                    (p.Appointment.Patient.Person.FirstName.ToLower() + " " + p.Appointment.Patient.Person.LastName.ToLower()).Contains(lowerSearch) ||
                    (p.TransactionId != null && p.TransactionId.ToLower().Contains(lowerSearch))
                );
            }

            if (!string.IsNullOrEmpty(status) && status != "all")
            {
                query = query.Where(p => p.Status == status);
            }

            if (startDate.HasValue)
            {
                query = query.Where(p => p.Date.Date >= startDate.Value.Date);
            }

            if (endDate.HasValue)
            {
                query = query.Where(p => p.Date.Date <= endDate.Value.Date);
            }

            int totalCount = query.Count();

            var pagedData = query
                .OrderByDescending(p => p.Date)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToList();

            return (pagedData, totalCount);
        }

        public async Task<(IEnumerable<PaymentManagementDto> Payments, int TotalCount)> GetPaymentManagementAsync(int? psychologistId = null, int? patientId = null, string? searchTerm = null, string? status = null, DateTime? startDate = null, DateTime? endDate = null, int page = 1, int pageSize = 10)
        {
            var invoices = await _unitOfWork.Repository<Invoice>().GetAsync(
                i => i.Type == InvoiceType.ClientPurchase && i.Status == InvoiceStatus.Paid,
                includeProperties: "Patient.Person,Details,Details.Appointment,Details.Appointment.Psychologist.Person,Details.Appointment.Therapy"
            );

            if (patientId.HasValue)
            {
                invoices = invoices.Where(i => i.PatientId == patientId.Value);
            }

            if (startDate.HasValue)
            {
                invoices = invoices.Where(i => i.IssueDate.Date >= startDate.Value.Date);
            }

            if (endDate.HasValue)
            {
                invoices = invoices.Where(i => i.IssueDate.Date <= endDate.Value.Date);
            }

            var commissionRate = await _invoiceService.GetGlobalCommissionAsync();
            var result = new List<PaymentManagementDto>();

            foreach (var invoice in invoices)
            {
                foreach (var detail in invoice.Details)
                {
                    if (detail.Appointment == null) continue;

                    var appt = detail.Appointment;

                    if (psychologistId.HasValue && appt.PsychologistId != psychologistId.Value)
                    {
                        continue;
                    }

                    var psychologist = appt.Psychologist;
                    var therapistName = psychologist?.Person != null
                        ? $"{psychologist.Person.FirstName} {psychologist.Person.LastName}"
                        : "Unknown";

                    decimal unitPrice = detail.UnitPrice;
                    decimal commission = unitPrice * commissionRate;
                    decimal psychoShare = unitPrice - commission;

                    var paymentItem = new PaymentManagementDto
                    {
                        InvoiceId = invoice.Id,
                        InvoiceNumber = invoice.InvoiceNumber,
                        Date = invoice.IssueDate,
                        PatientId = invoice.PatientId ?? 0,
                        PatientName = invoice.Patient?.Person != null
                            ? $"{invoice.Patient.Person.FirstName} {invoice.Patient.Person.LastName}"
                            : "N/A",
                        PsychologistId = appt.PsychologistId,
                        PsychologistName = therapistName,
                        ServiceName = appt.Therapy?.Name ?? "General Session",
                        TotalAmount = unitPrice,
                        PsychologistShare = psychoShare,
                        PlatformCommission = commission,
                        IsPaidToPsychologist = appt.PsychologistInvoiceId != null,
                        PatientAttended = appt.PatientJoinedAt.HasValue,
                        PsychologistAttended = appt.PsychologistJoinedAt.HasValue,
                        AppointmentId = appt.Id,
                        PsychologistPaymentAccount = psychologist?.PaymentAccount
                    };

                    result.Add(paymentItem);
                }
            }

            if (!string.IsNullOrWhiteSpace(searchTerm))
            {
                var lowerSearch = searchTerm.Trim();
                result = result
                    .Where(r =>
                        (r.PsychologistName != null && r.PsychologistName.Contains(lowerSearch, StringComparison.OrdinalIgnoreCase)) ||
                        (r.PatientName != null && r.PatientName.Contains(lowerSearch, StringComparison.OrdinalIgnoreCase)) ||
                        (r.InvoiceNumber != null && r.InvoiceNumber.Contains(lowerSearch, StringComparison.OrdinalIgnoreCase)))
                    .ToList();
            }

            if (!string.IsNullOrWhiteSpace(status) && status != "all")
            {
                var isPaid = status.Equals("paid", StringComparison.OrdinalIgnoreCase);
                result = result.Where(r => r.IsPaidToPsychologist == isPaid).ToList();
            }

            var orderedResult = result
                .OrderByDescending(r => r.Date)
                .ThenBy(r => r.PsychologistName ?? string.Empty)
                .ThenBy(r => r.PatientName ?? string.Empty)
                .ToList();

            var safePage = page <= 0 ? 1 : page;
            var safePageSize = pageSize <= 0 ? 10 : pageSize;
            var totalCount = orderedResult.Count;
            var pagedResult = orderedResult
                .Skip((safePage - 1) * safePageSize)
                .Take(safePageSize)
                .ToList();

            return (pagedResult, totalCount);
        }

        public async Task<(IEnumerable<AdminPaymentViewDto> Payments, int TotalCount)> GetAllPaymentsAsync(int page = 1, int pageSize = 10, string? searchTerm = null, string? patientIdentification = null, string? status = null, DateTime? startDate = null, DateTime? endDate = null)
        {
            var query = await _unitOfWork.Repository<Payment>().GetAsync(
                includeProperties: "Appointment,Appointment.Patient,Appointment.Patient.Person,Appointment.Therapy,Appointment.Psychologist.Person"
            );

            if (!string.IsNullOrEmpty(searchTerm))
            {
                var lowerSearch = searchTerm.ToLower();
                query = query.Where(p => 
                    (p.Appointment.Patient.Person.FirstName.ToLower() + " " + p.Appointment.Patient.Person.LastName.ToLower()).Contains(lowerSearch) ||
                    (p.TransactionId != null && p.TransactionId.ToLower().Contains(lowerSearch))
                );
            }

            if (!string.IsNullOrEmpty(patientIdentification))
            {
                // Identification field does not exist in Person entity, searching in UserId (fallback)
                var lowerId = patientIdentification.ToLower();
                query = query.Where(p => p.Appointment.Patient.Person.UserId.ToLower().Contains(lowerId));
            }

            if (!string.IsNullOrEmpty(status) && status != "all")
            {
                query = query.Where(p => p.Status.ToLower() == status.ToLower());
            }

            if (startDate.HasValue)
            {
                query = query.Where(p => p.Date.Date >= startDate.Value.Date);
            }

            if (endDate.HasValue)
            {
                query = query.Where(p => p.Date.Date <= endDate.Value.Date);
            }

            int totalCount = query.Count();

            var pagedData = query
                .OrderByDescending(p => p.Date)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(p => new AdminPaymentViewDto
                {
                    PaymentId = p.Id,
                    Date = p.Date,
                    Amount = p.Amount,
                    Status = p.Status,
                    TransactionId = p.TransactionId,
                    PatientId = p.Appointment.PatientId,
                    PatientName = $"{p.Appointment.Patient.Person.FirstName} {p.Appointment.Patient.Person.LastName}",
                    PatientIdentification = p.Appointment.Patient.Person.UserId, // Placeholder or specific field
                    AppointmentId = p.AppointmentId,
                    TherapyName = p.Appointment.Therapy?.Name,
                    PsychologistName = p.Appointment.Psychologist?.Person != null 
                        ? $"{p.Appointment.Psychologist.Person.FirstName} {p.Appointment.Psychologist.Person.LastName}" 
                        : "N/A",
                    PsychologistPaymentAccount = p.Appointment?.Psychologist?.PaymentAccount
                })
                .ToList();

            return (pagedData, totalCount);
        }

        public async Task ProcessPsychologistPayoutAsync(
            PsychologistPayoutRequestDto request,
            string? processedByUserId = null,
            string? processedByName = null,
            CancellationToken cancellationToken = default)
        {
            var invoice = await _invoiceService.GeneratePsychologistPayoutAsync(
                request.PsychologistId,
                request.AppointmentIds,
                processedByUserId,
                processedByName,
                cancellationToken);

            var actorId = string.IsNullOrWhiteSpace(processedByUserId) ? "Admin" : processedByUserId;
            await _auditService.LogAsync(
                actorId,
                "Payout",
                "Invoice",
                invoice.Id.ToString(),
                $"Payout {invoice.InvoiceNumber} processed for psychologist {request.PsychologistId} ({request.AppointmentIds.Count} appointments)");
        }

        public async Task MarkPaymentAsPaidAsync(int paymentId)
        {
            var payment = await _unitOfWork.Repository<Payment>().GetByIdAsync(paymentId);
            if (payment == null) throw new Exception("Payment not found");

            if (payment.Status == "Completed") return; // Already processed

            payment.Status = "Completed";
            _unitOfWork.Repository<Payment>().Update(payment);

            // Update associated invoice
            var invoice = (await _unitOfWork.Repository<Invoice>().GetAsync(i => i.PaymentId == payment.Id)).FirstOrDefault();
            if (invoice != null)
            {
                invoice.Status = InvoiceStatus.Paid;
                _unitOfWork.Repository<Invoice>().Update(invoice);
            }

            // Update associated appointment
            var appointment = (await _unitOfWork.Repository<Appointment>().GetAsync(
                a => a.Id == payment.AppointmentId,
                includeProperties: "Patient.Person.User,Psychologist.Person.User,Therapy,SessionPackage"
            )).FirstOrDefault();

            if (appointment != null)
            {
                appointment.Status = AppointmentStatus.Confirmed;

                if (appointment.SessionPackage != null)
                {
                    appointment.SessionPackage.IsActive = true;
                    appointment.SessionPackage.PaymentId = payment.Id;
                    _unitOfWork.Repository<SessionPackage>().Update(appointment.SessionPackage);
                }

                // Generate Daily room if it's an online session and doesn't have one
                if (string.IsNullOrEmpty(appointment.VideoLink))
                {
                    try
                    {
                        appointment.VideoLink = await _videoService.GenerateMeetingLinkAsync(appointment);
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"Error generating Daily room: {ex.Message}");
                        // Continue even if Daily fails
                    }
                }

                _unitOfWork.Repository<Appointment>().Update(appointment);

                // Send email notifications independently
                try
                {
                    await _emailService.SendAppointmentNotificationAsync(appointment);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error sending psychologist email notification: {ex.Message}");
                }

                try
                {
                    await _emailService.SendPaymentConfirmationAsync(appointment);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error sending patient payment confirmation: {ex.Message}");
                }
            }

            await _unitOfWork.CompleteAsync();

            await _auditService.LogAsync("Admin", "ManualPaid", "Payment", 
                paymentId.ToString(), $"Payment marked as paid manually. Appointment: {payment.AppointmentId}");
        }
    }
}
