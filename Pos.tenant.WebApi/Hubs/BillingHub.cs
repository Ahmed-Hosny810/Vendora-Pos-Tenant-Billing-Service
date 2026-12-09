using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Pos.tenant.WebApi.Hubs
{
    /// <summary>
    /// Server-to-browser channel for the business owner (connect to /hubs/billing).
    /// Each connection joins one group per tenant, taken from the token's tenant_id claim, so the
    /// client never chooses (and can never listen to) another tenant. The client sends nothing;
    /// the server only pushes <see cref="PaymentChangedEvent"/>.
    /// </summary>
    [Authorize(Policy = "TenantOwnerOnly")]
    public class BillingHub : Hub
    {
        /// <summary>The message name the browser listens for. Payload: { invoiceId, paymentStatus }.</summary>
        public const string PaymentChangedEvent = "paymentChanged";

        public static string GroupName(Guid tenantId) => $"tenant:{tenantId}";

        public override async Task OnConnectedAsync()
        {
            var value = Context.User?.FindFirst("tenant_id")?.Value;

            if (!Guid.TryParse(value, out var tenantId))
            {
                Context.Abort();
                return;
            }

            await Groups.AddToGroupAsync(Context.ConnectionId, GroupName(tenantId));
            await base.OnConnectedAsync();
        }
    }
}
