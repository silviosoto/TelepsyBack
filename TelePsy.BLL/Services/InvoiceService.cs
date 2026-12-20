using System;
using System.Collections.Generic;
using System.Globalization;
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
    public class InvoiceService : IInvoiceService
    {
        private readonly IUnitOfWork _unitOfWork;
        private const string CommissionKey = "CommissionRate";
        private const decimal DefaultCommission = 0.30m;

        public InvoiceService(IUnitOfWork unitOfWork)
        {
            _unitOfWork = unitOfWork;
        }

        public async Task<Invoice> GeneratePatientInvoiceAsync(int paymentId)
        {
            var payment = await _unitOfWork.Repository<Payment>().GetByIdAsync(paymentId);
            if (payment == null) throw new Exception("Payment not found");
            if (payment.PatientInvoiceId != null) throw new Exception("Invoice already exists for this payment");

            var appointment = await _unitOfWork.Repository<Appointment>().GetByIdAsync(payment.AppointmentId);

            var invoice = new Invoice
            {
                InvoiceNumber = $"INV-{DateTime.UtcNow:yyyyMMdd}-{payment.Id}",
                IssueDate = DateTime.UtcNow,
                TotalAmount = payment.Amount,
                Type = InvoiceType.ClientPurchase,
                Status = InvoiceStatus.Paid,
                PatientId = appointment.PatientId,
                PaymentId = paymentId,
                Details = new List<InvoiceDetail>
                {
                    new InvoiceDetail
                    {
                        AppointmentId = appointment.Id,
                        Description = "Psychology Session",
                        UnitPrice = payment.Amount,
                        CommissionRate = 0m,
                        CommissionAmount = 0m,
                        Total = payment.Amount
                    }
                }
            };

            await _unitOfWork.Repository<Invoice>().AddAsync(invoice);
            await _unitOfWork.CompleteAsync();

            payment.PatientInvoiceId = invoice.Id;
            _unitOfWork.Repository<Payment>().Update(payment);
            await _unitOfWork.CompleteAsync();

            return invoice;
        }

        public async Task<Invoice> GeneratePsychologistPayoutAsync(
            int psychologistId,
            List<int> appointmentIds,
            string? processedByUserId = null,
            string? processedByName = null,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (appointmentIds == null || !appointmentIds.Any())
                throw new Exception("Debe seleccionar al menos una sesión para liquidar.");

            var distinctAppointmentIds = appointmentIds.Distinct().ToList();
            if (distinctAppointmentIds.Count != appointmentIds.Count)
                throw new Exception("Hay sesiones duplicadas en la liquidación.");

            var commissionRate = await GetGlobalCommissionAsync();

            var appointments = (await _unitOfWork.Repository<Appointment>().GetAsync(
                a => distinctAppointmentIds.Contains(a.Id),
                includeProperties: "Payment,SessionPackage,SessionPackage.Payment,Patient.Person,Therapy"
            )).ToList();

            if (appointments.Count != distinctAppointmentIds.Count)
                throw new Exception("Una o más sesiones no existen.");

            if (appointments.Any(a => a.PsychologistId != psychologistId))
                throw new Exception("Todas las sesiones seleccionadas deben pertenecer al mismo psicólogo.");

            if (appointments.Any(a => a.PsychologistInvoiceId != null))
                throw new Exception("Hay sesiones que ya fueron liquidadas previamente.");

            if (appointments.Any(a => !a.PatientJoinedAt.HasValue || !a.PsychologistJoinedAt.HasValue))
                throw new Exception("Solo se pueden liquidar sesiones con asistencia confirmada del paciente y del psicólogo.");

            string? resolvedProcessorName = string.IsNullOrWhiteSpace(processedByName)
                ? null
                : processedByName.Trim();

            if (string.IsNullOrWhiteSpace(resolvedProcessorName) && !string.IsNullOrWhiteSpace(processedByUserId))
            {
                var personRepo = _unitOfWork.Repository<Person>();
                if (personRepo != null)
                {
                    var processorPerson = (await personRepo.GetAsync(
                        p => p.UserId == processedByUserId,
                        includeProperties: "User"
                    )).FirstOrDefault();

                    if (processorPerson != null)
                    {
                        var fullName = $"{processorPerson.FirstName} {processorPerson.LastName}".Trim();
                        resolvedProcessorName = !string.IsNullOrWhiteSpace(fullName)
                            ? fullName
                            : processorPerson.User?.Email;
                    }
                }
            }

            string? paymentAccountSnapshot = null;
            var psychologistRepo = _unitOfWork.Repository<Psychologist>();
            if (psychologistRepo != null)
            {
                var psychologist = await psychologistRepo.GetByIdAsync(psychologistId);
                paymentAccountSnapshot = psychologist?.PaymentAccount;
            }

            var invoice = new Invoice
            {
                InvoiceNumber =
                    $"PAY-{DateTime.UtcNow:yyyyMMdd}-{psychologistId}-{Guid.NewGuid().ToString().Substring(0, 4)}",
                IssueDate = DateTime.UtcNow,
                Type = InvoiceType.PsychologistPayout,
                Status = InvoiceStatus.Issued,
                PsychologistId = psychologistId,
                ProcessedByUserId = processedByUserId,
                ProcessedByName = resolvedProcessorName,
                PaymentAccountSnapshot = paymentAccountSnapshot,
                Details = new List<InvoiceDetail>()
            };

            decimal totalPayout = 0m;

            foreach (var appt in appointments)
            {
                decimal price;
                string description;

                if (appt.SessionPackage != null)
                {
                    if (appt.Payment == null && appt.SessionPackage.Payment == null && !appt.SessionPackage.IsActive)
                        throw new Exception($"Appointment {appt.Id} has no payment record.");

                    price = appt.SessionPackage.TotalSessions > 0
                        ? Math.Round(appt.SessionPackage.FinalAmount / appt.SessionPackage.TotalSessions, 2, MidpointRounding.AwayFromZero)
                        : (appt.Payment?.Amount ?? appt.Rate);

                    var therapyLabel = appt.Therapy?.Name ?? "Sesión psicológica";
                    description = $"Sesión de paquete ({appt.SessionPackage.TotalSessions} sesiones) - {therapyLabel}";
                }
                else
                {
                    if (appt.Payment == null)
                        throw new Exception($"Appointment {appt.Id} has no payment record.");

                    price = appt.Payment.Amount;
                    description = appt.Therapy != null
                        ? $"Sesión individual - {appt.Therapy.Name}"
                        : $"Payout for Session {appt.Id}";
                }

                decimal commission = Math.Round(price * commissionRate, 2, MidpointRounding.AwayFromZero);
                decimal payout = price - commission;

                invoice.Details.Add(new InvoiceDetail
                {
                    AppointmentId = appt.Id,
                    Description = description,
                    UnitPrice = price,
                    CommissionRate = commissionRate,
                    CommissionAmount = commission,
                    Total = payout
                });

                totalPayout += payout;
                appt.PsychologistInvoice = invoice;
            }

            invoice.TotalAmount = totalPayout;

            await _unitOfWork.Repository<Invoice>().AddAsync(invoice);
            await _unitOfWork.CompleteAsync();

            return invoice;
        }

        public async Task<Invoice> GetInvoiceByIdAsync(int id)
        {
            var invoice = (await _unitOfWork.Repository<Invoice>().GetAsync(
                i => i.Id == id,
                includeProperties: "Details,Details.Appointment,Patient.Person,Psychologist.Person,ProcessedByUser.Person"
            )).FirstOrDefault();

            return invoice;
        }

        public async Task<IEnumerable<Invoice>> GetPatientInvoicesByUserIdAsync(string userId)
        {
            var person = (await _unitOfWork.Repository<Person>().GetAsync(p => p.UserId == userId)).FirstOrDefault();
            if (person == null) return new List<Invoice>();

            var patient = (await _unitOfWork.Repository<Patient>().GetAsync(p => p.PersonId == person.Id)).FirstOrDefault();
            if (patient == null) return new List<Invoice>();

            var invoices = await _unitOfWork.Repository<Invoice>().GetAsync(
                i => i.PatientId == patient.Id && i.Type == InvoiceType.ClientPurchase,
                includeProperties: "Details,Details.Appointment,Payment");

            return invoices.OrderByDescending(i => i.IssueDate);
        }

        public async Task<PsychologistPayoutListResponseDto> GetPsychologistPayoutsByUserIdAsync(
            string userId,
            int page = 1,
            int pageSize = 10,
            DateTime? startDate = null,
            DateTime? endDate = null,
            string? search = null,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var safePage = page <= 0 ? 1 : page;
            var safePageSize = pageSize <= 0 ? 10 : Math.Min(pageSize, 100);

            var psychologist = await ResolvePsychologistByUserIdAsync(userId);
            if (psychologist == null)
            {
                return new PsychologistPayoutListResponseDto
                {
                    Page = safePage,
                    PageSize = safePageSize
                };
            }

            var invoices = await _unitOfWork.Repository<Invoice>().GetAsync(
                i => i.PsychologistId == psychologist.Id && i.Type == InvoiceType.PsychologistPayout,
                includeProperties: "Details,Details.Appointment,Details.Appointment.Patient.Person,Details.Appointment.Therapy,Details.Appointment.SessionPackage,Psychologist.Person,ProcessedByUser.Person"
            );

            if (startDate.HasValue)
            {
                var start = startDate.Value.Date;
                invoices = invoices.Where(i => i.IssueDate.Date >= start);
            }

            if (endDate.HasValue)
            {
                var end = endDate.Value.Date;
                invoices = invoices.Where(i => i.IssueDate.Date <= end);
            }

            var orderedInvoices = invoices
                .OrderByDescending(i => i.IssueDate)
                .ThenByDescending(i => i.Id)
                .ToList();

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim();
                orderedInvoices = orderedInvoices
                    .Where(inv => MatchesPayoutSearch(inv, term))
                    .ToList();
            }

            var summaries = orderedInvoices
                .Select(MapToPayoutSummary)
                .ToList();

            var totalCount = summaries.Count;
            var pagedItems = summaries
                .Skip((safePage - 1) * safePageSize)
                .Take(safePageSize)
                .ToList();

            return new PsychologistPayoutListResponseDto
            {
                Items = pagedItems,
                TotalCount = totalCount,
                Page = safePage,
                PageSize = safePageSize,
                SummaryGrossAmount = summaries.Sum(s => s.GrossAmount),
                SummaryTotalCharges = summaries.Sum(s => s.TotalCharges),
                SummaryNetAmount = summaries.Sum(s => s.NetAmount),
                SummaryTotalSessions = summaries.Sum(s => s.SessionCount)
            };
        }

        public async Task<PsychologistPayoutDetailDto?> GetPsychologistPayoutDetailByUserIdAsync(
            string userId,
            int invoiceId,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var psychologist = await ResolvePsychologistByUserIdAsync(userId);
            if (psychologist == null) return null;

            var invoice = (await _unitOfWork.Repository<Invoice>().GetAsync(
                i => i.Id == invoiceId
                     && i.PsychologistId == psychologist.Id
                     && i.Type == InvoiceType.PsychologistPayout,
                includeProperties: "Details,Details.Appointment,Details.Appointment.Patient.Person,Details.Appointment.Therapy,Details.Appointment.SessionPackage,Psychologist.Person,ProcessedByUser.Person"
            )).FirstOrDefault();

            if (invoice == null) return null;

            return MapToPayoutDetail(invoice);
        }

        public async Task<IEnumerable<Appointment>> GetUnpaidAppointmentsForPsychologistAsync(int psychologistId)
        {
            return await _unitOfWork.Repository<Appointment>().GetAsync(
                a => a.PsychologistId == psychologistId
                     && a.PsychologistInvoiceId == null
                     && (a.Status == AppointmentStatus.Completed ||
                         a.Status == AppointmentStatus.Confirmed),
                includeProperties: "Patient.Person,Payment,SessionPackage"
            );
        }

        public async Task<decimal> GetGlobalCommissionAsync()
        {
            var config = (await _unitOfWork.Repository<GlobalConfiguration>().GetAsync(c => c.Key == CommissionKey))
                .FirstOrDefault();
            if (config != null && decimal.TryParse(config.Value, NumberStyles.Any, CultureInfo.InvariantCulture, out var rate))
            {
                return rate > 1m ? rate / 100m : rate;
            }

            return DefaultCommission;
        }

        public async Task UpdateGlobalCommissionAsync(decimal rate)
        {
            var normalizedRate = rate > 1m ? rate / 100m : rate;
            var config = (await _unitOfWork.Repository<GlobalConfiguration>().GetAsync(c => c.Key == CommissionKey))
                .FirstOrDefault();
            if (config == null)
            {
                config = new GlobalConfiguration
                {
                    Key = CommissionKey,
                    Value = normalizedRate.ToString(CultureInfo.InvariantCulture)
                };
                await _unitOfWork.Repository<GlobalConfiguration>().AddAsync(config);
            }
            else
            {
                config.Value = normalizedRate.ToString(CultureInfo.InvariantCulture);
                config.LastUpdated = DateTime.UtcNow;
                _unitOfWork.Repository<GlobalConfiguration>().Update(config);
            }

            await _unitOfWork.CompleteAsync();
        }

        private async Task<Psychologist?> ResolvePsychologistByUserIdAsync(string userId)
        {
            if (string.IsNullOrWhiteSpace(userId)) return null;

            var person = (await _unitOfWork.Repository<Person>().GetAsync(p => p.UserId == userId)).FirstOrDefault();
            if (person == null) return null;

            return (await _unitOfWork.Repository<Psychologist>().GetAsync(p => p.PersonId == person.Id)).FirstOrDefault();
        }

        private static bool MatchesPayoutSearch(Invoice invoice, string term)
        {
            if (!string.IsNullOrEmpty(invoice.InvoiceNumber) &&
                invoice.InvoiceNumber.Contains(term, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            var (processorName, processorEmail) = ResolveProcessorIdentity(invoice);
            if (processorName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrEmpty(processorEmail) && processorEmail.Contains(term, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            if (invoice.Details != null)
            {
                foreach (var detail in invoice.Details)
                {
                    if (!string.IsNullOrEmpty(detail.Description) &&
                        detail.Description.Contains(term, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }

                    var patientPerson = detail.Appointment?.Patient?.Person;
                    if (patientPerson != null)
                    {
                        var patientFullName = $"{patientPerson.FirstName} {patientPerson.LastName}".Trim();
                        if (patientFullName.Contains(term, StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }

                    var therapyName = detail.Appointment?.Therapy?.Name;
                    if (!string.IsNullOrEmpty(therapyName) &&
                        therapyName.Contains(term, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static (string Name, string? Email) ResolveProcessorIdentity(Invoice invoice)
        {
            var email = invoice.ProcessedByUser?.Email;

            if (!string.IsNullOrWhiteSpace(invoice.ProcessedByName))
            {
                return (invoice.ProcessedByName.Trim(), email);
            }

            var person = invoice.ProcessedByUser?.Person;
            if (person != null)
            {
                var fullName = $"{person.FirstName} {person.LastName}".Trim();
                if (!string.IsNullOrWhiteSpace(fullName))
                {
                    return (fullName, email);
                }
            }

            if (!string.IsNullOrWhiteSpace(email))
            {
                return (email, email);
            }

            return ("Administración TelePsy", null);
        }

        private static PsychologistPayoutItemDto MapToPayoutItem(InvoiceDetail detail)
        {
            var appt = detail.Appointment;
            var patientPerson = appt?.Patient?.Person;
            var patientName = patientPerson != null
                ? $"{patientPerson.FirstName} {patientPerson.LastName}".Trim()
                : "Paciente no disponible";

            string? patientDocument = null;
            if (patientPerson != null && !string.IsNullOrWhiteSpace(patientPerson.DocumentNumber))
            {
                patientDocument = string.IsNullOrWhiteSpace(patientPerson.DocumentType)
                    ? patientPerson.DocumentNumber
                    : $"{patientPerson.DocumentType} {patientPerson.DocumentNumber}";
            }

            var package = appt?.SessionPackage;
            bool isPackage = appt?.SessionPackageId.HasValue == true || package != null;

            decimal? packageDiscountPercentage = null;
            if (package != null)
            {
                packageDiscountPercentage = package.DiscountPercentage <= 1m
                    ? Math.Round(package.DiscountPercentage * 100m, 2, MidpointRounding.AwayFromZero)
                    : Math.Round(package.DiscountPercentage, 2, MidpointRounding.AwayFromZero);
            }

            decimal baseSessionPrice = detail.UnitPrice;
            if (isPackage && package != null && package.TotalSessions > 0 && package.OriginalTotalAmount > 0m)
            {
                baseSessionPrice = Math.Round(package.OriginalTotalAmount / package.TotalSessions, 2, MidpointRounding.AwayFromZero);
            }
            else if (isPackage && appt != null && appt.Rate > detail.UnitPrice)
            {
                baseSessionPrice = appt.Rate;
            }

            decimal packageDiscountAmount = isPackage && baseSessionPrice > detail.UnitPrice
                ? Math.Round(baseSessionPrice - detail.UnitPrice, 2, MidpointRounding.AwayFromZero)
                : 0m;

            decimal effectiveCommissionRate;
            if (detail.CommissionRate > 0m)
            {
                effectiveCommissionRate = detail.CommissionRate > 1m
                    ? detail.CommissionRate / 100m
                    : detail.CommissionRate;
            }
            else if (detail.UnitPrice > 0m && detail.CommissionAmount > 0m)
            {
                effectiveCommissionRate = Math.Round(detail.CommissionAmount / detail.UnitPrice, 4, MidpointRounding.AwayFromZero);
            }
            else
            {
                effectiveCommissionRate = 0m;
            }

            decimal commissionPercentage = Math.Round(effectiveCommissionRate * 100m, 2, MidpointRounding.AwayFromZero);

            var charges = new List<PayoutChargeDto>
            {
                new PayoutChargeDto
                {
                    Code = "PLATFORM_COMMISSION",
                    Name = "Comisión de plataforma",
                    Category = "Commission",
                    Percentage = commissionPercentage,
                    Amount = detail.CommissionAmount
                }
            };

            // Capture any additional deduction if UnitPrice - CommissionAmount differs from Total
            var additionalDeduction = Math.Round(detail.UnitPrice - detail.CommissionAmount - detail.Total, 2, MidpointRounding.AwayFromZero);
            if (additionalDeduction > 0.01m)
            {
                charges.Add(new PayoutChargeDto
                {
                    Code = "OTHER_CHARGES",
                    Name = "Otros cargos asociados",
                    Category = "Fee",
                    Percentage = detail.UnitPrice > 0m
                        ? Math.Round((additionalDeduction / detail.UnitPrice) * 100m, 2, MidpointRounding.AwayFromZero)
                        : null,
                    Amount = additionalDeduction
                });
            }

            var totalCharges = charges.Sum(c => c.Amount);

            return new PsychologistPayoutItemDto
            {
                DetailId = detail.Id,
                AppointmentId = detail.AppointmentId,
                Description = detail.Description ?? string.Empty,
                SessionDateTime = appt?.ScheduledTime,
                DurationMinutes = appt?.DurationMinutes ?? 45,
                PatientId = appt?.PatientId,
                PatientName = patientName,
                PatientDocument = patientDocument,
                TherapyName = appt?.Therapy?.Name ?? "Sesión psicológica",
                IsPackage = isPackage,
                SessionPackageId = appt?.SessionPackageId,
                PackageTotalSessions = package?.TotalSessions,
                PackageDiscountPercentage = packageDiscountPercentage,
                PackageTotalPaid = package?.FinalAmount,
                BaseSessionPrice = baseSessionPrice,
                PackageDiscountAmount = packageDiscountAmount,
                SessionPrice = detail.UnitPrice,
                CommissionPercentage = commissionPercentage,
                CommissionAmount = detail.CommissionAmount,
                TotalCharges = totalCharges,
                NetAmount = detail.Total,
                Charges = charges
            };
        }

        private static PsychologistPayoutSummaryDto MapToPayoutSummary(Invoice invoice)
        {
            var items = (invoice.Details ?? Enumerable.Empty<InvoiceDetail>())
                .Select(MapToPayoutItem)
                .ToList();

            var (processorName, processorEmail) = ResolveProcessorIdentity(invoice);
            var grossAmount = items.Sum(i => i.SessionPrice);
            var totalCommission = items.Sum(i => i.CommissionAmount);
            var totalCharges = items.Sum(i => i.TotalCharges);
            var netAmount = items.Any() ? items.Sum(i => i.NetAmount) : invoice.TotalAmount;
            var packageCount = items.Count(i => i.IsPackage);

            return new PsychologistPayoutSummaryDto
            {
                Id = invoice.Id,
                InvoiceNumber = invoice.InvoiceNumber ?? string.Empty,
                IssueDate = invoice.IssueDate,
                Status = invoice.Status.ToString(),
                SessionCount = items.Count,
                PackageSessionCount = packageCount,
                IndividualSessionCount = items.Count - packageCount,
                GrossAmount = grossAmount,
                TotalCommission = totalCommission,
                TotalCharges = totalCharges,
                NetAmount = netAmount,
                ProcessedByName = processorName,
                ProcessedByEmail = processorEmail,
                PaymentAccount = !string.IsNullOrWhiteSpace(invoice.PaymentAccountSnapshot)
                    ? invoice.PaymentAccountSnapshot
                    : invoice.Psychologist?.PaymentAccount
            };
        }

        private static PsychologistPayoutDetailDto MapToPayoutDetail(Invoice invoice)
        {
            var items = (invoice.Details ?? Enumerable.Empty<InvoiceDetail>())
                .Select(MapToPayoutItem)
                .OrderByDescending(i => i.SessionDateTime ?? DateTime.MinValue)
                .ThenBy(i => i.DetailId)
                .ToList();

            var (processorName, processorEmail) = ResolveProcessorIdentity(invoice);
            var psychologistPerson = invoice.Psychologist?.Person;
            var psychologistName = psychologistPerson != null
                ? $"{psychologistPerson.FirstName} {psychologistPerson.LastName}".Trim()
                : string.Empty;

            var chargesSummary = items
                .SelectMany(i => i.Charges)
                .GroupBy(c => new { c.Code, c.Name, c.Category, c.Percentage })
                .Select(g => new PayoutChargeDto
                {
                    Code = g.Key.Code,
                    Name = g.Key.Name,
                    Category = g.Key.Category,
                    Percentage = g.Key.Percentage,
                    Amount = g.Sum(x => x.Amount)
                })
                .OrderByDescending(c => c.Amount)
                .ToList();

            var packageCount = items.Count(i => i.IsPackage);

            return new PsychologistPayoutDetailDto
            {
                Id = invoice.Id,
                InvoiceNumber = invoice.InvoiceNumber ?? string.Empty,
                IssueDate = invoice.IssueDate,
                Status = invoice.Status.ToString(),
                PsychologistId = invoice.PsychologistId ?? 0,
                PsychologistName = psychologistName,
                PaymentAccount = !string.IsNullOrWhiteSpace(invoice.PaymentAccountSnapshot)
                    ? invoice.PaymentAccountSnapshot
                    : invoice.Psychologist?.PaymentAccount,
                ProcessedByUserId = invoice.ProcessedByUserId,
                ProcessedByName = processorName,
                ProcessedByEmail = processorEmail,
                SessionCount = items.Count,
                PackageSessionCount = packageCount,
                IndividualSessionCount = items.Count - packageCount,
                BaseGrossAmount = items.Sum(i => i.BaseSessionPrice),
                TotalPackageDiscount = items.Sum(i => i.PackageDiscountAmount),
                GrossAmount = items.Sum(i => i.SessionPrice),
                TotalCommission = items.Sum(i => i.CommissionAmount),
                TotalCharges = items.Sum(i => i.TotalCharges),
                NetAmount = items.Any() ? items.Sum(i => i.NetAmount) : invoice.TotalAmount,
                ChargesSummary = chargesSummary,
                Items = items
            };
        }
    }
}
