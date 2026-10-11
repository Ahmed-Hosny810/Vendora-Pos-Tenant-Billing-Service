using MediatR;
using Pos.tenant.Application.Features.Tenants.DTOS;
using Pos.tenant.Application.Interfaces.Repositories;
using Pos.tenant.Application.Wrappers;
using Pos.tenant.Domain.Constants;


namespace Pos.tenant.Application.Features.Tenants.Queries.GetSubscriptionAccessQuery
{
    public class GetTenantSubscriptionAccessQuery : IRequest<Result<TenantSubscriptionAccessDto>>
    {
        public Guid TenantId { get; set; }
    }

    public class GetTenantSubscriptionAccessQueryHandler: IRequestHandler<GetTenantSubscriptionAccessQuery,Result<TenantSubscriptionAccessDto>>
    {
        private readonly ITenantRepositoryAsync _tenantRepository;
        private readonly ITenantSubscriptionRepositoryAsync _subscriptionRepository;

        public GetTenantSubscriptionAccessQueryHandler(
            ITenantRepositoryAsync tenantRepository,
            ITenantSubscriptionRepositoryAsync subscriptionRepository)
        {
            _tenantRepository = tenantRepository;
            _subscriptionRepository = subscriptionRepository;
        }

        public async Task<Result<TenantSubscriptionAccessDto>> Handle(
            GetTenantSubscriptionAccessQuery request,
            CancellationToken cancellationToken)
        {
            // 1. Load the tenant requested by the authenticated Identity service.
            var tenant = await _tenantRepository.GetByIdAsync(request.TenantId);

            if (tenant == null)
            {
                return Result<TenantSubscriptionAccessDto>.Failure(
                    "Tenant was not found.");
            }

            var now = DateTime.UtcNow;

            var access = new TenantSubscriptionAccessDto
            {
                TenantId = tenant.Id,
                CheckedAtUtc = now,
                IsAllowed = false
            };

            // 2. A suspended, cancelled or pending tenant has no business access.
            if (tenant.Status != TenantStatuses.Active)
            {
                access.DenialReason = "Tenant is not active.";

                return Result<TenantSubscriptionAccessDto>.Success(access);
            }

            // 3. Require an active subscription whose period includes now.
            var subscription =
                await _subscriptionRepository.GetActiveSubscriptionByTenantIdAsync(
                    tenant.Id,
                    now,
                    cancellationToken);

            if (subscription == null)
            {
                access.DenialReason =
                    "No active subscription with a valid period was found.";

                return Result<TenantSubscriptionAccessDto>.Success(access);
            }

            // 4. Return the access decision and its subscription deadline.
            access.IsAllowed = true;
            access.SubscriptionEndsAt = subscription.CurrentPeriodEnd;

            return Result<TenantSubscriptionAccessDto>.Success(access);
        }
    }
}
