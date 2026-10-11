using System.Net;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Pos.tenant.WebApi.Authentication;

namespace Pos.tenant.IntegrationTests.Tests;

public class InternalApiKeyTests
{
    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("wrong-key", HttpStatusCode.Unauthorized)]
    [InlineData("test-only-api-key", HttpStatusCode.OK)]
    public async Task ProtectedEndpoint_RequiresMatchingApiKey(string? key, HttpStatusCode expected)
    {
        using var host = await new HostBuilder().ConfigureWebHost(web => web.UseTestServer()
            .ConfigureServices(services =>
            {
                services.AddRouting();
                services.Configure<InternalApiKeyOptions>(o => o.ApiKey = "test-only-api-key");
                services.AddAuthentication(InternalApiKeyDefaults.Scheme)
                    .AddScheme<AuthenticationSchemeOptions, InternalApiKeyAuthenticationHandler>(
                        InternalApiKeyDefaults.Scheme, _ => { });
                services.AddAuthorization(options => options.AddPolicy("InternalOnly", policy =>
                {
                    policy.AddAuthenticationSchemes(InternalApiKeyDefaults.Scheme);
                    policy.RequireAuthenticatedUser();
                    policy.RequireClaim("permission", "tenant.subscription.read");
                }));
            })
            .Configure(app =>
            {
                app.UseRouting();
                app.UseAuthentication();
                app.UseAuthorization();
                app.UseEndpoints(endpoints => endpoints.MapGet("/access", context =>
                    context.Response.WriteAsync("allowed")).RequireAuthorization("InternalOnly"));
            })).StartAsync();
        using var client = host.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/access");
        if (key != null) request.Headers.Add(InternalApiKeyDefaults.HeaderName, key);
        using var response = await client.SendAsync(request);
        Assert.Equal(expected, response.StatusCode);
    }
}
