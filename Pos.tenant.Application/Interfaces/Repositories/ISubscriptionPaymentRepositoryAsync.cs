using Pos.tenant.Domain.Models;
using System;
using System.Collections.Generic;
using System.Text;
using Pos.tenant.Application.Features.SubscriptionPayments.Queries.GetAllQuery;
using Pos.tenant.Application.Wrappers;

namespace Pos.tenant.Application.Interfaces.Repositories
{
    public interface ISubscriptionPaymentRepositoryAsync:IGenericRepositoryAsync<SubscriptionPayment,Guid>
    {
        Task<SubscriptionPayment?> GetByTenantAndIdAsync(Guid tenantId, Guid paymentId, CancellationToken cancellationToken);

        Task<PagedResponse<IEnumerable<SubscriptionPayment>>> GetPaymentsPagedResponseAsync(
            Guid tenantId, SubscriptionPaymentFilter? filter, SubscriptionPaymentOrderKey orderKey,
            bool orderDescending, int pageNumber, int pageSize, CancellationToken cancellationToken);

        Task<SubscriptionPayment?> GetByIdempotencyKeyAsync(
            Guid tenantId,
            string idempotencyKey,
            CancellationToken cancellationToken = default);

        Task<SubscriptionPayment?> GetByIdWithInvoiceAsync(
             Guid paymentId,
             CancellationToken cancellationToken = default);

        Task<SubscriptionPayment?> GetByProviderPaymentReferenceWithInvoiceAsync(
             string providerPaymentReference,
             CancellationToken cancellationToken = default);

        // The invoice's open Paymob page (Pending and not closed), or null. Tracked.
        Task<SubscriptionPayment?> GetOpenPaymobCheckoutAsync(
             Guid tenantId,
             Guid invoiceId,
             CancellationToken cancellationToken = default);

        /// <summary>
        /// The invoice's, newest payment's and business's status in a few small indexed reads,
        /// for a screen that asks every few seconds. With no invoice id it looks at the newest
        /// invoice. Returns null when the tenant does not exist.
        /// </summary>
        Task<Pos.tenant.Application.Features.SubscriptionPayments.DTOS.PaymentStatusDto?> GetStatusAsync(
             Guid tenantId,
             Guid? invoiceId,
             CancellationToken cancellationToken = default);

    }
}
