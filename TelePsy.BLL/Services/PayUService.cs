using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using TelePsy.BLL.Interfaces;
using TelePsy.DAL.Repositories;
using TelePsy.Domain.Entities;
using TelePsy.Domain.Enums;
using System.Globalization;

namespace TelePsy.BLL.Services
{
    public class PayUService : ILegacyPayUPaymentService
    {
        private readonly IUnitOfWork _unitOfWork;
        private readonly IEmailService _emailService;
        private readonly IVideoService _videoService;
        private readonly string _merchantId;
        private readonly string _apiKey;

        public PayUService(IUnitOfWork unitOfWork, IConfiguration configuration, IEmailService emailService, IVideoService videoService)
        {
            _unitOfWork = unitOfWork;
            _emailService = emailService;
            _videoService = videoService;
            _merchantId = configuration["PayU:MerchantId"] ?? string.Empty;
            _apiKey = configuration["PayU:ApiKey"] ?? string.Empty;
        }

        public async Task<bool> ProcessPaymentConfirmationAsync(PayUConfirmationData data)
        {
            // Verify signature
            string expectedSignature =
                GenerateConfirmationSignature(data.ReferenceCode, data.Amount,
                    data.Currency, data.State);

            // Note: PayU signatures are usually compared case-insensitively.
            if (!string.Equals(expectedSignature, data.Signature, StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine($"Invalid Signature. Expected: {expectedSignature}, Received: {data.Signature}");
                return false;
            }

            var payment = (await _unitOfWork.Repository<Payment>().GetAsync(p => p.TransactionId == data.ReferenceCode))
                .FirstOrDefault();

            if (payment == null)
            {
                Console.WriteLine($"Payment with reference {data.ReferenceCode} not found.");
                return false;
            }

            // IDEMPOTENCY: If payment is already completed or failed, don't process again
            if (payment.Status == "Completed" || payment.Status == "Failed")
            {
                Console.WriteLine($"Payment {data.ReferenceCode} already processed with status: {payment.Status}. Skipping.");
                return true; // Return true because we already did the work, PayU should stop retrying
            }

            if (data.State == 4) // Approved
            {
                payment.Status = "Completed";
                payment.TransactionId = data.TransactionId; // Update with PayU's transaction ID

                var invoice = (await _unitOfWork.Repository<Invoice>().GetAsync(i => i.PaymentId == payment.Id))
                    .FirstOrDefault();
                if (invoice != null)
                {
                    invoice.Status = InvoiceStatus.Paid;
                    _unitOfWork.Repository<Invoice>().Update(invoice);
                }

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

                    // Generate Daily room if it's an online session
                    try
                    {
                        if (string.IsNullOrEmpty(appointment.VideoLink))
                        {
                            appointment.VideoLink = await _videoService.GenerateMeetingLinkAsync(appointment);
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"Error generating Daily room: {ex.Message}");
                    }

                    _unitOfWork.Repository<Appointment>().Update(appointment);

                    // Send email notifications independently so a failure in one does not block the other
                    var fullAppointment = (await _unitOfWork.Repository<Appointment>().GetAsync(
                        a => a.Id == appointment.Id,
                        includeProperties: "Patient.Person.User,Psychologist.Person.User,Therapy,SessionPackage"
                    )).FirstOrDefault() ?? appointment;

                    try
                    {
                        await _emailService.SendAppointmentNotificationAsync(fullAppointment);
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"Error sending psychologist notification: {ex.Message}");
                    }

                    try
                    {
                        await _emailService.SendPaymentConfirmationAsync(fullAppointment);
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"Error sending patient payment confirmation: {ex.Message}");
                    }
                }
            }
            else if (data.State == 6) // Declined
            {
                payment.Status = "Failed";
            }
            else if (data.State == 5) // Expired
            {
                payment.Status = "Expired";
            }

            _unitOfWork.Repository<Payment>().Update(payment);
            await _unitOfWork.CompleteAsync();

            return true;
        }

        private string GenerateConfirmationSignature(string referenceCode, decimal amount, string currency, int state)
        {
            // Confirmation Signature: ApiKey~merchant_id~reference_sale~value~currency~state_pol
            // Note: Use exactly one decimal without dropping it even if it's .0 as per PayU specifications.
            string amountStr = amount.ToString("F1", CultureInfo.InvariantCulture);
            string rawSignature = $"{_apiKey}~{_merchantId}~{referenceCode}~{amountStr}~{currency}~{state}";
            return ComputeMd5(rawSignature);
        }

        private string ComputeMd5(string input)
        {
            using (MD5 md5 = MD5.Create())
            {
                byte[] inputBytes = Encoding.UTF8.GetBytes(input);
                byte[] hashBytes = md5.ComputeHash(inputBytes);

                StringBuilder sb = new StringBuilder();
                foreach (byte b in hashBytes)
                {
                    sb.Append(b.ToString("x2"));
                }

                return sb.ToString();
            }
        }
    }
}
