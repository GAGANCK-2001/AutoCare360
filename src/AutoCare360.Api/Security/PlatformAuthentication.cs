using System.Security.Claims;
using System.Security.Cryptography;
using System.Net;
using System.Net.Sockets;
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
    internal const string KeycloakIssuer = "https://localhost:8443/realms/autocare360";
    internal const string KeycloakClientId = "autocare360-platform";
    // Request-local marker written only by the validated Keycloak OIDC callback.
    internal static readonly object ValidatedKeycloakIdentity = new();

    internal static void AddLocalPlatformSignIn(this WebApplicationBuilder builder)
    {
        var config = builder.Configuration.GetSection("PlatformIdentity");
        var provider = config["Provider"] ?? "Entra";
        var tenant = Guid.Empty;
        string issuer;
        string clientId;
        if (provider == "Entra" && Guid.TryParse(config["TenantId"], out tenant) && tenant != Guid.Empty &&
            Guid.TryParse(config["ClientId"], out var client) && client != Guid.Empty)
        {
            issuer = $"https://login.microsoftonline.com/{tenant:D}/v2.0";
            clientId = client.ToString("D");
        }
        else if (provider == "Keycloak" && config["ClientId"] == KeycloakClientId)
        {
            issuer = KeycloakIssuer;
            clientId = KeycloakClientId;
        }
        else throw new InvalidOperationException("Local platform sign-in configuration is incomplete.");
        if (string.IsNullOrWhiteSpace(config["ClientSecret"]))
            throw new InvalidOperationException("Local platform sign-in configuration is incomplete.");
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
                options.ClientId = clientId;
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
                if (provider == "Keycloak")
                {
                    options.Backchannel = new HttpClient(new LocalKeycloakBackchannel());
                    options.PushedAuthorizationBehavior = PushedAuthorizationBehavior.Disable;
                    options.Events.OnRedirectToIdentityProvider = async context =>
                    {
                        if (!string.Equals(context.ProtocolMessage.IssuerAddress, KeycloakIssuer + "/protocol/openid-connect/auth", StringComparison.Ordinal))
                        {
                            context.HandleResponse();
                            await Results.Problem(statusCode: 503, title: "Local identity provider is unavailable.").ExecuteAsync(context.HttpContext);
                        }
                    };
                }
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true, ValidIssuer = issuer,
                    ValidateAudience = true, ValidAudience = clientId,
                    ValidateLifetime = true, ClockSkew = TimeSpan.FromMinutes(1)
                };
                options.Events.OnTokenValidated = context =>
                {
                    var principal = context.Principal;
                    if (provider == "Keycloak")
                    {
                        var subjects = principal?.FindAll("sub").Select(c => c.Value).Take(2).ToArray();
                        if (subjects is not { Length: 1 } || string.IsNullOrWhiteSpace(subjects[0]) ||
                            subjects[0].Length > 256 || subjects[0] != subjects[0].Trim() || subjects[0].Any(char.IsControl))
                        {
                            context.Fail("Invalid platform identity.");
                            return Task.CompletedTask;
                        }
                        context.Principal = new ClaimsPrincipal(new ClaimsIdentity(
                            [new Claim("platform-provider-issuer", KeycloakIssuer), new Claim("sub", subjects[0])], CookieScheme));
                        context.HttpContext.Items[ValidatedKeycloakIdentity] = new AutoCare360.Application.Users.PlatformIdentityKey(KeycloakIssuer, subjects[0]);
                        return Task.CompletedTask;
                    }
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

// Keycloak discovery, keys and token exchange are limited to fixed local HTTPS
// endpoints. TLS certificate validation remains enabled and redirects are disabled.
internal sealed class LocalKeycloakBackchannel : DelegatingHandler
{
    internal LocalKeycloakBackchannel() : base(new SocketsHttpHandler
    {
        UseProxy = false,
        AllowAutoRedirect = false,
        ConnectCallback = async (context, ct) =>
        {
            if (context.DnsEndPoint.Host != "localhost" || context.DnsEndPoint.Port != 8443)
                throw new HttpRequestException("Local identity provider address rejected.");
            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                await socket.ConnectAsync(new IPEndPoint(IPAddress.Loopback, 8443), ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch { socket.Dispose(); throw; }
        }
    }) { }

    internal static bool IsAllowed(Uri? uri) => uri is not null && uri.IsAbsoluteUri &&
        uri.Scheme == Uri.UriSchemeHttps && uri.Host == "localhost" && uri.Port == 8443 &&
        uri.UserInfo.Length == 0 && uri.Query.Length == 0 && uri.Fragment.Length == 0 &&
        uri.AbsolutePath is "/realms/autocare360/.well-known/openid-configuration" or
            "/realms/autocare360/protocol/openid-connect/certs" or "/realms/autocare360/protocol/openid-connect/token";

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
        IsAllowed(request.RequestUri) ? base.SendAsync(request, ct) :
        Task.FromException<HttpResponseMessage>(new HttpRequestException("Local identity provider endpoint rejected."));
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
