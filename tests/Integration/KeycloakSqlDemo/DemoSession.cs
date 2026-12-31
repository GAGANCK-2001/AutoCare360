using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using AutoCare360.Application.Users;
using Microsoft.AspNetCore.Authentication;

namespace AutoCare360.KeycloakSqlDemo;

internal enum DemoSessionStatus { NotCaptured, Expired, Valid }

// The operator must enter the complete action word. Case and surrounding
// whitespace do not change the meaning of the explicit confirmation.
internal static class OperatorConfirmation
{
    internal static bool IsGrant(string? input) => string.Equals(input?.Trim(), "GRANT", StringComparison.OrdinalIgnoreCase);
    internal static bool IsRevoke(string? input) => string.Equals(input?.Trim(), "REVOKE", StringComparison.OrdinalIgnoreCase);
}

// Values are held in process memory only. Never persist or log the cookie or subject.
internal sealed class DemoSession(TimeProvider clock)
{
    private readonly object gate = new();
    private PlatformIdentityKey? pending;
    private string? cookie;
    private DateTimeOffset deadline;
    private int validations;
    private bool enabled;

    internal void Observe(AuthenticateResult result, string? sessionCookie)
    {
        if (!result.Succeeded || result.Ticket?.AuthenticationScheme != "LocalPlatformSession" ||
            result.Principal is null || string.IsNullOrEmpty(sessionCookie) || sessionCookie.Length > 4096 || sessionCookie.Any(char.IsControl) ||
            result.Properties?.ExpiresUtc is not { } expires || expires <= clock.GetUtcNow()) return;
        var identities = result.Principal.Identities.Where(i => i.IsAuthenticated && i.AuthenticationType == "LocalPlatformSession").ToArray();
        if (identities.Length != 1) return;
        var issuers = identities[0].FindAll("platform-provider-issuer").Select(x => x.Value).Take(2).ToArray();
        var subjects = identities[0].FindAll("sub").Select(x => x.Value).Take(2).ToArray();
        if (issuers is not [DemoTarget.Issuer] || subjects is not [var subject] || string.IsNullOrWhiteSpace(subject) ||
            subject.Length > 256 || subject != subject.Trim() || subject.Any(char.IsControl)) return;
        lock (gate)
        {
            if (pending is null)
            {
                pending = new(DemoTarget.Issuer, subject);
                cookie = sessionCookie;
                deadline = Min(expires, clock.GetUtcNow().AddMinutes(5));
            }
            if (SameCookie(cookie, sessionCookie) && pending == new PlatformIdentityKey(DemoTarget.Issuer, subject) &&
                clock.GetUtcNow() < deadline) validations++;
        }
    }

    internal (PlatformIdentityKey Identity, string Cookie, int Validations)? Snapshot()
    {
        lock (gate) return pending is null || cookie is null || clock.GetUtcNow() >= deadline
            ? null : (pending, cookie, validations);
    }

    internal DemoSessionStatus Status()
    {
        lock (gate) return pending is null ? DemoSessionStatus.NotCaptured :
            clock.GetUtcNow() >= deadline ? DemoSessionStatus.Expired : DemoSessionStatus.Valid;
    }

    internal bool Enable(PlatformIdentityKey identity, string sessionCookie, int previousValidationCount)
    {
        lock (gate)
        {
            if (pending != identity || cookie is null || !SameCookie(cookie, sessionCookie) ||
                validations <= previousValidationCount || clock.GetUtcNow() >= deadline) return false;
            enabled = true;
            return true;
        }
    }

    internal bool Allows(string? sessionCookie)
    {
        lock (gate) return enabled && cookie is not null && sessionCookie is not null &&
            clock.GetUtcNow() < deadline && SameCookie(cookie, sessionCookie);
    }

    internal void Disable() { lock (gate) enabled = false; }
    internal TimeSpan Remaining()
    {
        lock (gate)
        {
            var remaining = deadline - clock.GetUtcNow();
            return pending is null || remaining <= TimeSpan.Zero ? TimeSpan.Zero : remaining;
        }
    }
    private static DateTimeOffset Min(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;
    private static bool SameCookie(string? left, string right)
    {
        if (left is null) return false;
        var a = SHA256.HashData(Encoding.UTF8.GetBytes(left)); var b = SHA256.HashData(Encoding.UTF8.GetBytes(right));
        return CryptographicOperations.FixedTimeEquals(a, b);
    }
}
