using FluentAssertions;
using Pos.tenant.Application.Features.SubscriptionPayments.Queries.GetStatusQuery;
using Pos.tenant.Domain.Constants;
using Pos.tenant.Domain.Models;

namespace Pos.tenant.IntegrationTests.Tests
{
    public class PaymentStatusTests
    {
        private readonly TestFixture _fixture = new();

        [Fact]
        public async Task Status_WhenInvoiceUnpaidAndNoAttempt_ShouldBeUnpaidWithoutPayment()
        {
            var tenant = await AddTenantAsync();
            var invoice = await AddInvoiceAsync(tenant.Id);

            var status = await _fixture.Mediator.Send(new GetPaymentStatusQuery());

            status.InvoiceId.Should().Be(invoice.Id);
            status.InvoiceStatus.Should().Be(InvoiceStatuses.Unpaid);
            status.PaymentStatus.Should().BeNull();
            status.TenantStatus.Should().Be(TenantStatuses.Pending);
        }

        [Fact]
        public async Task Status_ShouldReportTheNewestPaymentAttempt()
        {
            var tenant = await AddTenantAsync();
            var invoice = await AddInvoiceAsync(tenant.Id);
            await AddPaymentAsync(tenant.Id, invoice.Id, PaymentStatuses.Pending);
            await Task.Delay(20);
            await AddPaymentAsync(tenant.Id, invoice.Id, PaymentStatuses.Failed);

            var status = await _fixture.Mediator.Send(new GetPaymentStatusQuery { InvoiceId = invoice.Id });

            status.PaymentStatus.Should().Be(PaymentStatuses.Failed);
        }

        [Fact]
        public async Task Status_WhenInvoicePaid_ShouldNotReportPaymentAttempts()
        {
            var tenant = await AddTenantAsync();
            var invoice = await AddInvoiceAsync(tenant.Id, InvoiceStatuses.Paid);
            await AddPaymentAsync(tenant.Id, invoice.Id, PaymentStatuses.Completed);

            var status = await _fixture.Mediator.Send(new GetPaymentStatusQuery());

            status.InvoiceStatus.Should().Be(InvoiceStatuses.Paid);
            status.PaymentStatus.Should().BeNull();
        }

        [Fact]
        public async Task Status_WithoutInvoiceId_ShouldLookAtTheNewestInvoice()
        {
            var tenant = await AddTenantAsync();
            await AddInvoiceAsync(tenant.Id, InvoiceStatuses.Paid);
            await Task.Delay(20);
            var newest = await AddInvoiceAsync(tenant.Id);

            var status = await _fixture.Mediator.Send(new GetPaymentStatusQuery());

            status.InvoiceId.Should().Be(newest.Id);
            status.InvoiceStatus.Should().Be(InvoiceStatuses.Unpaid);
        }

        [Fact]
        public async Task Status_WhenBusinessHasNoInvoice_ShouldStillReturnTheTenantStatus()
        {
            await AddTenantAsync();

            var status = await _fixture.Mediator.Send(new GetPaymentStatusQuery());

            status.InvoiceId.Should().BeNull();
            status.InvoiceStatus.Should().BeNull();
            status.TenantStatus.Should().Be(TenantStatuses.Pending);
        }

        [Fact]
        public async Task Status_ForAnotherTenantsInvoice_ShouldBeNotFound()
        {
            var other = TestDataFactory.CreateTenant();
            await _fixture.DbContext.Tenants.AddAsync(other);
            var othersInvoice = await AddInvoiceAsync(other.Id);
            await AddTenantAsync(); // the signed-in business

            var act = () => _fixture.Mediator.Send(new GetPaymentStatusQuery { InvoiceId = othersInvoice.Id });

            await act.Should().ThrowAsync<KeyNotFoundException>();
        }

        private async Task<Tenant> AddTenantAsync()
        {
            var tenant = TestDataFactory.CreateTenant();
            await _fixture.DbContext.Tenants.AddAsync(tenant);
            await _fixture.DbContext.SaveChangesAsync();
            _fixture.CurrentUser.TenantId = tenant.Id;
            return tenant;
        }

        private async Task<SubscriptionInvoice> AddInvoiceAsync(Guid tenantId, string status = InvoiceStatuses.Unpaid)
        {
            var invoice = TestDataFactory.CreateInvoice(tenantId);
            invoice.Status = status;
            await _fixture.DbContext.SubscriptionInvoices.AddAsync(invoice);
            await _fixture.DbContext.SaveChangesAsync();
            return invoice;
        }

        private async Task AddPaymentAsync(Guid tenantId, Guid invoiceId, string status)
        {
            await _fixture.DbContext.SubscriptionPayments.AddAsync(new SubscriptionPayment
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                InvoiceId = invoiceId,
                Amount = 500,
                Method = PaymentMethods.OnlineCard,
                Provider = PaymentProviders.Paymob,
                Status = status,
                ProviderPaymentReference = $"ref_{Guid.NewGuid():N}",
                ProviderClientSecret = $"secret_{Guid.NewGuid():N}",
                IdempotencyKey = Guid.NewGuid().ToString()
            });
            await _fixture.DbContext.SaveChangesAsync();
        }
    }
}
