using Microsoft.AspNetCore.SignalR;
using Pos.tenant.Application.Interfaces.Services;
using Pos.tenant.WebApi.Hubs;

namespace Pos.tenant.WebApi.Services
{
    /// <summary>
    /// Sends the payment update to the tenant's connections on this instance. With more than one
    /// instance of this service a backplane is needed so the send reaches every instance.
    /// </summary>
    public class SignalRPaymentUpdateNotifier : IPaymentUpdateNotifier
    {
        private readonly IHubContext<BillingHub> _hub;
        private readonly ILogger<SignalRPaymentUpdateNotifier> _logger;

        public SignalRPaymentUpdateNotifier(
            IHubContext<BillingHub> hub,
            ILogger<SignalRPaymentUpdateNotifier> logger)
        {
            _hub = hub;
            _logger = logger;
        }

        public async Task NotifyAsync(
            Guid tenantId,
            Guid invoiceId,
            string paymentStatus,
            CancellationToken cancellationToken = default)
        {
            try
            {
                await _hub.Clients
                    .Group(BillingHub.GroupName(tenantId))
                    .SendAsync(
                        BillingHub.PaymentChangedEvent,
                        new { invoiceId, paymentStatus },
                        cancellationToken);
            }
            catch (Exception exception)
            {
                // Never fail the webhook or the recovery worker because a browser could not be told.
                _logger.LogWarning(
                    exception,
                    "Could not send the payment update. TenantId: {TenantId}, InvoiceId: {InvoiceId}",
                    tenantId,
                    invoiceId);
            }
        }
    }
}
