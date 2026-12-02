namespace Pos.tenant.Domain.Constants
{
    // What the checkout endpoint tells the frontend to do next.
    public static class PaymobCheckoutStatuses
    {
        // Open CheckoutUrl.
        public const string Ready = "Ready";

        // Another click is creating the page right now: ask again in RetryAfterSeconds.
        public const string Processing = "Processing";

        // The old page may still be paid: ask again in RetryAfterSeconds.
        public const string PaymentPending = "PaymentPending";
    }
}
