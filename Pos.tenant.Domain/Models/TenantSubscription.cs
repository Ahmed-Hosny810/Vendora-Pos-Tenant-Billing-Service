using Pos.tenant.Domain.Common;
using Pos.tenant.Domain.Constants;


namespace Pos.tenant.Domain.Models
{
    public partial class TenantSubscription : BaseEntity
    {
        public Guid TenantId { get; set; }
        public Guid PlanId { get; set; }

        public string Status { get; set; } = TenantSubscriptionStatuses.Pending;

        public DateTime? CurrentPeriodStart { get; set; }
        public DateTime? CurrentPeriodEnd { get; set; }
        public DateTime? GracePeriodEndsAt { get; set; }
        public byte[] RowVersion { get; set; } = Array.Empty<byte>();
        public Tenant Tenant { get; set; } = null!;
        public SubscriptionPlan Plan { get; set; } = null!;

        public ICollection<SubscriptionInvoice> SubscriptionInvoices { get; set; } = new HashSet<SubscriptionInvoice>();

        public void ChangePlan(Guid newPlanId)
        {
            PlanId = newPlanId;
        }

        /// <summary>
        /// Applies a paid billing period to the subscription's access window.
        /// CurrentPeriodStart/End describe continuous access, not one billing cycle
        /// (the invoice keeps the billing cycle).
        /// </summary>
        public void ApplyPaidPeriod(DateTime periodStart, DateTime periodEnd)
        {
            // An early renewal starts at (or before) the current end: keep the
            // access start and only push the end forward, so access never pauses.
            var continuesCurrentAccess =
                CurrentPeriodStart.HasValue &&
                CurrentPeriodEnd.HasValue &&
                periodStart <= CurrentPeriodEnd.Value;

            if (continuesCurrentAccess)
            {
                // Never move the end backwards.
                if (periodEnd > CurrentPeriodEnd!.Value)
                    CurrentPeriodEnd = periodEnd;
            }
            else
            {
                // First payment, or a late renewal after a gap: a new access window.
                CurrentPeriodStart = periodStart;
                CurrentPeriodEnd = periodEnd;
            }

            Status = TenantSubscriptionStatuses.Active;
            GracePeriodEndsAt = null;
        }

        public void MarkPastDue(DateTime gracePeriodEndsAt)
        {
            Status = TenantSubscriptionStatuses.PastDue;
            GracePeriodEndsAt = gracePeriodEndsAt;
        }

        public void Expire()
        {
            Status = TenantSubscriptionStatuses.Expired;
        }

        public void Cancel()
        {
            Status = TenantSubscriptionStatuses.Cancelled;
        }
    }
}
