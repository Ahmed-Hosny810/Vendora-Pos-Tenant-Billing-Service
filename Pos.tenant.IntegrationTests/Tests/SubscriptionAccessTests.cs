using Microsoft.EntityFrameworkCore;
using Pos.tenant.Application.Features.Tenants.Queries.GetSubscriptionAccessQuery;
using Pos.tenant.Domain.Constants;
using Pos.tenant.Domain.Models;

namespace Pos.tenant.IntegrationTests.Tests;

public class SubscriptionAccessTests
{
    [Theory]
    [InlineData(TenantStatuses.Pending)]
    [InlineData(TenantStatuses.Suspended)]
    [InlineData(TenantStatuses.Cancelled)]
    public async Task NonActiveTenant_IsDenied(string status)
    {
        var fixture = new TestFixture();
        var tenant = TestDataFactory.CreateTenant();
        tenant.Status = status;
        fixture.DbContext.Tenants.Add(tenant);
        await fixture.DbContext.SaveChangesAsync();
        var result = await fixture.Mediator.Send(new GetTenantSubscriptionAccessQuery { TenantId = tenant.Id });
        Assert.True(result.IsSuccess);
        Assert.False(result.Value!.IsAllowed);
    }

    [Theory]
    [InlineData(-2, -1, false)]
    [InlineData(1, 2, false)]
    [InlineData(-1, 1, true)]
    public async Task Access_UsesPeriodAndIgnoresNewerPendingSubscription(int startDays, int endDays, bool allowed)
    {
        var fixture = new TestFixture();
        var tenant = TestDataFactory.CreateTenant();
        tenant.Status = TenantStatuses.Active;
        var plan = new SubscriptionPlan { Id = Guid.NewGuid(), Code = "TEST", NameEn = "Test plan", NameAr = "Test plan" };
        var subscription = TestDataFactory.CreateSubscription(tenant.Id);
        subscription.Plan = plan;
        subscription.PlanId = plan.Id;
        subscription.Status = TenantSubscriptionStatuses.Active;
        subscription.CurrentPeriodStart = DateTime.UtcNow.AddDays(startDays);
        subscription.CurrentPeriodEnd = DateTime.UtcNow.AddDays(endDays);
        var pending = TestDataFactory.CreateSubscription(tenant.Id);
        pending.Plan = plan;
        pending.PlanId = plan.Id;
        pending.Status = TenantSubscriptionStatuses.Pending;
        pending.CreatedAt = DateTime.UtcNow.AddMinutes(1);
        fixture.DbContext.Tenants.Add(tenant);
        fixture.DbContext.TenantSubscriptions.AddRange(subscription, pending);
        await fixture.DbContext.SaveChangesAsync();
        var result = await fixture.Mediator.Send(new GetTenantSubscriptionAccessQuery { TenantId = tenant.Id });
        Assert.True(result.IsSuccess);
        Assert.Equal(allowed, result.Value!.IsAllowed);
    }

    [Fact]
    public async Task MissingTenant_IsNotFound()
    {
        var fixture = new TestFixture();
        var result = await fixture.Mediator.Send(new GetTenantSubscriptionAccessQuery { TenantId = Guid.NewGuid() });
        Assert.True(result.IsFailure);
    }
}
