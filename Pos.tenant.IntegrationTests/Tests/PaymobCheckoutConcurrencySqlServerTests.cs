using FluentAssertions;
using MediatR;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pos.tenant.Application.Features.SubscriptionPayments.Commands.CheckoutCommand;
using Pos.tenant.Domain.Constants;
using Pos.tenant.Domain.Models;
using Pos.tenant.Infrastructure.Persistence.Contexts;

namespace Pos.tenant.IntegrationTests.Tests;

/// <summary>
/// Skipped unless TENANT_TEST_SQL_CONNECTION is set (PowerShell example):
///   $env:TENANT_TEST_SQL_CONNECTION = "Data Source=.;Integrated Security=True;Encrypt=True;Trust Server Certificate=True"
/// Each test creates its own throwaway database and drops it: dev data is never touched.
/// </summary>
public sealed class SqlServerFactAttribute : FactAttribute
{
    public const string Variable = "TENANT_TEST_SQL_CONNECTION";

    public SqlServerFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Variable)))
            Skip = $"Set {Variable} to run SQL Server tests.";
    }
}

// Proves the unique index, which EF InMemory cannot check.
public class PaymobCheckoutConcurrencySqlServerTests
{
    [SqlServerFact]
    public async Task ThreeClicksAtTheSameMoment_MakeOnlyOnePaymobPage()
    {
        var connectionString = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable(SqlServerFactAttribute.Variable))
        {
            InitialCatalog = $"TenantCheckoutTest_{Guid.NewGuid():N}"
        }.ConnectionString;

        var fixture = new TestFixture(configureDatabase: o => o.UseSqlServer(connectionString)); // runs EnsureCreated

        try
        {
            var invoice = await SeedInvoiceAsync(fixture);
            fixture.Paymob.CreateDelay = TimeSpan.FromMilliseconds(400); // keep the requests overlapping

            async Task<string> ClickAsync(string key)
            {
                await using var scope = fixture.ServiceProvider.CreateAsyncScope();
                var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
                var result = await mediator.Send(new StartPaymobCheckoutCommand { InvoiceId = invoice.Id, IdempotencyKey = key });
                return result.Value!.CheckoutStatus;
            }

            var statuses = await Task.WhenAll(ClickAsync("tab-a"), ClickAsync("tab-b"), ClickAsync("tab-c"));

            fixture.Paymob.CreateRequests.Should().HaveCount(1);
            statuses.Should().Contain(PaymobCheckoutStatuses.Ready);

            // The others were told to retry; now they get the same page.
            (await ClickAsync("tab-b")).Should().Be(PaymobCheckoutStatuses.Ready);
            fixture.Paymob.CreateRequests.Should().HaveCount(1);
        }
        finally
        {
            await fixture.DbContext.Database.EnsureDeletedAsync();
        }
    }

    private static async Task<SubscriptionInvoice> SeedInvoiceAsync(TestFixture fixture)
    {
        var plan = new SubscriptionPlan
        {
            Id = Guid.NewGuid(),
            Code = $"T{Guid.NewGuid():N}"[..20],
            NameEn = "Test plan",
            NameAr = "Test plan",
            MonthlyPrice = 500
        };

        var tenant = TestDataFactory.CreateTenant();
        var subscription = TestDataFactory.CreateSubscription(tenant.Id);
        subscription.PlanId = plan.Id;

        var invoice = TestDataFactory.CreateInvoice(tenant.Id);
        invoice.TenantSubscriptionId = subscription.Id;

        fixture.DbContext.AddRange(plan, tenant, subscription, invoice);
        await fixture.DbContext.SaveChangesAsync();
        fixture.DbContext.ChangeTracker.Clear();

        fixture.CurrentUser.TenantId = tenant.Id;
        return invoice;
    }
}
