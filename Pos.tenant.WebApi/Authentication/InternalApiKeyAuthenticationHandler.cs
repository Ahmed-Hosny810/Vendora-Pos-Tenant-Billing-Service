using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Pos.tenant.WebApi.Authentication
{
    public class InternalApiKeyAuthenticationHandler:AuthenticationHandler<AuthenticationSchemeOptions>
    {
        private readonly IOptionsMonitor<InternalApiKeyOptions> _apiKeyOptions;

        public InternalApiKeyAuthenticationHandler(
            IOptionsMonitor<AuthenticationSchemeOptions> options,
            ILoggerFactory logger,
            UrlEncoder encoder,
            IOptionsMonitor<InternalApiKeyOptions> apiKeyOptions)
            : base(options, logger, encoder)
        {
            _apiKeyOptions = apiKeyOptions;
        }

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(
                    InternalApiKeyDefaults.HeaderName,
                    out var headerValues))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var expectedKey = _apiKeyOptions.CurrentValue.ApiKey;

            if (string.IsNullOrWhiteSpace(expectedKey))
            {
                Logger.LogError("The internal API key is not configured.");

                return Task.FromResult(
                    AuthenticateResult.Fail(
                        "Internal authentication is unavailable."));
            }

            if (headerValues.Count != 1 ||
                string.IsNullOrWhiteSpace(headerValues[0]))
            {
                return Task.FromResult(
                    AuthenticateResult.Fail("Invalid internal credentials."));
            }

            // Hash both values so the constant-time comparison uses equal lengths.
            var suppliedHash = SHA256.HashData(
                Encoding.UTF8.GetBytes(headerValues[0]!));

            var expectedHash = SHA256.HashData(
                Encoding.UTF8.GetBytes(expectedKey));

            if (!CryptographicOperations.FixedTimeEquals(
                    suppliedHash,
                    expectedHash))
            {
                return Task.FromResult(
                    AuthenticateResult.Fail("Invalid internal credentials."));
            }

            var claims = new[]
            {
                new Claim(ClaimTypes.NameIdentifier, "identity-service"),
                new Claim("permission", "tenant.subscription.read")
            };

            var identity = new ClaimsIdentity(
                claims,
                InternalApiKeyDefaults.Scheme);

            var ticket = new AuthenticationTicket(
                new ClaimsPrincipal(identity),
                InternalApiKeyDefaults.Scheme);

            return Task.FromResult(AuthenticateResult.Success(ticket));
        }
    }
}
