
using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using AutoCare360.Application.Users;
using AutoCare360.Domain.Users;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;

namespace AutoCare360.Api.Security;

internal sealed class EmployeeTicketStore(IEmployeeSessionStore store, IDataProtectionProvider protection,
    TimeProvider clock, AuthenticationSettings settings) : ITicketStore
{
    private const string SessionKey = "employee-session";
    private const string VersionClaim = "employee-security-version";
    internal static readonly object CurrentSession = new();
    internal static readonly object CurrentEmployee = new();
    private readonly IDataProtector protector = protection.CreateProtector("AutoCare360.EmployeeSessionTicket.v1");

    internal static ClaimsPrincipal Principal(VerifiedEmployee employee, string csrfIdentity)
    {
        return new ClaimsPrincipal(new ClaimsIdentity(
        [
            new("employee-id", employee.Id.ToString()),
            new("tenant-id", employee.TenantId.ToString()),
            new(VersionClaim, employee.SecurityVersion.ToString(CultureInfo.InvariantCulture)),
            // Antiforgery also binds its request token to this fresh per-login identity.
            new(ClaimTypes.NameIdentifier, csrfIdentity)
        ], AuthenticationSetup.SessionScheme));
    }

    internal static VerifiedEmployee GetEmployee(ClaimsPrincipal principal) =>
        new(Guid.Parse(principal.FindFirstValue("employee-id")!),
            Guid.Parse(principal.FindFirstValue("tenant-id")!),
            long.Parse(principal.FindFirstValue(VersionClaim)!, CultureInfo.InvariantCulture));

    public async Task<string> StoreAsync(AuthenticationTicket ticket, HttpContext context, CancellationToken ct)
    {
        var employee = GetEmployee(ticket.Principal);
        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var now = clock.GetUtcNow().UtcDateTime;
        ticket.Properties.Items[SessionKey] = id;
        ticket.Properties.IssuedUtc = now;
        ticket.Properties.ExpiresUtc = now.Add(settings.AbsoluteTimeout);
        var session = new EmployeeSession(id, employee.TenantId, employee.Id, employee.SecurityVersion,
            protector.Protect(TicketSerializer.Default.Serialize(ticket)), now, settings.IdleTimeout, settings.AbsoluteTimeout);
        var employeeSummary = await store.CreateAsync(session, context.Items[CurrentSession] as string, ct)
            ?? throw new AuthenticationRejectedException();
        context.Items[CurrentEmployee] = employeeSummary;
        return id;
    }

    public async Task<AuthenticationTicket?> RetrieveAsync(string key, HttpContext context, CancellationToken ct)
    {
        if (key.Length != 64 || !key.All(Uri.IsHexDigit)) return null;
        var active = await store.RetrieveAsync(key, settings.IdleTimeout, ct);
        if (active is null) return null;
        try
        {
            var ticket = TicketSerializer.Default.Deserialize(protector.Unprotect(active.ProtectedTicket));
            if (ticket is null || !ticket.Properties.Items.TryGetValue(SessionKey, out var storedKey) || storedKey != key) return null;
            var identity = GetEmployee(ticket.Principal);
            if (identity.Id != active.Employee.UserId || identity.TenantId != active.Employee.TenantId ||
                identity.SecurityVersion != active.SecurityVersion) return null;
            context.Items[CurrentSession] = key;
            context.Items[CurrentEmployee] = active.Employee;
            return ticket;
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or IOException or ArgumentException)
        {
            return null;
        }
    }

    public Task RemoveAsync(string key, HttpContext context, CancellationToken ct) => store.RevokeAsync(key, ct);

    // SQL renewal occurs on retrieval. Framework sliding expiration is deliberately disabled.
    public Task RenewAsync(string key, AuthenticationTicket ticket, HttpContext context, CancellationToken ct) =>
        throw new InvalidOperationException("Cookie ticket renewal must use the session store retrieval path.");

    public Task<string> StoreAsync(AuthenticationTicket ticket) => throw new NotSupportedException();
    public Task<AuthenticationTicket?> RetrieveAsync(string key) => throw new NotSupportedException();
    public Task RemoveAsync(string key) => throw new NotSupportedException();
    public Task RenewAsync(string key, AuthenticationTicket ticket) => throw new NotSupportedException();
}
