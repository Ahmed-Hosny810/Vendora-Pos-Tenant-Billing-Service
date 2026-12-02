using Asp.Versioning;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Pos.tenant.Application.Features.Tenants.DTOS;
using Pos.tenant.Application.Features.Tenants.Queries.GetSubscriptionAccessQuery;
using Pos.tenant.Application.Wrappers;
using Pos.tenant.WebApi.Authentication;

namespace Pos.tenant.WebApi.Controllers.V1
{
    [ApiController]
    [ApiVersion("1.0")]
    [Route("api/v{version:apiVersion}/internal/tenants")]
    [Authorize(Policy = InternalApiKeyDefaults.Policy)]
    public class InternalTenantsController : ControllerBase
    {
        private readonly IMediator _mediator;

        public InternalTenantsController(IMediator mediator)
        {
            _mediator = mediator;
        }

        [HttpGet("{tenantId:guid}/subscription-access")]
        [ResponseCache(NoStore = true,Location = ResponseCacheLocation.None)]
        public async Task<ActionResult<Response<TenantSubscriptionAccessDto>>>GetSubscriptionAccess(Guid tenantId,CancellationToken cancellationToken)
        {
            var result = await _mediator.Send(
                new GetTenantSubscriptionAccessQuery
                {
                    TenantId = tenantId
                },
                cancellationToken);

            if (result.IsFailure)
            {
                return NotFound(
                    new Response<TenantSubscriptionAccessDto>
                    {
                        Succeeded = false,
                        Message = "Tenant subscription access could not be retrieved.",
                        Errors = result.Errors
                    });
            }

            return Ok(new Response<TenantSubscriptionAccessDto>(result.Value!));
        }
    }
}
