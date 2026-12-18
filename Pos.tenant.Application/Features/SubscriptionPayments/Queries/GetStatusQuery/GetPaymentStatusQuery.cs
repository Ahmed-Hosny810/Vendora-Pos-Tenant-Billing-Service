using MediatR;
using Pos.tenant.Application.Features.SubscriptionPayments.DTOS;
using Pos.tenant.Application.Interfaces.Repositories;
using Pos.tenant.Application.Interfaces.Services;

namespace Pos.tenant.Application.Features.SubscriptionPayments.Queries.GetStatusQuery;

public class GetPaymentStatusQuery : IRequest<PaymentStatusDto>
{
    /// <summary>The invoice to look at. Leave empty for the newest invoice of the business.</summary>
    public Guid? InvoiceId { get; set; }
}

public class GetPaymentStatusQueryHandler : IRequestHandler<GetPaymentStatusQuery, PaymentStatusDto>
{
    private readonly ISubscriptionPaymentRepositoryAsync _repository;
    private readonly ICurrentUserService _currentUser;

    public GetPaymentStatusQueryHandler(
        ISubscriptionPaymentRepositoryAsync repository,
        ICurrentUserService currentUser)
    {
        _repository = repository;
        _currentUser = currentUser;
    }

    public async Task<PaymentStatusDto> Handle(
        GetPaymentStatusQuery request, CancellationToken cancellationToken)
    {
        var tenantId = _currentUser.TenantId;
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
            throw new UnauthorizedAccessException("A valid tenant is required.");

        var status = await _repository.GetStatusAsync(tenantId.Value, request.InvoiceId, cancellationToken);
        if (status == null)
            throw new KeyNotFoundException("Tenant was not found.");

        // A specific invoice was asked for but it is not this business's.
        if (request.InvoiceId.HasValue && status.InvoiceId == null)
            throw new KeyNotFoundException("Subscription invoice was not found.");

        return status;
    }
}
