namespace Pos.tenant.WebApi.MiddleWares
{
    /// <summary>
    /// A browser cannot set an Authorization header on a WebSocket, so SignalR sends the access
    /// token as ?access_token=... on its connection requests. For paths under /hubs only, and only
    /// when no Authorization header was sent, this copies that value into the header so the normal
    /// authentication runs unchanged. Must be placed before UseAuthentication().
    /// </summary>
    public class HubAccessTokenMiddleware
    {
        private readonly RequestDelegate _next;

        public HubAccessTokenMiddleware(RequestDelegate next)
        {
            _next = next;
        }

        public Task InvokeAsync(HttpContext context)
        {
            var request = context.Request;

            if (request.Path.StartsWithSegments("/hubs")
                && !request.Headers.ContainsKey("Authorization"))
            {
                var token = request.Query["access_token"].ToString();

                if (!string.IsNullOrEmpty(token))
                    request.Headers.Authorization = $"Bearer {token}";
            }

            return _next(context);
        }
    }
}
