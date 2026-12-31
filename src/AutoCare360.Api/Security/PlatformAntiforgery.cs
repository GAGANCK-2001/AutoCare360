using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;

namespace AutoCare360.Api.Security;

// Authentication and antiforgery are separate checks; neither a supplied
// identity nor the request's default employee principal proves platform login.
internal static class PlatformAntiforgery
{
    internal static async Task<bool> IssueAsync(HttpContext http, IAntiforgery antiforgery)
    {
        var principal = await AuthenticateAsync(http);
        if (principal is null) return false;
        var original = http.User;
        try { http.User = principal; AuthenticationSetup.RenewCsrf(http, antiforgery); return true; }
        finally { http.User = original; }
    }

    internal static async Task<bool> ValidateAsync(HttpContext http, IAntiforgery antiforgery)
    {
        var principal = await AuthenticateAsync(http);
        if (principal is null) return false;
        var original = http.User;
        try { http.User = principal; return await antiforgery.IsRequestValidAsync(http); }
        finally { http.User = original; }
    }

    private static async Task<ClaimsPrincipal?> AuthenticateAsync(HttpContext http)
    {
        try
        {
            var result = await http.AuthenticateAsync(PlatformAuthentication.CookieScheme);
            if (!result.Succeeded || result.Ticket?.AuthenticationScheme != PlatformAuthentication.CookieScheme ||
                result.Principal is null || http.Items[DatabaseBoundPlatformTicketStore.Current] is not DatabaseBoundPlatformTicketStore.BoundSession bound ||
                bound.Id == Guid.Empty || PlatformDirectoryAssignmentAuthorization.FromPlatformSession(result.Principal, PlatformAuthentication.KeycloakIssuer) != bound.Identity)
                return null;
            var identities = result.Principal.Identities.Where(x => x.IsAuthenticated && x.AuthenticationType == PlatformAuthentication.CookieScheme).ToArray();
            if (identities.Length != 1) return null;
            var claims = identities[0].FindAll(ClaimTypes.NameIdentifier).Select(x => x.Value).Take(2).ToArray();
            return claims is [var value] && value.Length == 64 && value.All(Uri.IsHexDigit) ? result.Principal : null;
        }
        catch (Exception) when (!http.RequestAborted.IsCancellationRequested) { return null; }
    }
}

// Antiforgery's built-in claim selection can bind two logins of the same
// provider subject together. Additional data binds it to the particular
// server-held SQL session authenticated on this request instead.
internal sealed class PlatformAntiforgeryAdditionalData : IAntiforgeryAdditionalDataProvider
{
    public string GetAdditionalData(HttpContext context) => SessionData(context);
    public bool ValidateAdditionalData(HttpContext context, string additionalData) =>
        string.Equals(SessionData(context), additionalData, StringComparison.Ordinal);

    private static string SessionData(HttpContext context) =>
        context.Items[DatabaseBoundPlatformTicketStore.Current] is DatabaseBoundPlatformTicketStore.BoundSession { Id: var id } && id != Guid.Empty
            ? "platform:" + id.ToString("N") : string.Empty;
}
