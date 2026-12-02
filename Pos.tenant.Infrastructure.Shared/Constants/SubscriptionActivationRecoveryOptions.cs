namespace Pos.tenant.Infrastructure.Shared.Constants
{
    public class SubscriptionActivationRecoveryOptions
    {
        public int PollingIntervalSeconds { get; set; } = 60;
        public int BatchSize { get; set; } = 50;

        // After this many failed attempts an invoice is left for manual review.
        // To retry it after fixing the cause, set its ActivationAttempts back to 0.
        public int MaxAttempts { get; set; } = 5;
    }
}
