namespace AutoCare360.Api.Security;

internal static class LocalResponseSecurity
{
    // Angular currently emits critical inline CSS and a stylesheet loader. A strict nonce
    // policy requires coordinating the Angular output and the future deployment host.
    private const string BasePolicy = "object-src 'none'; base-uri 'self'; frame-ancestors 'none'; form-action 'self'; connect-src 'self'";

    internal static void Apply(HttpContext context, bool document)
    {
        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;
            headers["X-Content-Type-Options"] = "nosniff";
            headers["X-Frame-Options"] = "DENY";
            headers["Referrer-Policy"] = "no-referrer";
            headers.CacheControl = "no-store";
            if (document && context.Response.ContentType?.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) == true)
                headers["Content-Security-Policy"] = BasePolicy;
            return Task.CompletedTask;
        });
    }
}
