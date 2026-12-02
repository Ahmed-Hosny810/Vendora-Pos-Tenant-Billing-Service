using System.Security.Claims;
using AutoMapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using OpenIddict.Abstractions;
using Pos.tenant.Application.Features.SubscriptionPlans.DTOs;
using Pos.tenant.Application.Features.SubscriptionPlans.Queries.GetByCodeQuery;
using Pos.tenant.Application.Features.SubscriptionPlans.Queries.GetByIdQuery;
using Pos.tenant.Domain.Models;
using Pos.tenant.Infrastructure.Persistence.Repositories;
using Pos.tenant.WebApi.Extensions;

namespace Pos.tenant.IntegrationTests.Tests;

public class PlatformAdminAuthorizationTests
{
    // Literal values intentionally match claims issued by Identity, independently of our constants.
    [Theory]
    [InlineData("Platform", "SuperAdmin", true, true)]
    [InlineData("Platform", "Admin", true, true)]
    [InlineData("Tenant", "Admin", true, false)]
    [InlineData("Tenant", "SuperAdmin", true, false)]
    [InlineData("Tenant", "TenantOwner", true, false)]
    [InlineData("PendingTenant", "Admin", true, false)]
    [InlineData("Platform", "TenantAdmin", true, false)]
    [InlineData("Platform", null, true, false)]
    [InlineData(null, "Admin", true, false)]
    [InlineData("Platform", "Admin", false, false)]
    public async Task PlatformAdminsPolicy_RequiresAuthenticatedPlatformAdministrator(
        string? userType, string? role, bool authenticated, bool allowed)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["Services:Identity:Issuer"] = "https://identity.example.test/"
            }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthenticationServices(configuration);
        await using var provider = services.BuildServiceProvider();
        var identity = new ClaimsIdentity(authenticated ? "Test" : null,
            OpenIddictConstants.Claims.Name, OpenIddictConstants.Claims.Role);
        if (userType != null) identity.AddClaim(new Claim("user_type", userType));
        if (role != null) identity.AddClaim(new Claim(OpenIddictConstants.Claims.Role, role));

        var authorization = provider.GetRequiredService<IAuthorizationService>();
        var result = await authorization.AuthorizeAsync(new ClaimsPrincipal(identity), null, "PlatformAdmins");

        Assert.Equal(allowed, result.Succeeded);
    }

    [Theory]
    [InlineData("Platform", "SuperAdmin", true)]
    [InlineData("Platform", "Admin", true)]
    [InlineData("Tenant", "Admin", false)]
    [InlineData("Tenant", "SuperAdmin", false)]
    [InlineData("Tenant", "TenantOwner", false)]
    [InlineData("PendingTenant", "Admin", false)]
    [InlineData("Platform", "TenantAdmin", false)]
    [InlineData("Platform", null, false)]
    [InlineData(null, "Admin", false)]
    [InlineData(null, null, false)]
    public async Task PlanDetails_RestrictInactivePlans_AndKeepActivePlansPublic(
        string? userType, string? role, bool canViewInactive)
    {
        var fixture = new TestFixture();
        await using var provider = fixture.ServiceProvider;
        fixture.CurrentUser.UserType = userType;
        fixture.CurrentUser.Roles = role == null ? Array.Empty<string>() : new[] { role };
        var repository = new SubscriptionPlanRepositoryAsync(fixture.DbContext);
        var mapper = new Mock<IMapper>();
        mapper.Setup(x => x.Map<SubscriptionPlanDto>(It.IsAny<object>()))
            .Returns((object source) => new SubscriptionPlanDto
            {
                Id = ((SubscriptionPlan)source).Id,
                Code = ((SubscriptionPlan)source).Code
            });
        var byId = new GetSubscriptionPlanByIdQueryHandler(repository, mapper.Object, fixture.CurrentUser);
        var byCode = new GetPlanByCodeQueryHandler(repository, mapper.Object, fixture.CurrentUser);

        foreach (var active in new[] { false, true })
        {
            var plan = new SubscriptionPlan
            {
                Id = Guid.NewGuid(), Code = active ? "ACTIVE" : "INACTIVE",
                NameEn = "Test plan", NameAr = "Test plan", IsActive = active
            };
            fixture.DbContext.SubscriptionPlans.Add(plan);
            await fixture.DbContext.SaveChangesAsync();

            var idResult = await byId.Handle(new GetSubscriptionPlanByIdQuery { Id = plan.Id }, default);
            var codeResult = await byCode.Handle(new GetPlanByCodeQuery { Code = plan.Code }, default);

            Assert.Equal(active || canViewInactive, idResult != null);
            Assert.Equal(active || canViewInactive, codeResult != null);
            if (active || canViewInactive)
            {
                Assert.Equal(plan.Id, idResult!.Id);
                Assert.Equal(plan.Id, codeResult!.Id);
            }
        }
    }
}
