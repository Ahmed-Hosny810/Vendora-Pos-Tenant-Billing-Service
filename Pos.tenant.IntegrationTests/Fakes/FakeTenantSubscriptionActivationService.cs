using Pos.tenant.Application.Interfaces.Services;
using Pos.tenant.Application.Wrappers;

namespace Pos.tenant.IntegrationTests.Fakes
{
    public class FakeTenantSubscriptionActivationService : ITenantSubscriptionActivationService
    {
        public Task<Result<Guid>> ActivateAfterInvoicePaidAsync(
            Guid invoiceId,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(Result<Guid>.Success(invoiceId));
        }
    }
}
