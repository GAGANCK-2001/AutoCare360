using System.Security.Claims;
using System.Text.Encodings.Web;
using AutoCare360.Application.Users;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AutoCare360.LocalKeycloakValidation;

// Only this opt-in test process owns this state. Nothing is written to a database.
internal sealed class SyntheticAssignment
{
    private const string Issuer = "https://localhost:8443/realms/autocare360";
    private readonly object gate = new();
    private PlatformIdentityKey? authenticated;
    private PlatformIdentityKey? assigned;

    internal void Observe(ClaimsPrincipal principal)
    {
        var identity = FromValidatedPlatformCookie(principal);
        if (identity is not null) lock (gate) authenticated = identity;
    }

    internal void Grant(bool otherIdentity)
    {
        lock (gate)
        {
            if (authenticated is null) throw new InvalidOperationException();
            assigned = otherIdentity ? authenticated with { SubjectId = authenticated.SubjectId + "-other-synthetic-identity" } : authenticated;
        }
    }

    internal void Revoke() { lock (gate) assigned = null; }
    internal PlatformIdentityKey? Captured { get { lock (gate) return authenticated; } }
    internal bool Allows(ClaimsPrincipal principal)
    {
        var identity = FromValidatedPlatformCookie(principal);
        lock (gate) return identity is not null && assigned == identity;
    }

    private static PlatformIdentityKey? FromValidatedPlatformCookie(ClaimsPrincipal principal)
    {
        var identities = principal.Identities.Where(i => i.IsAuthenticated && i.AuthenticationType == "LocalPlatformSession").ToArray();
        if (identities.Length != 1) return null;
        var issuer = identities[0].FindAll("platform-provider-issuer").Select(c => c.Value).ToArray();
        var subject = identities[0].FindAll("sub").Select(c => c.Value).ToArray();
        return issuer is [Issuer] && subject is [var id] && !string.IsNullOrWhiteSpace(id)
            ? new PlatformIdentityKey(Issuer, id) : null;
    }
}

// Records only an identity returned by the real platform cookie handler. A separate
// test-only probe proves that the forged employee identity is authenticated.
internal sealed class SyntheticProbe(SyntheticAssignment assignments) : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use(async (context, nextMiddleware) =>
        {
            if (context.Request.Path == "/api/v1/auth/platform/session")
            {
                var result = await context.AuthenticateAsync("LocalPlatformSession");
                if (result.Succeeded && result.Principal is not null) assignments.Observe(result.Principal);
            }
            if (context.Request.Path == "/api/v1/auth/synthetic-employee-probe")
            {
                if (!context.Request.IsHttps || context.Request.Host.Host != "localhost" || context.Request.Host.Port != 55643 ||
                    context.Connection.RemoteIpAddress is not { } remote || !System.Net.IPAddress.IsLoopback(remote) ||
                    context.Connection.LocalIpAddress is not { } local || !System.Net.IPAddress.IsLoopback(local))
                { context.Response.StatusCode = 403; return; }
                var result = await context.AuthenticateAsync("SyntheticEmployee");
                context.Response.StatusCode = result.Succeeded ? 200 : 401;
                return;
            }
            await nextMiddleware(context);
        });
        next(app);
    };
}

internal sealed class SyntheticEmployee(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger,
    UrlEncoder encoder, SyntheticAssignment assignments) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var assignedIdentity = assignments.Captured;
        if (Request.Headers["X-Synthetic-Employee"] != "yes" || assignedIdentity is null)
            return Task.FromResult(AuthenticateResult.NoResult());
        // Even forged copies of the assigned platform identity cannot turn an employee into a platform session.
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [new Claim("platform-provider-issuer", assignedIdentity.Issuer), new Claim("sub", assignedIdentity.SubjectId)], Scheme.Name));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
    }
}

internal sealed class SyntheticGarageDirectory : IPlatformGarageDirectory
{
    internal static readonly Guid GarageId = Guid.Parse("20000000-0000-0000-0000-000000000001");
    private static readonly PlatformWorkshopSummary Workshop = new(Guid.Parse("30000000-0000-0000-0000-000000000001"), "SYN-W", "Synthetic workshop");
    public Task<PlatformGaragePage> ListAsync(int pageNumber, int pageSize, CancellationToken ct) => Task.FromResult(
        new PlatformGaragePage(pageNumber == 1 ? [new(GarageId, "SYN-G", "Synthetic garage", true)] : [], pageNumber, pageSize, 1));
    public Task<PlatformGarageDetail?> FindAsync(Guid garageId, int pageNumber, int pageSize, CancellationToken ct) => Task.FromResult(
        garageId != GarageId ? null : new PlatformGarageDetail(GarageId, "SYN-G", "Synthetic garage", true,
            new PlatformWorkshopPage(pageNumber == 1 ? [Workshop] : [], pageNumber, pageSize, 1)));
}
