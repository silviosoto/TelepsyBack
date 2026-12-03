using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using TelePsy.BLL.Interfaces;
using TelePsy.DAL.Repositories;
using TelePsy.Domain.DTOs;
using TelePsy.Domain.Entities;
using TelePsy.Domain.Enums;

namespace TelePsy.BLL.Services
{
    public sealed class WompiPaymentService : IPaymentService
    {
        private const string ProviderName = "Wompi";
        private const string CheckoutUrl = "https://checkout.wompi.co/p/";
        private readonly IUnitOfWork _unitOfWork;
        private readonly IEmailService _emailService;
        private readonly IVideoService _videoService;
        private readonly ILogger<WompiPaymentService> _logger;
        private readonly string _publicKey;
        private readonly string _integritySecret;
        private readonly string _eventSecret;
        private readonly string _environment;
        private readonly string _redirectUrl;

        public WompiPaymentService(
            IUnitOfWork unitOfWork,
            IConfiguration configuration,
            IEmailService emailService,
            IVideoService videoService,
            ILogger<WompiPaymentService> logger)
        {
            _unitOfWork = unitOfWork;
            _emailService = emailService;
            _videoService = videoService;
            _logger = logger;
            _publicKey = configuration["Wompi:PublicKey"] ?? string.Empty;
            _integritySecret = configuration["Wompi:IntegritySecret"] ?? string.Empty;
            _eventSecret = configuration["Wompi:EventSecret"] ?? string.Empty;
            _environment = configuration["Wompi:Environment"] ?? "test";
            _redirectUrl = configuration["Wompi:RedirectUrl"] ?? string.Empty;
        }

        public async Task<WompiCheckoutData> CreatePaymentRequestAsync(int invoiceId, string userId)
        {
            EnsureCheckoutConfiguration();

            var invoice = (await _unitOfWork.Repository<Invoice>().GetAsync(
                item => item.Id == invoiceId,
                includeProperties: "Patient.Person,Details"
            )).FirstOrDefault();

            if (invoice == null)
            {
                throw new KeyNotFoundException("Invoice not found.");
            }

            if (!string.Equals(invoice.Patient?.Person?.UserId, userId, StringComparison.Ordinal))
            {
                throw new UnauthorizedAccessException("The invoice does not belong to this patient.");
            }

            if (invoice.Status == InvoiceStatus.Paid)
            {
                throw new InvalidOperationException("This invoice has already been paid.");
            }

            var appointmentId = invoice.Details?.FirstOrDefault()?.AppointmentId ?? 0;
            if (appointmentId == 0)
            {
                throw new InvalidOperationException("The invoice has no associated appointment.");
            }

            var amountInCents = ToAmountInCents(invoice.TotalAmount);
            var paymentRepository = _unitOfWork.Repository<Payment>();
            var payment = (await paymentRepository.GetAsync(
                item => item.PatientInvoiceId == invoice.Id || item.AppointmentId == appointmentId,
                includeProperties: "Attempts"
            )).FirstOrDefault();

            PaymentAttempt? attempt = null;
            if (payment != null)
            {
                if (payment.Status == "Completed")
                {
                    throw new InvalidOperationException("This invoice has already been paid.");
                }

                attempt = payment.Attempts
                    .Where(item => item.Provider == ProviderName && item.Status == "PENDING")
                    .OrderByDescending(item => item.CreatedAt)
                    .FirstOrDefault();

                if (attempt != null && ToAmountInCents(attempt.Amount) != amountInCents)
                {
                    throw new InvalidOperationException(
                        "The invoice amount changed while a Wompi payment attempt is still pending.");
                }

                if (attempt == null &&
                    payment.Status == "Pending" &&
                    payment.Attempts.Any(item => item.Provider == "PayU" && item.Status == "PENDING"))
                {
                    throw new InvalidOperationException(
                        "A PayU payment is still pending. Complete or reconcile it before starting Wompi.");
                }
            }

            if (attempt == null)
            {
                var reference = $"TP-{invoice.Id}-{Guid.NewGuid():N}";
                if (payment == null)
                {
                    payment = new Payment
                    {
                        Amount = invoice.TotalAmount,
                        Date = DateTime.UtcNow,
                        Status = "Pending",
                        TransactionId = reference,
                        AppointmentId = appointmentId,
                        PatientInvoiceId = invoice.Id
                    };

                    await paymentRepository.AddAsync(payment);
                    await _unitOfWork.CompleteAsync();

                    invoice.PaymentId = payment.Id;
                    _unitOfWork.Repository<Invoice>().Update(invoice);
                }
                else
                {
                    payment.Amount = invoice.TotalAmount;
                    payment.Date = DateTime.UtcNow;
                    payment.Status = "Pending";
                    payment.TransactionId = reference;
                    payment.PatientInvoiceId = invoice.Id;
                    paymentRepository.Update(payment);

                    if (invoice.PaymentId != payment.Id)
                    {
                        invoice.PaymentId = payment.Id;
                        _unitOfWork.Repository<Invoice>().Update(invoice);
                    }
                }

                attempt = new PaymentAttempt
                {
                    PaymentId = payment.Id,
                    Provider = ProviderName,
                    ProviderReference = reference,
                    Amount = invoice.TotalAmount,
                    Currency = "COP",
                    Status = "PENDING",
                    CreatedAt = DateTime.UtcNow
                };

                await _unitOfWork.Repository<PaymentAttempt>().AddAsync(attempt);
                await _unitOfWork.CompleteAsync();
            }

            var redirectUrl = QueryHelpers.AddQueryString(_redirectUrl, "reference", attempt.ProviderReference);
            return new WompiCheckoutData
            {
                PublicKey = _publicKey,
                Currency = attempt.Currency,
                AmountInCents = amountInCents,
                Reference = attempt.ProviderReference,
                IntegritySignature = WompiSignatureVerifier.GenerateIntegritySignature(
                    attempt.ProviderReference,
                    amountInCents,
                    attempt.Currency,
                    _integritySecret),
                RedirectUrl = redirectUrl
            };
        }

        public async Task<bool> ProcessWompiEventAsync(
            WompiEventRequest request,
            string? eventChecksumHeader)
        {
            EnsureEventConfiguration();

            var signature = request.Signature;
            if (!string.Equals(request.Event, "transaction.updated", StringComparison.Ordinal) ||
                !string.Equals(request.Environment, _environment, StringComparison.Ordinal) ||
                signature == null ||
                !WompiSignatureVerifier.VerifyEvent(request, _eventSecret) ||
                (!string.IsNullOrWhiteSpace(eventChecksumHeader) &&
                 !string.Equals(eventChecksumHeader, signature.Checksum, StringComparison.OrdinalIgnoreCase)))
            {
                _logger.LogWarning("Rejected Wompi event because its type, environment, or checksum was invalid.");
                return false;
            }

            if (!request.Data.TryGetProperty("transaction", out var transaction) ||
                !TryGetString(transaction, "reference", out var reference) ||
                !TryGetString(transaction, "status", out var transactionStatus) ||
                !TryGetString(transaction, "id", out var transactionId) ||
                !TryGetString(transaction, "currency", out var currency) ||
                !TryGetInt64(transaction, "amount_in_cents", out var amountInCents))
            {
                _logger.LogWarning("Rejected Wompi transaction event with missing transaction fields.");
                return false;
            }

            var attempt = (await _unitOfWork.Repository<PaymentAttempt>().GetAsync(
                item => item.Provider == ProviderName && item.ProviderReference == reference,
                includeProperties: "Payment"
            )).FirstOrDefault();

            if (attempt == null)
            {
                _logger.LogWarning("No Wompi payment attempt found for reference {Reference}.", reference);
                return false;
            }

            if (!string.Equals(currency, attempt.Currency, StringComparison.Ordinal) ||
                amountInCents != ToAmountInCents(attempt.Amount))
            {
                _logger.LogWarning("Wompi event values do not match payment attempt {Reference}.", reference);
                return false;
            }

            if (transactionStatus != "PENDING" &&
                transactionStatus != "APPROVED" &&
                transactionStatus != "DECLINED" &&
                transactionStatus != "ERROR" &&
                transactionStatus != "VOIDED")
            {
                _logger.LogWarning("Unsupported Wompi transaction status {Status}.", transactionStatus);
                return false;
            }

            if (IsTerminalWompiStatus(attempt.Status) &&
                (attempt.Status == transactionStatus || transactionStatus != "APPROVED"))
            {
                return true;
            }

            attempt.Status = transactionStatus;
            attempt.GatewayTransactionId = transactionId;
            attempt.UpdatedAt = DateTime.UtcNow;
            _unitOfWork.Repository<PaymentAttempt>().Update(attempt);

            var payment = attempt.Payment;
            var isCurrentAttempt = string.Equals(
                payment.TransactionId,
                attempt.ProviderReference,
                StringComparison.Ordinal);
            var wasCompleted = payment.Status == "Completed";

            if (transactionStatus == "APPROVED")
            {
                if (!wasCompleted)
                {
                    payment.Status = "Completed";
                    payment.TransactionId = transactionId;
                    _unitOfWork.Repository<Payment>().Update(payment);
                    await MarkInvoiceAndAppointmentPaidAsync(payment);
                }
            }
            else if (isCurrentAttempt)
            {
                payment.Status = transactionStatus == "PENDING"
                    ? "Pending"
                    : transactionStatus == "VOIDED" ? "Voided" : "Failed";
                _unitOfWork.Repository<Payment>().Update(payment);
            }

            await _unitOfWork.CompleteAsync();

            if (transactionStatus == "APPROVED" && !wasCompleted)
            {
                await CompleteAppointmentSideEffectsAsync(payment.AppointmentId);
            }

            return true;
        }

        public async Task<PaymentStatusDto?> GetPaymentStatusAsync(string reference, string userId)
        {
            if (string.IsNullOrWhiteSpace(reference) || string.IsNullOrWhiteSpace(userId))
            {
                return null;
            }

            var attempt = (await _unitOfWork.Repository<PaymentAttempt>().GetAsync(
                item => item.Provider == ProviderName && item.ProviderReference == reference,
                includeProperties: "Payment.Appointment.Patient.Person"
            )).FirstOrDefault();

            if (attempt?.Payment?.Appointment?.Patient?.Person == null ||
                !string.Equals(
                    attempt.Payment.Appointment.Patient.Person.UserId,
                    userId,
                    StringComparison.Ordinal))
            {
                return null;
            }

            return new PaymentStatusDto
            {
                Reference = attempt.ProviderReference,
                Status = attempt.Status,
                Amount = attempt.Amount,
                Currency = attempt.Currency,
                TransactionId = attempt.GatewayTransactionId
            };
        }

        public static long ToAmountInCents(decimal amount)
        {
            var amountInCents = amount * 100m;
            if (amountInCents <= 0m || amountInCents != decimal.Truncate(amountInCents))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(amount),
                    "Payment amount must be positive and representable in whole COP cents.");
            }

            return decimal.ToInt64(amountInCents);
        }

        private void EnsureCheckoutConfiguration()
        {
            EnsureEnvironment();
            var expectedPublicPrefix = _environment == "test" ? "pub_test_" : "pub_prod_";
            var expectedIntegrityPrefix = _environment == "test" ? "test_integrity_" : "prod_integrity_";

            if (!_publicKey.StartsWith(expectedPublicPrefix, StringComparison.Ordinal) ||
                !_integritySecret.StartsWith(expectedIntegrityPrefix, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "Wompi public key and integrity secret must be configured for the selected environment.");
            }

            if (!Uri.TryCreate(_redirectUrl, UriKind.Absolute, out var redirectUri) ||
                (redirectUri.Scheme != Uri.UriSchemeHttps && redirectUri.IsLoopback == false))
            {
                throw new InvalidOperationException("Wompi redirect URL must use HTTPS outside localhost.");
            }
        }

        private void EnsureEventConfiguration()
        {
            EnsureEnvironment();
            var expectedEventPrefix = _environment == "test" ? "test_events_" : "prod_events_";
            if (!_eventSecret.StartsWith(expectedEventPrefix, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "Wompi event secret must be configured for the selected environment.");
            }
        }

        private void EnsureEnvironment()
        {
            if (_environment != "test" && _environment != "prod")
            {
                throw new InvalidOperationException("Wompi environment must be either 'test' or 'prod'.");
            }
        }

        private async Task MarkInvoiceAndAppointmentPaidAsync(Payment payment)
        {
            var invoice = (await _unitOfWork.Repository<Invoice>().GetAsync(
                item => item.PaymentId == payment.Id
            )).FirstOrDefault();

            if (invoice != null)
            {
                invoice.Status = InvoiceStatus.Paid;
                _unitOfWork.Repository<Invoice>().Update(invoice);
            }

            var appointment = (await _unitOfWork.Repository<Appointment>().GetAsync(
                item => item.Id == payment.AppointmentId,
                includeProperties: "SessionPackage"
            )).FirstOrDefault();

            if (appointment == null)
            {
                return;
            }

            appointment.Status = AppointmentStatus.Confirmed;
            if (appointment.SessionPackage != null)
            {
                appointment.SessionPackage.IsActive = true;
                appointment.SessionPackage.PaymentId = payment.Id;
                _unitOfWork.Repository<SessionPackage>().Update(appointment.SessionPackage);
            }

            _unitOfWork.Repository<Appointment>().Update(appointment);
        }

        private async Task CompleteAppointmentSideEffectsAsync(int appointmentId)
        {
            var appointment = (await _unitOfWork.Repository<Appointment>().GetAsync(
                item => item.Id == appointmentId,
                includeProperties: "Patient.Person,Psychologist.Person.User,Therapy,SessionPackage"
            )).FirstOrDefault();

            if (appointment == null)
            {
                return;
            }

            try
            {
                if (string.IsNullOrEmpty(appointment.VideoLink))
                {
                    appointment.VideoLink = await _videoService.GenerateMeetingLinkAsync(appointment);
                    _unitOfWork.Repository<Appointment>().Update(appointment);
                    await _unitOfWork.CompleteAsync();
                }
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Could not generate meeting link for appointment {AppointmentId}.", appointmentId);
            }

            try
            {
                await _emailService.SendAppointmentNotificationAsync(appointment);
                await _emailService.SendPaymentConfirmationAsync(appointment);
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Could not send payment notifications for appointment {AppointmentId}.", appointmentId);
            }
        }

        private static bool IsTerminalWompiStatus(string status) =>
            status == "APPROVED" ||
            status == "DECLINED" ||
            status == "ERROR" ||
            status == "VOIDED";

        private static bool TryGetString(JsonElement element, string propertyName, out string value)
        {
            value = string.Empty;
            if (!element.TryGetProperty(propertyName, out var property) ||
                property.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            value = property.GetString() ?? string.Empty;
            return value.Length > 0;
        }

        private static bool TryGetInt64(JsonElement element, string propertyName, out long value)
        {
            value = 0;
            return element.TryGetProperty(propertyName, out var property) &&
                property.ValueKind == JsonValueKind.Number &&
                property.TryGetInt64(out value);
        }
    }
}
