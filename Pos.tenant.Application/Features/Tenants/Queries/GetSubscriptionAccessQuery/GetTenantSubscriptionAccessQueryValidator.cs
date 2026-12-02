using FluentValidation;

namespace Pos.tenant.Application.Features.Tenants.Queries.GetSubscriptionAccessQuery
{
    public class GetTenantSubscriptionAccessQueryValidator : AbstractValidator<GetTenantSubscriptionAccessQuery>
    {
        public GetTenantSubscriptionAccessQueryValidator()
        {
            RuleFor(x => x.TenantId)
                .NotEmpty();
        }
    }
}
