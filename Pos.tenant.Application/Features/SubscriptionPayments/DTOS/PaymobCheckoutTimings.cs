namespace Pos.tenant.Application.Features.SubscriptionPayments.DTOS
{
    // Checkout timing rules (values come from PaymobSettings).
    public class PaymobCheckoutTimings
    {
        // How long a Paymob page lives (sent to Paymob as "expiration").
        public int LifetimeSeconds { get; set; } = 1800;

        // Don't hand out a page with less time left than this.
        public int MinRemainingSeconds { get; set; } = 300;

        // After a page expires, wait this long before making a new one, so a
        // payment started just before expiry has time to send its webhook.
        public int ReplaceAfterExpirySeconds { get; set; } = 600;

        // A page with no link saved after this long was interrupted (crash): replace it.
        public int StaleCreationSeconds { get; set; } = 120;
    }
}
