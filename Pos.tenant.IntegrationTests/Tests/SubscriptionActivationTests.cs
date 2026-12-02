using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Pos.tenant.Application.Features.Tenants.Queries.GetSubscriptionAccessQuery;
using Pos.tenant.Application.Interfaces.Repositories;
using Pos.tenant.Application.Interfaces.Services;
using Pos.tenant.Application.Wrappers;
using Pos.tenant.Domain.Constants;
using Pos.tenant.Domain.Models;
using Pos.tenant.Infrastructure.Shared.Constants;
using Pos.tenant.Infrastructure.Shared.Workers;

namespace Pos.tenant.IntegrationTests.Tests;

/*
    Tests for the real TenantSubscriptionActivationService and the recovery worker.
    They run on EF InMemory, which does not enforce RowVersion, so concurrent
    activation is NOT covered here: it needs a real SQL Server database.
*/
public class SubscriptionActivationTests
{
    private readonly TestFixture _fixture = new(useRealActivationService: true);

    [Fact]
    public async Task FirstPayment_StartsAccessAtPaidAt_AndActivatesTenant()
    {
        var now = DateTime.UtcNow;
        var tenant = NewTenant(TenantStatuses.Pending);
        var subscription = NewSubscription(tenant.Id, TenantSubscriptionStatuses.Pending, start: null, end: null);
        var invoice = PaidInvoice(tenant.Id, subscription.Id, dueDate: now.AddMinutes(-5), paidAt: now);
        await SeedAsync(tenant, subscription, invoice);

        var result = await ActivateAndSaveAsync(invoice.Id);

        result.IsSuccess.Should().BeTrue();
        var (savedTenant, savedSubscription, savedInvoice) = await ReloadAsync(tenant, subscription, invoice);

        savedSubscription.Status.Should().Be(TenantSubscriptionStatuses.Active);
        savedSubscription.CurrentPeriodStart.Should().Be(now);
        savedSubscription.CurrentPeriodEnd.Should().Be(now.AddMonths(1));
        savedInvoice.PeriodStart.Should().Be(now);
        savedInvoice.PeriodEnd.Should().Be(now.AddMonths(1));
        savedInvoice.SubscriptionAppliedAt.Should().NotBeNull();
        savedTenant.Status.Should().Be(TenantStatuses.Active);

        var history = await _fixture.DbContext.TenantStatusHistory.Where(h => h.TenantId == tenant.Id).ToListAsync();
        history.Should().ContainSingle(h => h.OldStatus == TenantStatuses.Pending && h.NewStatus == TenantStatuses.Active);
    }

    [Fact]
    public async Task EarlyRenewal_KeepsAccessStart_ExtendsEnd_AndAccessStaysAllowed()
    {
        var now = DateTime.UtcNow;
        var accessStart = now.AddDays(-24);
        var accessEnd = now.AddDays(7);

        var tenant = NewTenant(TenantStatuses.Active);
        var plan = new SubscriptionPlan { Id = Guid.NewGuid(), Code = "TEST", NameEn = "Test plan", NameAr = "Test plan" };
        var subscription = NewSubscription(tenant.Id, TenantSubscriptionStatuses.Active, accessStart, accessEnd);
        subscription.Plan = plan;
        subscription.PlanId = plan.Id;
        var invoice = PaidInvoice(tenant.Id, subscription.Id, dueDate: accessEnd, paidAt: now);
        await SeedAsync(tenant, subscription, invoice);

        var result = await ActivateAndSaveAsync(invoice.Id);

        result.IsSuccess.Should().BeTrue();
        var (_, savedSubscription, savedInvoice) = await ReloadAsync(tenant, subscription, invoice);

        // Continuous access: Dec 1 -> Feb 1, not Jan 1 -> Feb 1.
        savedSubscription.CurrentPeriodStart.Should().Be(accessStart);
        savedSubscription.CurrentPeriodEnd.Should().Be(accessEnd.AddMonths(1));

        // The invoice keeps the purchased billing period.
        savedInvoice.PeriodStart.Should().Be(accessEnd);
        savedInvoice.PeriodEnd.Should().Be(accessEnd.AddMonths(1));

        var access = await _fixture.Mediator.Send(new GetTenantSubscriptionAccessQuery { TenantId = tenant.Id });
        access.Value!.IsAllowed.Should().BeTrue();
        access.Value.SubscriptionEndsAt.Should().Be(accessEnd.AddMonths(1));
    }

    [Fact]
    public async Task LateRenewal_AfterExpiry_StartsNewAccessAtPaidAt_AndReactivatesSuspendedTenant()
    {
        var now = DateTime.UtcNow;
        var oldEnd = now.AddDays(-10);

        var tenant = NewTenant(TenantStatuses.Suspended);
        var subscription = NewSubscription(tenant.Id, TenantSubscriptionStatuses.Expired, now.AddDays(-40), oldEnd);
        var invoice = PaidInvoice(tenant.Id, subscription.Id, dueDate: oldEnd, paidAt: now);
        await SeedAsync(tenant, subscription, invoice);

        var result = await ActivateAndSaveAsync(invoice.Id);

        result.IsSuccess.Should().BeTrue();
        var (savedTenant, savedSubscription, _) = await ReloadAsync(tenant, subscription, invoice);

        savedSubscription.Status.Should().Be(TenantSubscriptionStatuses.Active);
        savedSubscription.CurrentPeriodStart.Should().Be(now);
        savedSubscription.CurrentPeriodEnd.Should().Be(now.AddMonths(1));
        savedTenant.Status.Should().Be(TenantStatuses.Active);
    }

    [Fact]
    public async Task AlreadyAppliedInvoice_Retry_ChangesNothing_EvenAfterTheSubscriptionExpired()
    {
        var now = DateTime.UtcNow;
        var tenant = NewTenant(TenantStatuses.Pending);
        var subscription = NewSubscription(tenant.Id, TenantSubscriptionStatuses.Pending, start: null, end: null);
        var invoice = PaidInvoice(tenant.Id, subscription.Id, dueDate: now.AddMinutes(-5), paidAt: now);
        await SeedAsync(tenant, subscription, invoice);

        (await ActivateAndSaveAsync(invoice.Id)).IsSuccess.Should().BeTrue();

        // Later the subscription expires and moves on.
        var laterEnd = now.AddMonths(3);
        var tracked = await _fixture.DbContext.TenantSubscriptions.SingleAsync(s => s.Id == subscription.Id);
        tracked.Status = TenantSubscriptionStatuses.Expired;
        tracked.CurrentPeriodEnd = laterEnd;
        await _fixture.DbContext.SaveChangesAsync();
        _fixture.DbContext.ChangeTracker.Clear();

        // An old webhook retry for the same invoice.
        var retry = await ActivateAndSaveAsync(invoice.Id);

        retry.IsSuccess.Should().BeTrue();
        var (_, savedSubscription, _) = await ReloadAsync(tenant, subscription, invoice);
        savedSubscription.Status.Should().Be(TenantSubscriptionStatuses.Expired);
        savedSubscription.CurrentPeriodEnd.Should().Be(laterEnd);
    }

    [Fact]
    public void ApplyPaidPeriod_WithAnOlderPeriod_NeverMovesTheEndBackwards()
    {
        var now = DateTime.UtcNow;
        var subscription = NewSubscription(Guid.NewGuid(), TenantSubscriptionStatuses.Active, now.AddDays(-24), now.AddDays(37));

        subscription.ApplyPaidPeriod(now.AddDays(-24), now.AddDays(6));

        subscription.CurrentPeriodStart.Should().Be(now.AddDays(-24));
        subscription.CurrentPeriodEnd.Should().Be(now.AddDays(37));
    }

    [Fact]
    public async Task CancelledSubscription_IsNotActivated_AndInvoiceStaysUnapplied()
    {
        var now = DateTime.UtcNow;
        var tenant = NewTenant(TenantStatuses.Pending);
        var subscription = NewSubscription(tenant.Id, TenantSubscriptionStatuses.Cancelled, start: null, end: null);
        var invoice = PaidInvoice(tenant.Id, subscription.Id, dueDate: now.AddMinutes(-5), paidAt: now);
        await SeedAsync(tenant, subscription, invoice);

        var result = await ActivateAndSaveAsync(invoice.Id);

        result.IsFailure.Should().BeTrue();
        var (savedTenant, savedSubscription, savedInvoice) = await ReloadAsync(tenant, subscription, invoice);
        savedSubscription.Status.Should().Be(TenantSubscriptionStatuses.Cancelled);
        savedInvoice.SubscriptionAppliedAt.Should().BeNull();
        savedTenant.Status.Should().Be(TenantStatuses.Pending);
    }

    [Fact]
    public async Task CancelledTenant_IsNotReactivated()
    {
        var now = DateTime.UtcNow;
        var tenant = NewTenant(TenantStatuses.Cancelled);
        var subscription = NewSubscription(tenant.Id, TenantSubscriptionStatuses.Expired, now.AddDays(-40), now.AddDays(-10));
        var invoice = PaidInvoice(tenant.Id, subscription.Id, dueDate: now.AddDays(-10), paidAt: now);
        await SeedAsync(tenant, subscription, invoice);

        var result = await ActivateAndSaveAsync(invoice.Id);

        result.IsFailure.Should().BeTrue();
        var (savedTenant, savedSubscription, savedInvoice) = await ReloadAsync(tenant, subscription, invoice);
        savedTenant.Status.Should().Be(TenantStatuses.Cancelled);
        savedSubscription.Status.Should().Be(TenantSubscriptionStatuses.Expired);
        savedInvoice.SubscriptionAppliedAt.Should().BeNull();
    }

    [Fact]
    public async Task InvoiceWhoseSubscriptionBelongsToAnotherTenant_IsRejected()
    {
        var now = DateTime.UtcNow;
        var tenant = NewTenant(TenantStatuses.Pending);
        var otherTenant = NewTenant(TenantStatuses.Pending);
        var otherSubscription = NewSubscription(otherTenant.Id, TenantSubscriptionStatuses.Pending, start: null, end: null);
        var invoice = PaidInvoice(tenant.Id, otherSubscription.Id, dueDate: now.AddMinutes(-5), paidAt: now);
        await SeedAsync(tenant, otherTenant, otherSubscription, invoice);

        var result = await ActivateAndSaveAsync(invoice.Id);

        result.IsFailure.Should().BeTrue();
        _fixture.DbContext.ChangeTracker.Clear();
        var savedSubscription = await _fixture.DbContext.TenantSubscriptions.SingleAsync(s => s.Id == otherSubscription.Id);
        savedSubscription.Status.Should().Be(TenantSubscriptionStatuses.Pending);
    }

    [Fact]
    public async Task RecoveryWorker_AppliesPaidButUnappliedInvoices_AndParksOnesThatKeepFailing()
    {
        var now = DateTime.UtcNow;

        // A: payment was saved, then the process stopped before activation.
        var tenantA = NewTenant(TenantStatuses.Pending);
        var subscriptionA = NewSubscription(tenantA.Id, TenantSubscriptionStatuses.Pending, start: null, end: null);
        var invoiceA = PaidInvoice(tenantA.Id, subscriptionA.Id, dueDate: now.AddMinutes(-5), paidAt: now);

        // B: can never be applied (cancelled subscription).
        var tenantB = NewTenant(TenantStatuses.Pending);
        var subscriptionB = NewSubscription(tenantB.Id, TenantSubscriptionStatuses.Cancelled, start: null, end: null);
        var invoiceB = PaidInvoice(tenantB.Id, subscriptionB.Id, dueDate: now.AddMinutes(-5), paidAt: now);

        await SeedAsync(tenantA, subscriptionA, invoiceA, tenantB, subscriptionB, invoiceB);

        var worker = new SubscriptionActivationRecoveryWorker(
            _fixture.ServiceProvider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<SubscriptionActivationRecoveryWorker>.Instance,
            Options.Create(new SubscriptionActivationRecoveryOptions { BatchSize = 10, MaxAttempts = 2 }));

        await worker.ProcessPendingInvoicesAsync(CancellationToken.None);
        await worker.ProcessPendingInvoicesAsync(CancellationToken.None);
        await worker.ProcessPendingInvoicesAsync(CancellationToken.None); // B is parked now: skipped

        _fixture.DbContext.ChangeTracker.Clear();

        var savedA = await _fixture.DbContext.SubscriptionInvoices.SingleAsync(i => i.Id == invoiceA.Id);
        savedA.SubscriptionAppliedAt.Should().NotBeNull();
        savedA.ActivationAttempts.Should().Be(0);
        (await _fixture.DbContext.TenantSubscriptions.SingleAsync(s => s.Id == subscriptionA.Id))
            .Status.Should().Be(TenantSubscriptionStatuses.Active);

        var savedB = await _fixture.DbContext.SubscriptionInvoices.SingleAsync(i => i.Id == invoiceB.Id);
        savedB.SubscriptionAppliedAt.Should().BeNull();
        savedB.ActivationAttempts.Should().Be(2);

        await using var scope = _fixture.ServiceProvider.CreateAsyncScope();
        var pending = await scope.ServiceProvider
            .GetRequiredService<ISubscriptionInvoiceRepositoryAsync>()
            .GetInvoiceIdsPendingActivationAsync(maxAttempts: 2, batchSize: 10, CancellationToken.None);
        pending.Should().BeEmpty();
    }

    // ---------- helpers ----------

    private async Task<Result<Guid>> ActivateAndSaveAsync(Guid invoiceId)
    {
        await using var scope = _fixture.ServiceProvider.CreateAsyncScope();

        var service = scope.ServiceProvider.GetRequiredService<ITenantSubscriptionActivationService>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        var result = await service.ActivateAfterInvoicePaidAsync(invoiceId, CancellationToken.None);

        if (result.IsSuccess)
            await unitOfWork.SaveChangesAsync();

        return result;
    }

    private async Task SeedAsync(params object[] entities)
    {
        _fixture.DbContext.AddRange(entities);
        await _fixture.DbContext.SaveChangesAsync();
        _fixture.DbContext.ChangeTracker.Clear();
    }

    private async Task<(Tenant, TenantSubscription, SubscriptionInvoice)> ReloadAsync(
        Tenant tenant, TenantSubscription subscription, SubscriptionInvoice invoice)
    {
        _fixture.DbContext.ChangeTracker.Clear();

        return (
            await _fixture.DbContext.Tenants.SingleAsync(t => t.Id == tenant.Id),
            await _fixture.DbContext.TenantSubscriptions.SingleAsync(s => s.Id == subscription.Id),
            await _fixture.DbContext.SubscriptionInvoices.SingleAsync(i => i.Id == invoice.Id));
    }

    private static Tenant NewTenant(string status)
    {
        var tenant = TestDataFactory.CreateTenant();
        tenant.Status = status;
        return tenant;
    }

    private static TenantSubscription NewSubscription(Guid tenantId, string status, DateTime? start, DateTime? end)
    {
        var subscription = TestDataFactory.CreateSubscription(tenantId);
        subscription.Status = status;
        subscription.CurrentPeriodStart = start;
        subscription.CurrentPeriodEnd = end;
        return subscription;
    }

    private static SubscriptionInvoice PaidInvoice(Guid tenantId, Guid subscriptionId, DateTime dueDate, DateTime paidAt)
    {
        var invoice = TestDataFactory.CreateInvoice(tenantId);
        invoice.TenantSubscriptionId = subscriptionId;
        invoice.DueDate = dueDate;
        invoice.PeriodStart = dueDate;
        invoice.PeriodEnd = dueDate.AddMonths(1);
        invoice.MarkPaid(paidAt);
        return invoice;
    }
}
