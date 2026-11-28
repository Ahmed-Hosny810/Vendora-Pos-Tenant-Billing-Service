using Pos.tenant.Application.Wrappers;

namespace Pos.tenant.Application.Interfaces.Services
{
    public interface ITenantSubscriptionActivationService
    {
        /// <summary>
        /// Applies a paid invoice to its subscription and tenant.
        /// Safe to call again: an invoice that was already applied returns success
        /// without changing anything. Only stages changes; the caller saves.
        /// </summary>
        Task<Result<Guid>> ActivateAfterInvoicePaidAsync(
            Guid invoiceId,
            CancellationToken cancellationToken = default);
    }
}
