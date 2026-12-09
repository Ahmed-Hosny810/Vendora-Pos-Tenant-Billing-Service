namespace Pos.tenant.Application.Interfaces.Services
{
    /// <summary>
    /// Tells the owner's open browser that one of the business's payments changed, so a page that
    /// is waiting for the result can refresh. Best effort: implementations never throw, because a
    /// missed message only delays the page, which can always read the current state over REST.
    /// </summary>
    public interface IPaymentUpdateNotifier
    {
        Task NotifyAsync(
            Guid tenantId,
            Guid invoiceId,
            string paymentStatus,
            CancellationToken cancellationToken = default);
    }
}
