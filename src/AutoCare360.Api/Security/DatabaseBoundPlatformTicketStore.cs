using AutoCare360.Application.Users;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace AutoCare360.Api.Security;

// Unregistered: currently exercised only by test hosts. A state row or session
// ID alone is never authentication; the opaque cookie must first resolve to the
// server-held platform ticket created by the validated OIDC sign-in handler.
internal sealed class DatabaseBoundPlatformTicketStore(LocalPlatformTicketStore tickets,
    IPlatformTicketSessionState sessions, TimeProvider clock) : ITicketStore
{
    private const string SessionProperty = "autocare360.platform.bound-session";
    internal static readonly object Current = new();
    internal sealed record BoundSession(Guid Id, PlatformIdentityKey Identity);

    public async Task<string> StoreAsync(AuthenticationTicket ticket, HttpContext context, CancellationToken ct)
    {
        var identity = Identity(ticket);
        var expires = ticket.Properties.ExpiresUtc;
        var principals = ticket.Principal.Identities.Where(x => x.IsAuthenticated && x.AuthenticationType == PlatformAuthentication.CookieScheme).ToArray();
        if (identity is null || context.Items[PlatformAuthentication.ValidatedKeycloakIdentity] is not PlatformIdentityKey validated ||
            validated != identity || expires is null || expires <= clock.GetUtcNow() || ticket.Properties.Items.ContainsKey(SessionProperty) ||
            principals.Length != 1 || principals[0].HasClaim(x => x.Type == ClaimTypes.NameIdentifier))
            throw new InvalidOperationException("Platform session is unavailable.");
        (Guid Id, string Revision) created;
        try
        {
            created = await sessions.CreateForTicketAsync(identity, PlatformAuthentication.KeycloakIssuer,
                expires.Value, Guid.NewGuid(), clock, ct);
            if (created.Id == Guid.Empty || string.IsNullOrEmpty(created.Revision)) throw new InvalidOperationException();
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            throw new InvalidOperationException("Platform session is unavailable.");
        }
        try
        {
            ticket.Properties.Items[SessionProperty] = created.Id.ToString("D");
            // The anti-forgery identity is random for each successful login and is
            // held in the server-side ticket, not derived from a provider claim.
            principals[0].AddClaim(new Claim(ClaimTypes.NameIdentifier, Convert.ToHexString(RandomNumberGenerator.GetBytes(32))));
            return await tickets.StoreAsync(ticket);
        }
        catch
        {
            try { await sessions.RevokeAsync(created.Id, created.Revision, Guid.NewGuid(), clock, CancellationToken.None); }
            catch { /* No ticket was issued; state expires and cannot authenticate. */ }
            throw new InvalidOperationException("Platform session is unavailable.");
        }
    }

    public async Task<AuthenticationTicket?> RetrieveAsync(string key, HttpContext context, CancellationToken ct)
    {
        context.Items.Remove(Current);
        var ticket = await tickets.RetrieveAsync(key);
        if (ticket is null) return null;
        var identity = Identity(ticket);
        if (identity is null || !TrySessionId(ticket, out var id)) { await tickets.RemoveAsync(key); return null; }
        try
        {
            var state = await sessions.FindLiveAsync(id, identity, clock, ct);
            if (state is null) { await tickets.RemoveAsync(key); return null; }
            context.Items[Current] = new BoundSession(id, identity);
            return ticket;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            await tickets.RemoveAsync(key);
            return null;
        }
    }

    public async Task RemoveAsync(string key, HttpContext context, CancellationToken ct)
    {
        var ticket = await tickets.RetrieveAsync(key);
        await tickets.RemoveAsync(key);
        context.Items.Remove(Current);
        var identity = ticket is null ? null : Identity(ticket);
        if (ticket is null || identity is null || !TrySessionId(ticket, out var id)) return;
        try
        {
            var state = await sessions.FindLiveAsync(id, identity, clock, ct);
            if (state is not null && !await sessions.RevokeAsync(id, state.Value.Revision, Guid.NewGuid(), clock, ct))
                throw new InvalidOperationException();
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            throw new InvalidOperationException("Platform logout could not be completed.");
        }
    }

    private static PlatformIdentityKey? Identity(AuthenticationTicket ticket)
    {
        var identity = ticket.AuthenticationScheme == PlatformAuthentication.CookieScheme
            ? PlatformDirectoryAssignmentAuthorization.FromPlatformSession(ticket.Principal, PlatformAuthentication.KeycloakIssuer) : null;
        return identity is not null && !string.IsNullOrWhiteSpace(identity.SubjectId) && identity.SubjectId.Length <= 256 &&
            identity.SubjectId == identity.SubjectId.Trim() && !identity.SubjectId.Any(char.IsControl) ? identity : null;
    }
    private static bool TrySessionId(AuthenticationTicket ticket, out Guid id)
    {
        id = Guid.Empty;
        return ticket.Properties.Items.TryGetValue(SessionProperty, out var value) && Guid.TryParseExact(value, "D", out id) && id != Guid.Empty;
    }

    public Task<string> StoreAsync(AuthenticationTicket ticket) => throw new NotSupportedException();
    public Task<AuthenticationTicket?> RetrieveAsync(string key) => throw new NotSupportedException();
    public Task RemoveAsync(string key) => throw new NotSupportedException();
    public Task RenewAsync(string key, AuthenticationTicket ticket) => throw new NotSupportedException();
    public Task RenewAsync(string key, AuthenticationTicket ticket, HttpContext context, CancellationToken ct) => throw new NotSupportedException();
}
