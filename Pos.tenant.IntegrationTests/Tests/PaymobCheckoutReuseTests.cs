using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Pos.tenant.Application.Features.SubscriptionPayments.Commands.CheckoutCommand;
using Pos.tenant.Application.Features.SubscriptionPayments.DTOS;
using Pos.tenant.Application.Wrappers;
using Pos.tenant.Domain.Constants;
using Pos.tenant.Domain.Models;

namespace Pos.tenant.IntegrationTests.Tests;

// EF InMemory doesn't enforce unique indexes: "two clicks at the same moment"
// is tested in PaymobCheckoutConcurrencySqlServerTests.
public class PaymobCheckoutReuseTests
{
    private readonly TestFixture _fixture = new();

    [Fact]
    public async Task SameKey_ReturnsTheSameLink()
    {
        var invoice = await SeedInvoiceAsync();

        var first = await CheckoutAsync(invoice.Id, "key-1");
        var second = await CheckoutAsync(invoice.Id, "key-1");

        second.Value!.CheckoutStatus.Should().Be(PaymobCheckoutStatuses.Ready);
        second.Value.PaymentId.Should().Be(first.Value!.PaymentId);
        second.Value.CheckoutUrl.Should().Be(first.Value.CheckoutUrl);
        _fixture.Paymob.CreateRequests.Should().HaveCount(1);
    }

    [Fact]
    public async Task NewKey_SameInvoice_ReturnsTheSameLink_AndKeepsTheFirstKey()
    {
        var invoice = await SeedInvoiceAsync();

        var first = await CheckoutAsync(invoice.Id, "tab-1");
        var second = await CheckoutAsync(invoice.Id, "tab-2");

        second.Value!.PaymentId.Should().Be(first.Value!.PaymentId);
        _fixture.Paymob.CreateRequests.Should().HaveCount(1);

        var payment = await _fixture.DbContext.SubscriptionPayments.SingleAsync(p => p.InvoiceId == invoice.Id);
        payment.IdempotencyKey.Should().Be("tab-1");
    }

    [Fact]
    public async Task Reopening_DoesNotExtendTheExpiry()
    {
        var invoice = await SeedInvoiceAsync();

        var first = await CheckoutAsync(invoice.Id, "key-1");
        await Task.Delay(20);
        var second = await CheckoutAsync(invoice.Id, "key-2");

        first.Value!.CheckoutExpiresAt.Should().NotBeNull();
        second.Value!.CheckoutExpiresAt.Should().Be(first.Value.CheckoutExpiresAt);
        _fixture.Paymob.CreateRequests.Single().ExpirationSeconds.Should().Be(1800);
    }

    [Theory]
    [InlineData(InvoiceStatuses.Paid)]
    [InlineData(InvoiceStatuses.Cancelled)]
    public async Task PaidOrCancelledInvoice_NeverReturnsTheOldLink(string status)
    {
        var invoice = await SeedInvoiceAsync();
        await CheckoutAsync(invoice.Id, "key-1");

        var tracked = await _fixture.DbContext.SubscriptionInvoices.SingleAsync(i => i.Id == invoice.Id);
        tracked.Status = status;
        await _fixture.DbContext.SaveChangesAsync();

        var result = await CheckoutAsync(invoice.Id, "key-1");

        result.IsFailure.Should().BeTrue();
        result.Value.Should().BeNull();
    }

    [Fact]
    public async Task AnotherTenant_CannotReachTheInvoice()
    {
        var invoice = await SeedInvoiceAsync();
        await CheckoutAsync(invoice.Id, "key-1");

        _fixture.CurrentUser.TenantId = Guid.NewGuid();
        var result = await CheckoutAsync(invoice.Id, "key-1");

        result.IsFailure.Should().BeTrue();
        result.Errors.Should().Contain("Subscription invoice not found.");
    }

    [Fact]
    public async Task JustExpiredPage_Waits_InsteadOfMakingANewOne()
    {
        var invoice = await SeedInvoiceAsync();
        var first = await CheckoutAsync(invoice.Id, "key-1");
        await SetExpiryAsync(first.Value!.PaymentId, DateTime.UtcNow.AddMinutes(-1));

        var second = await CheckoutAsync(invoice.Id, "key-2");

        second.Value!.CheckoutStatus.Should().Be(PaymobCheckoutStatuses.PaymentPending);
        second.Value.CheckoutUrl.Should().BeNull();
        second.Value.RetryAfterSeconds.Should().BeGreaterThan(0);
        (await PaymentCountAsync(invoice.Id)).Should().Be(1);
    }

    [Fact]
    public async Task LongExpiredPage_IsClosed_AndANewOneIsMade()
    {
        var invoice = await SeedInvoiceAsync();
        var first = await CheckoutAsync(invoice.Id, "key-1");
        await SetExpiryAsync(first.Value!.PaymentId, DateTime.UtcNow.AddMinutes(-30));

        var second = await CheckoutAsync(invoice.Id, "key-2");

        second.Value!.CheckoutStatus.Should().Be(PaymobCheckoutStatuses.Ready);
        second.Value.PaymentId.Should().NotBe(first.Value.PaymentId);

        var old = await _fixture.DbContext.SubscriptionPayments.SingleAsync(p => p.Id == first.Value.PaymentId);
        old.Status.Should().Be(PaymentStatuses.Pending); // an expired page is not a failed payment
        old.CheckoutClosedAt.Should().NotBeNull();

        // Retrying the old request now asks for a new key.
        var replay = await CheckoutAsync(invoice.Id, "key-1");
        replay.IsFailure.Should().BeTrue();
        replay.Errors.Should().Contain(e => e.Contains("expired"));
    }

    [Fact]
    public async Task PaymentInProgress_IsNotReplaced()
    {
        var invoice = await SeedInvoiceAsync();
        var first = await CheckoutAsync(invoice.Id, "key-1");

        var payment = await _fixture.DbContext.SubscriptionPayments.SingleAsync(p => p.Id == first.Value!.PaymentId);
        payment.ProviderStatus = "pending"; // what a "pending" webhook saves
        await _fixture.DbContext.SaveChangesAsync();

        var second = await CheckoutAsync(invoice.Id, "key-2");

        second.Value!.CheckoutStatus.Should().Be(PaymobCheckoutStatuses.PaymentPending);
        (await PaymentCountAsync(invoice.Id)).Should().Be(1);
    }

    [Fact]
    public async Task PaymobError_FailsTheAttempt_AndTheNextClickMakesANewPage()
    {
        var invoice = await SeedInvoiceAsync();
        _fixture.Paymob.FailNextCreate = true;

        var failed = await CheckoutAsync(invoice.Id, "key-1");
        var next = await CheckoutAsync(invoice.Id, "key-2");

        failed.IsFailure.Should().BeTrue();
        next.Value!.CheckoutStatus.Should().Be(PaymobCheckoutStatuses.Ready);
        (await PaymentCountAsync(invoice.Id)).Should().Be(2);
    }

    [Fact]
    public async Task PageBeingCreated_AnswersProcessing_ThenIsReplacedIfStuck()
    {
        // A crash between "save the row" and "save the link" leaves a row with no link.
        var invoice = await SeedInvoiceAsync();
        var stuck = new SubscriptionPayment
        {
            Id = Guid.NewGuid(),
            TenantId = invoice.TenantId,
            InvoiceId = invoice.Id,
            Amount = invoice.Total,
            Method = PaymentMethods.OnlineCard,
            Provider = PaymentProviders.Paymob,
            Status = PaymentStatuses.Pending
        };
        _fixture.DbContext.SubscriptionPayments.Add(stuck);
        await _fixture.DbContext.SaveChangesAsync();

        var whileFresh = await CheckoutAsync(invoice.Id, "key-1");
        whileFresh.Value!.CheckoutStatus.Should().Be(PaymobCheckoutStatuses.Processing);

        // CreatedAt is stamped on insert, so age the row afterwards.
        stuck.CreatedAt = DateTime.UtcNow.AddMinutes(-5);
        await _fixture.DbContext.SaveChangesAsync();

        var afterStale = await CheckoutAsync(invoice.Id, "key-2");

        afterStale.Value!.CheckoutStatus.Should().Be(PaymobCheckoutStatuses.Ready);
        afterStale.Value.PaymentId.Should().NotBe(stuck.Id);
        stuck.Status.Should().Be(PaymentStatuses.Failed);
    }

    // ---------- helpers

    private Task<Result<PaymobCheckoutDto>> CheckoutAsync(Guid invoiceId, string key) =>
        _fixture.Mediator.Send(new StartPaymobCheckoutCommand { InvoiceId = invoiceId, IdempotencyKey = key });

    private async Task<SubscriptionInvoice> SeedInvoiceAsync()
    {
        var tenant = TestDataFactory.CreateTenant();
        var subscription = TestDataFactory.CreateSubscription(tenant.Id);
        var invoice = TestDataFactory.CreateInvoice(tenant.Id);
        invoice.TenantSubscriptionId = subscription.Id;

        _fixture.DbContext.AddRange(tenant, subscription, invoice);
        await _fixture.DbContext.SaveChangesAsync();

        _fixture.CurrentUser.TenantId = tenant.Id;
        return invoice;
    }

    private async Task SetExpiryAsync(Guid paymentId, DateTime expiresAt)
    {
        var payment = await _fixture.DbContext.SubscriptionPayments.SingleAsync(p => p.Id == paymentId);
        payment.CheckoutExpiresAt = expiresAt;
        await _fixture.DbContext.SaveChangesAsync();
    }

    private Task<int> PaymentCountAsync(Guid invoiceId) =>
        _fixture.DbContext.SubscriptionPayments.CountAsync(p => p.InvoiceId == invoiceId);
}
