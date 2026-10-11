namespace Pos.tenant.WebApi.Authentication
{
    public class InternalApiKeyOptions
    {
        public string ApiKey { get; set; } = string.Empty;
    }

    public static class InternalApiKeyDefaults
    {
        public const string Scheme = "InternalApiKey";
        public const string Policy = "IdentitySubscriptionAccess";
        public const string HeaderName = "X-Internal-Api-Key";
    }
}
