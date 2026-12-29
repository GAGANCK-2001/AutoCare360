using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace AutoCare360.Api.Security;

internal sealed record PlatformLocalMode(bool Enabled);

internal static class PlatformAuthentication
{
    internal const string CookieScheme = "LocalPlatformSession";
    internal const string OidcScheme = "LocalPlatformOidc";
    internal const string CookieName = "__Host-AutoCare360-Platform";
    internal const string Callback = "/api/v1/auth/platform/callback";
    internal const int LocalPort = 55643;

    internal static void AddLocalPlatformSignIn(this WebApplicationBuilder builder)
    {
        var config = builder.Configuration.GetSection("PlatformIdentity");
        if (!Guid.TryParse(config["TenantId"], out var tenant) || tenant == Guid.Empty ||
            !Guid.TryParse(config["ClientId"], out var client) || client == Guid.Empty ||
            string.IsNullOrWhiteSpace(config["ClientSecret"]))
            throw new InvalidOperationException("Local platform sign-in configuration is incomplete.");
        var issuer = $"https://login.microsoftonline.com/{tenant:D}/v2.0";
        // The callback URL contains an authorization code and state. Do not log request
        // URLs or provider-handler details in this local sign-in mode.
        builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
        builder.Logging.AddFilter("Microsoft.AspNetCore.Authentication.OpenIdConnect", LogLevel.None);
        builder.Logging.AddFilter("Microsoft.IdentityModel", LogLevel.None);
        builder.Services.AddSingleton<LocalPlatformTicketStore>();
        builder.Services.AddAuthentication()
            .AddCookie(CookieScheme, options =>
            {
                options.Cookie.Name = CookieName;
                options.Cookie.Path = "/";
                options.Cookie.HttpOnly = true;
                options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.ExpireTimeSpan = TimeSpan.FromMinutes(30);
                options.SlidingExpiration = false;
                options.Events.OnRedirectToLogin = c => Results.Problem(statusCode: 401).ExecuteAsync(c.HttpContext);
                options.Events.OnRedirectToAccessDenied = c => Results.Problem(statusCode: 403).ExecuteAsync(c.HttpContext);
            })
            .AddOpenIdConnect(OidcScheme, options =>
            {
                options.Authority = issuer;
                options.ClientId = client.ToString("D");
                options.ClientSecret = config["ClientSecret"];
                options.SignInScheme = CookieScheme;
                options.CallbackPath = Callback;
                options.ResponseType = OpenIdConnectResponseType.Code;
                options.ResponseMode = OpenIdConnectResponseMode.Query;
                options.UsePkce = true;
                options.RequireHttpsMetadata = true;
                options.SaveTokens = false;
                options.MapInboundClaims = false;
                options.GetClaimsFromUserInfoEndpoint = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true, ValidIssuer = issuer,
                    ValidateAudience = true, ValidAudience = client.ToString("D"),
                    ValidateLifetime = true, ClockSkew = TimeSpan.FromMinutes(1)
                };
                options.Events.OnTokenValidated = context =>
                {
                    var principal = context.Principal;
                    if (!Guid.TryParse(principal?.FindFirstValue("tid"), out var tid) || tid != tenant ||
                        !Guid.TryParse(principal?.FindFirstValue("oid"), out var oid) || oid == Guid.Empty)
                    {
                        context.Fail("Invalid platform identity.");
                        return Task.CompletedTask;
                    }
                    // Keep only the stable directory identity; never persist provider tokens or claims wholesale.
                    context.Principal = new ClaimsPrincipal(new ClaimsIdentity(
                        [new Claim("tid", tid.ToString("D")), new Claim("oid", oid.ToString("D"))], CookieScheme));
                    return Task.CompletedTask;
                };
                options.Events.OnRemoteFailure = async context =>
                {
                    context.HandleResponse();
                    await Results.Problem(statusCode: 401, title: "Platform sign-in could not be completed.")
                        .ExecuteAsync(context.HttpContext);
                };
            });
        builder.Services.AddOptions<CookieAuthenticationOptions>(CookieScheme)
            .Configure<LocalPlatformTicketStore>((options, store) => options.SessionStore = store);
    }
}

// Bounded, process-local sessions for the loopback demonstration only. Restart revokes all.
internal sealed class LocalPlatformTicketStore(TimeProvider clock) : ITicketStore
{
    private readonly Dictionary<string, AuthenticationTicket> tickets = new(StringComparer.Ordinal);
    private readonly object gate = new();

    public Task<string> StoreAsync(AuthenticationTicket ticket)
    {
        lock (gate)
        {
            var now = clock.GetUtcNow();
            foreach (var expired in tickets.Where(x => x.Value.Properties.ExpiresUtc is not { } expiry || expiry <= now).Select(x => x.Key).ToArray())
                tickets.Remove(expired);
            if (ticket.Properties.ExpiresUtc is not { } expires || expires <= now)
                throw new InvalidOperationException("A live platform session requires an expiration.");
            if (tickets.Count >= 100) throw new InvalidOperationException("Platform session capacity reached.");
            var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            tickets.Add(id, ticket);
            return Task.FromResult(id);
        }
    }
    public Task<AuthenticationTicket?> RetrieveAsync(string key)
    {
        lock (gate)
        {
            if (!tickets.TryGetValue(key, out var ticket)) return Task.FromResult<AuthenticationTicket?>(null);
            if (ticket.Properties.ExpiresUtc is not { } expires || expires <= clock.GetUtcNow())
            {
                tickets.Remove(key);
                return Task.FromResult<AuthenticationTicket?>(null);
            }
            return Task.FromResult<AuthenticationTicket?>(ticket);
        }
    }
    public Task RemoveAsync(string key) { lock (gate) tickets.Remove(key); return Task.CompletedTask; }
    public Task RenewAsync(string key, AuthenticationTicket ticket) => throw new NotSupportedException();
}
