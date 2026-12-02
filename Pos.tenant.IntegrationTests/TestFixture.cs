using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pos.tenant.Application.Features.SubscriptionPayments.Commands.CheckoutCommand;
using Pos.tenant.Application.Interfaces.Payment;
using Pos.tenant.Application.Interfaces.Repositories;
using Pos.tenant.Application.Interfaces.Services;
using Pos.tenant.Infrastructure.Persistence.Contexts;
using Pos.tenant.Infrastructure.Persistence.Repositories;
using Pos.tenant.Infrastructure.Persistence.UnitOfWorks;
using Pos.tenant.Infrastructure.Shared.Services;
using Pos.tenant.IntegrationTests.Fakes;
using System;
using System.Collections.Generic;
using System.Text;

namespace Pos.tenant.IntegrationTests
{
    public class TestFixture
    {
        public ServiceProvider ServiceProvider { get; }
        public ApplicationDbContext DbContext { get; }
        public IMediator Mediator { get; }
        public FakeCurrentUserService CurrentUser { get; } = new();
        public FakePaymobPaymentService Paymob { get; } = new();

        public TestFixture(bool useRealActivationService = false, Action<DbContextOptionsBuilder>? configureDatabase = null)
        {
            var services = new ServiceCollection();
            services.AddSingleton<ICurrentUserService>(CurrentUser);

            services.AddLogging(builder =>
            {
                builder.AddConsole();
                builder.SetMinimumLevel(LogLevel.Warning);
            });

            // One database name per fixture, so every scope (e.g. a worker's
            // fresh scope) sees the same in-memory data.
            var databaseName = $"TenantBillingTestDb_{Guid.NewGuid()}";

            services.AddDbContext<ApplicationDbContext>(options =>
            {
                if (configureDatabase != null)
                    configureDatabase(options);   // e.g. a real SQL Server test database
                else
                    options.UseInMemoryDatabase(databaseName);
            });

            /*
                Register MediatR handlers manually from Application assembly.
                Any handler class from your Application project can be used here.
            */
            services.AddMediatR(cfg =>
            {
                cfg.RegisterServicesFromAssembly(
                    typeof(StartPaymobCheckoutCommandHandler).Assembly);
            });

            /*
                Register repositories.
                Adjust names if your concrete repository classes are different.
            */
            services.AddScoped<ISubscriptionInvoiceRepositoryAsync, SubscriptionInvoiceRepositoryAsync>();
            services.AddScoped<ISubscriptionPaymentRepositoryAsync, SubscriptionPaymentRepositoryAsync>();
            services.AddScoped<ITenantRepositoryAsync, TenantRepositoryAsync>();
            services.AddScoped<ITenantSubscriptionRepositoryAsync, TenantSubscriptionRepositoryAsync>();
            services.AddScoped<ITenantStatusHistoryRepositoryAsync, TenantStatusHistoryRepositoryAsync>();
            services.AddScoped<IPaymobWebhookVerifier, FakePaymobWebhookVerifier>();

            services.AddScoped<IUnitOfWork, UnitOfWork>();

            /*
                Fake external services.
            */
            services.AddSingleton<IPaymobPaymentService>(Paymob);
            if (useRealActivationService)
                services.AddScoped<ITenantSubscriptionActivationService, TenantSubscriptionActivationService>();
            else
                services.AddScoped<ITenantSubscriptionActivationService, FakeTenantSubscriptionActivationService>();

            ServiceProvider = services.BuildServiceProvider();

            DbContext = ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Mediator = ServiceProvider.GetRequiredService<IMediator>();

            DbContext.Database.EnsureCreated();
        }
    }
}
