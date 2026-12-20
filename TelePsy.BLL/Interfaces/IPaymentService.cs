using System.Threading.Tasks;
using TelePsy.Domain.DTOs;

namespace TelePsy.BLL.Interfaces
{
    public interface IPaymentService
    {
        Task<WompiCheckoutData> CreatePaymentRequestAsync(int invoiceId, string userId);
        Task<bool> ProcessWompiEventAsync(WompiEventRequest request, string? eventChecksumHeader);
        Task<PaymentStatusDto?> GetPaymentStatusAsync(string reference, string userId);
    }

    public interface ILegacyPayUPaymentService
    {
        Task<bool> ProcessPaymentConfirmationAsync(PayUConfirmationData confirmationData);
    }

    public class PayUConfirmationData
    {
        public string MerchantId { get; set; }
        public string ReferenceCode { get; set; }
        public decimal Amount { get; set; }
        public string Currency { get; set; }
        public int State { get; set; } // 4 = Approved, 6 = Declined, 5 = Expired
        public string Signature { get; set; }
        public string TransactionId { get; set; }
        public string ResponseMessage { get; set; }
    }
}
