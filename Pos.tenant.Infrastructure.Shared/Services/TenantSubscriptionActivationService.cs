using Pos.tenant.Application.Interfaces.Repositories;
using Pos.tenant.Application.Interfaces.Services;
using Pos.tenant.Application.Wrappers;
using Pos.tenant.Domain.Constants;
using Pos.tenant.Domain.Models;


namespace Pos.tenant.Infrastructure.Shared.Services
{
    public class TenantSubscriptionActivationService : ITenantSubscriptionActivationService
    {
        private readonly ITenantRepositoryAsync _tenantRepository;
        private readonly ITenantSubscriptionRepositoryAsync _tenantSubscriptionRepository;
        private readonly ITenantStatusHistoryRepositoryAsync _tenantStatusHistoryRepository;
        private readonly ISubscriptionInvoiceRepositoryAsync _invoiceRepository;

        public TenantSubscriptionActivationService(
            ITenantRepositoryAsync tenantRepository,
            ITenantSubscriptionRepositoryAsync tenantSubscriptionRepository,
            ITenantStatusHistoryRepositoryAsync tenantStatusHistoryRepository,
            ISubscriptionInvoiceRepositoryAsync invoiceRepository)
        {
            _tenantRepository = tenantRepository;
            _tenantSubscriptionRepository = tenantSubscriptionRepository;
            _tenantStatusHistoryRepository = tenantStatusHistoryRepository;
            _invoiceRepository = invoiceRepository;
        }

        public async Task<Result<Guid>> ActivateAfterInvoicePaidAsync(
            Guid invoiceId,
            CancellationToken cancellationToken = default)
        {
            // 1. Load a tracked, current copy of the invoice.
            var invoice = await _invoiceRepository.GetByIdAsync(invoiceId);

            if (invoice == null)
                return Result<Guid>.Failure("Invoice not found for activation.");

            // 2. Already applied: a retry must not change any dates.
            if (invoice.SubscriptionAppliedAt.HasValue)
                return Result<Guid>.Success(invoice.TenantSubscriptionId);

            if (invoice.Status != InvoiceStatuses.Paid)
                return Result<Guid>.Failure("Invoice must be paid before activating subscription.");

            if (!invoice.PaidAt.HasValue)
                return Result<Guid>.Failure("The paid invoice must have a payment date.");

            // 3. Load the subscription and tenant, and make sure they belong together.
            var subscription = await _tenantSubscriptionRepository.GetByIdAsync(
                invoice.TenantSubscriptionId);

            if (subscription == null)
                return Result<Guid>.Failure("Subscription not found for paid invoice.");

            if (subscription.TenantId != invoice.TenantId)
                return Result<Guid>.Failure("The invoice subscription belongs to a different tenant.");

            if (subscription.Status == TenantSubscriptionStatuses.Cancelled)
                return Result<Guid>.Failure("Cannot activate a cancelled subscription.");

            var tenant = await _tenantRepository.GetByIdAsync(invoice.TenantId);

            if (tenant == null)
                return Result<Guid>.Failure("Tenant not found for paid invoice.");

            if (tenant.Status == TenantStatuses.Cancelled)
                return Result<Guid>.Failure("Cannot activate a cancelled tenant.");

            // 4. The purchased period.
            //    Early renewal: starts at the renewal boundary (DueDate).
            //    Late renewal or first payment: starts when it was paid.
            var periodStart = invoice.PaidAt.Value > invoice.DueDate
                ? invoice.PaidAt.Value
                : invoice.DueDate;

            var periodEnd = periodStart.AddMonths(1);

            var now = DateTime.UtcNow;

            invoice.PeriodStart = periodStart;
            invoice.PeriodEnd = periodEnd;
            invoice.UpdatedAt = now;

            // 5. Extend or start the access window, then mark the invoice applied.
            //    Both are saved by the caller's single SaveChangesAsync.
            subscription.ApplyPaidPeriod(periodStart, periodEnd);
            subscription.UpdatedAt = now;

            invoice.MarkSubscriptionApplied(now);

            // 6. Reactivate only a new tenant or one suspended because it expired.
            //    (Suspend() is only called by the expiry service today.)
            if (tenant.Status == TenantStatuses.Pending ||
                tenant.Status == TenantStatuses.Suspended)
            {
                var oldTenantStatus = tenant.Status;

                tenant.Activate();
                tenant.UpdatedAt = now;

                await _tenantStatusHistoryRepository.AddAsync(new TenantStatusHistory
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenant.Id,
                    OldStatus = oldTenantStatus,
                    NewStatus = TenantStatuses.Active,
                    Reason = $"Tenant activated after paid invoice {invoice.InvoiceNumber}.",
                    ChangedAt = now
                });
            }

            return Result<Guid>.Success(subscription.Id);
        }
    }
}
