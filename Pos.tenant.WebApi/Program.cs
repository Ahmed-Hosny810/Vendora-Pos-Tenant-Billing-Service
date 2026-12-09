using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using OpenIddict.Validation.AspNetCore;
using Pos.tenant.Application;
using Pos.tenant.Application.Interfaces.Services;
using Pos.tenant.Infrastructure.Persistence;
using Pos.tenant.Infrastructure.Persistence.Contexts;
using Pos.tenant.Infrastructure.Persistence.Seeders;
using Pos.tenant.Infrastructure.Shared;
using Pos.tenant.Infrastructure.Shared.Constants;
using Pos.tenant.WebApi.Extensions;
using Pos.tenant.WebApi.Hubs;
using Pos.tenant.WebApi.MiddleWares;
using Pos.tenant.WebApi.Services;
using Serilog;
using static OpenIddict.Abstractions.OpenIddictConstants;
namespace Pos.tenant.WebApi
{
    public class Program
    {
        public static async Task Main(string[] args)
        {

            var builder = WebApplication.CreateBuilder(args);

            Log.Logger = new LoggerConfiguration()
                 .WriteTo.Console()
                 .CreateBootstrapLogger();

            builder.Host.UseSerilog((context, services, configuration) =>
            {
                configuration
                    .ReadFrom.Configuration(context.Configuration)
                    .ReadFrom.Services(services)
                    .Enrich.FromLogContext();
            });

            builder.Services.AddControllers();
            builder.Services.AddHttpContextAccessor();
            builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();
            builder.Services.AddSignalR();
            builder.Services.AddSingleton<IPaymentUpdateNotifier, SignalRPaymentUpdateNotifier>();
            // AddHealthChecks
            builder.Services
                    .AddHealthChecks()
                    .AddDbContextCheck<ApplicationDbContext>(
                        name: "tenant-billing-db",
                        failureStatus: HealthStatus.Unhealthy,
                        tags: new[] { "ready", "db" });

            // API Versioning
            builder.Services.AddApiVersioningExtension();
            // AddPersistenceServices
            builder.Services.AddPersistenceServices(builder.Configuration);
            builder.Services.AddSharedInfrastructure(builder.Configuration);
            builder.Services.AddApplicationLayer();
            // Swagger (via extension)
            builder.Services.AddSwaggerExtension();

            // authentication and authorization

            builder.Services.AddAuthenticationServices(builder.Configuration);

            var app = builder.Build();

            app.UseMiddleware<ErrorHandlerMiddleware>();


            if (app.Environment.IsDevelopment())
            {
                app.UseSwaggerExtension();
               // await app.Services.SeedDatabaseAsync();
            }

            app.UseHttpsRedirection();
            app.UseMiddleware<HubAccessTokenMiddleware>();
            app.UseAuthentication();
            app.UseAuthorization();
            //app process is alive.
            app.MapHealthChecks("/health/live", new HealthCheckOptions
            {
                Predicate = _ => false
            });

            //the app is ready to receive traffic, including database check
            app.MapHealthChecks("/health/ready", new HealthCheckOptions
            {
                Predicate = check => check.Tags.Contains("ready")
            });
            app.MapControllers();
            app.MapHub<BillingHub>("/hubs/billing");

            app.Run();
        }
    }
}
