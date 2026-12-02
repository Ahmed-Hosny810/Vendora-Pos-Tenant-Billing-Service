namespace Pos.tenant.Application.Features.SubscriptionPayments.DTOS
{
    public class PaymobCheckoutDto
    {
        public Guid PaymentId { get; set; }

        public Guid InvoiceId { get; set; }

        public string Provider { get; set; } = null!;

        // The payment attempt's status (Pending, Completed, ...).
        public string Status { get; set; } = null!;

        // What the frontend should do: Ready, Processing or PaymentPending.
        public string CheckoutStatus { get; set; } = null!;

        // Only set when CheckoutStatus is Ready.
        public string? CheckoutUrl { get; set; }

        public DateTime? CheckoutExpiresAt { get; set; }

        // For Processing / PaymentPending: ask again after this many seconds.
        public int? RetryAfterSeconds { get; set; }
    }
}
