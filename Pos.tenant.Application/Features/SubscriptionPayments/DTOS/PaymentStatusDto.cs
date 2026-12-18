namespace Pos.tenant.Application.Features.SubscriptionPayments.DTOS
{
    /// <summary>
    /// A small answer to "where is this payment now?", cheap enough to ask every few seconds.
    /// The owner's payment screen asks it until the business is active.
    /// </summary>
    public class PaymentStatusDto
    {
        /// <summary>The invoice asked about, or the newest one. Null when the business has no invoice yet.</summary>
        public Guid? InvoiceId { get; set; }

        /// <summary>Unpaid, Paid, Overdue or Cancelled. Null when there is no invoice.</summary>
        public string? InvoiceStatus { get; set; }

        /// <summary>
        /// Status of the newest payment attempt on that invoice (Pending, Completed, Failed,
        /// Refunded). Only filled while the invoice is not paid; null when there is no attempt.
        /// </summary>
        public string? PaymentStatus { get; set; }

        /// <summary>Pending, Active, Suspended or Cancelled.</summary>
        public string TenantStatus { get; set; } = null!;
    }
}
