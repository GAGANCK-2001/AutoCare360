
using System.Net;
using System.Threading.RateLimiting;
using AutoCare360.Application.Users;
using AutoCare360.Infrastructure.Persistence.Repositories;
using AutoCare360.Infrastructure.Security;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;

namespace AutoCare360.Api.Security;

internal sealed record AuthenticationSettings(TimeSpan IdleTimeout, TimeSpan AbsoluteTimeout);

internal static class AuthenticationSetup
{
    internal const string SessionScheme = "EmployeeSession";
    internal const string IssuanceScheme = "EmployeeSessionIssuance";
    internal const string CookieName = "__Host-AutoCare360";
    internal const string RatePolicy = "employee-authentication";
    internal const string CsrfCookie = "XSRF-TOKEN";
    internal const string CsrfHeader = "X-XSRF-TOKEN";

    internal static bool IsAuthPath(HttpContext context) => context.Request.Path.StartsWithSegments("/api/v1/auth");
    internal static bool IsLoopback(HttpContext context) =>
        context.Connection.RemoteIpAddress is { } remote && IPAddress.IsLoopback(remote.IsIPv4MappedToIPv6 ? remote.MapToIPv4() : remote)
        && context.Connection.LocalIpAddress is { } local && IPAddress.IsLoopback(local.IsIPv4MappedToIPv6 ? local.MapToIPv4() : local);

    internal static void AddEmployeeAuthentication(this WebApplicationBuilder builder)
    {
        var config = builder.Configuration.GetSection("AuthenticationTesting");
        if (builder.Configuration.GetSection("Kestrel:Endpoints").GetChildren().Any())
            throw new InvalidOperationException("Authentication testing uses a dedicated loopback listener.");
        var port = ReadLimit(config, "Port", 5443, 1024, 65535);
        builder.WebHost.ConfigureKestrel(options => options.ListenLocalhost(port, listener => listener.UseHttps()));
        var idle = TimeSpan.FromMinutes(ReadLimit(config, "IdleMinutes", 30, 1, 480));
        var absolute = TimeSpan.FromMinutes(ReadLimit(config, "AbsoluteMinutes", 480, 1, 1440));
        if (absolute < idle) throw new InvalidOperationException("Absolute session lifetime must cover the idle window.");

        var keyPath = config["KeyDirectory"];
        if (string.IsNullOrWhiteSpace(keyPath) || !Path.IsPathFullyQualified(keyPath) || !Directory.Exists(keyPath))
            throw new InvalidOperationException("An existing local Data Protection key directory is required.");
        var keyDirectory = new DirectoryInfo(keyPath);
        var root = builder.Environment.WebRootPath ?? Path.Combine(builder.Environment.ContentRootPath, "wwwroot");
        var relative = Path.GetRelativePath(root, keyDirectory.FullName);
        if (relative == "." || !Path.IsPathRooted(relative) &&
            relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidOperationException("Data Protection keys must be outside the web root.");

        builder.Logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.None);
        builder.Services.AddSingleton(new AuthenticationSettings(idle, absolute));
        builder.Services.AddSingleton<IPasswordBlocklist>(new LocalPasswordBlocklist(config["PasswordBlocklist"] ?? ""));
        builder.Services.AddScoped<AccountManagement>();
        builder.Services.AddScoped<EmployeeAuthentication>();
        builder.Services.AddScoped<IEmployeeSessionStore, EmployeeSessionStore>();
        builder.Services.AddScoped<EmployeeTicketStore>();
        var keys = builder.Services.AddDataProtection()
            .PersistKeysToFileSystem(keyDirectory)
            .SetApplicationName($"AutoCare360.AuthenticationTesting.{builder.Environment.EnvironmentName}");
        if (OperatingSystem.IsWindows()) keys.ProtectKeysWithDpapi();

        builder.Services.AddAuthentication(SessionScheme)
            .AddCookie(SessionScheme, ConfigureCookie)
            .AddCookie(IssuanceScheme, options =>
            {
                ConfigureCookie(options);
                // A separate write-only scheme never reuses the key read by the authentication handler.
                options.CookieManager = new IssuanceCookieManager();
            });

        foreach (var scheme in new[] { SessionScheme, IssuanceScheme })
        {
            builder.Services.AddOptions<CookieAuthenticationOptions>(scheme)
                .Configure<IDataProtectionProvider, TimeProvider>((options, provider, clock) =>
                {
                    options.SessionStore = new RequestTicketStore();
                    options.TimeProvider = clock;
                    options.ExpireTimeSpan = absolute;
                    options.TicketDataFormat = new TicketDataFormat(
                        provider.CreateProtector("AutoCare360.EmployeeCookieReference.v1", SessionScheme));
                });
        }

        builder.Services.AddAuthorization(OperationalAuthorization.AddPolicies);
        builder.Services.AddAntiforgery(options =>
        {
            options.Cookie.Name = "__Host-AutoCare360-Antiforgery";
            options.Cookie.Path = "/";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.HeaderName = CsrfHeader;
            options.SuppressReadingTokenFromFormBody = true;
        });
        builder.Services.AddSingleton<IAntiforgeryAdditionalDataProvider, PlatformAntiforgeryAdditionalData>();

        var perSource = ReadLimit(config, "RequestsPerSourcePerMinute", 20, 1, 10000);
        var global = ReadLimit(config, "RequestsGloballyPerMinute", 100, 1, 10000);
        builder.Services.AddRateLimiter(options =>
        {
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context => IsAuthPath(context)
                ? RateLimitPartition.GetFixedWindowLimiter("authentication", _ => Window(global))
                : RateLimitPartition.GetNoLimiter("other"));
            options.AddPolicy(RatePolicy, context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.MapToIPv6().ToString() ?? "unknown", _ => Window(perSource)));
            options.OnRejected = async (context, _) =>
            {
                context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>()
                    .CreateLogger("AutoCare360.Authentication")
                    .LogInformation("Authentication request throttled {TraceId}", context.HttpContext.TraceIdentifier);
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retry))
                    context.HttpContext.Response.Headers.RetryAfter = Math.Ceiling(retry.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture);
                await Results.Problem(statusCode: 429, title: "Too many authentication requests.").ExecuteAsync(context.HttpContext);
            };
        });
    }

    internal static void UseEmployeeAuthentication(this WebApplication app, bool requested, bool enabled, bool operationalEnabled, bool angularEnabled)
    {
        var preview = !requested && app.Environment.IsDevelopment();
        app.Use(async (context, next) =>
        {
            var authPath = IsAuthPath(context);
            var operational = context.Request.Path.StartsWithSegments("/api") && !authPath;
            var secured = authPath || (operational && operationalEnabled);
            if (secured && (!enabled || !context.Request.IsHttps || !IsLoopback(context) || !IsLocalHost(context.Request.Host.Host)))
            {
                await Results.Problem(statusCode: enabled ? 403 : 404).ExecuteAsync(context);
                return;
            }

            // The local OIDC redirect URI is fixed. Never derive a different redirect URI
            // from a caller-supplied loopback alias or port in the Host header.
            if (context.RequestServices.GetRequiredService<PlatformLocalMode>().Enabled &&
                context.Request.Path.StartsWithSegments("/api/v1/auth/platform") &&
                (!context.Request.Host.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || context.Request.Host.Port != PlatformAuthentication.LocalPort))
            {
                await Results.Problem(statusCode: 403).ExecuteAsync(context);
                return;
            }

            // Swagger describes the contracts without enabling operational endpoints.
            var localSwagger = context.Request.Path.StartsWithSegments("/swagger") &&
                app.Environment.IsDevelopment() && context.Request.IsHttps && IsLoopback(context) &&
                IsLocalHost(context.Request.Host.Host);
            var angular = angularEnabled && !authPath && !operational && context.Request.IsHttps &&
                IsLoopback(context) && IsLocalHost(context.Request.Host.Host) &&
                (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method));
            if (!secured && !localSwagger && !angular &&
                !(preview && !operational && IsLoopback(context) && IsLocalHost(context.Request.Host.Host)))
            {
                await Results.Problem(statusCode: 404).ExecuteAsync(context);
                return;
            }

            if (secured || angular) LocalResponseSecurity.Apply(context, document: angular);

            if (secured)
            {
                if (!HttpMethods.IsGet(context.Request.Method) && context.Request.Headers.TryGetValue("Origin", out var origin) &&
                    (origin.Count != 1 || !IsSameOrigin(context.Request, origin[0])))
                {
                    await Results.Problem(statusCode: 403).ExecuteAsync(context);
                    return;
                }
                try { await next(context); }
                catch (Exception ex) when (!context.Response.HasStarted &&
                    ex is SqlException or DbUpdateException or System.Security.Cryptography.CryptographicException)
                {
                    throw new AuthenticationUnavailableException();
                }
                return;
            }

            await next(context);
        });

        if (!enabled) return;
        app.UseRateLimiter();
        app.UseAuthentication();
        app.UseAuthorization();
    }

    internal static void RenewCsrf(HttpContext context, IAntiforgery antiforgery)
    {
        var token = antiforgery.GetAndStoreTokens(context).RequestToken!;
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Cookies.Append(CsrfCookie, token, new CookieOptions
        {
            Path = "/", HttpOnly = false, Secure = true, SameSite = SameSiteMode.Strict, IsEssential = true
        });
    }

    private static bool IsLocalHost(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
        IPAddress.TryParse(host.Trim('[', ']'), out var address) && IPAddress.IsLoopback(address);

    private static bool IsSameOrigin(HttpRequest request, string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var origin) && origin.Scheme == Uri.UriSchemeHttps &&
        origin.UserInfo.Length == 0 && origin.PathAndQuery == "/" && origin.Fragment.Length == 0 &&
        origin.Host.Equals(request.Host.Host, StringComparison.OrdinalIgnoreCase) && origin.Port == (request.Host.Port ?? 443);

    private static void ConfigureCookie(CookieAuthenticationOptions options)
    {
        options.Cookie.Name = CookieName;
        options.Cookie.Path = "/";
        options.Cookie.HttpOnly = true;
        options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.SlidingExpiration = false;
        options.Events.OnRedirectToLogin = context => Results.Problem(statusCode: 401).ExecuteAsync(context.HttpContext);
        options.Events.OnRedirectToAccessDenied = context => Results.Problem(statusCode: 403).ExecuteAsync(context.HttpContext);
    }

    private static int ReadLimit(IConfiguration config, string name, int fallback, int min, int max)
    {
        var value = config.GetValue(name, fallback);
        return value >= min && value <= max ? value : throw new InvalidOperationException("Invalid authentication test limit.");
    }

    private static FixedWindowRateLimiterOptions Window(int limit) => new()
    {
        PermitLimit = limit, Window = TimeSpan.FromMinutes(1), QueueLimit = 0, AutoReplenishment = true
    };

    private sealed class IssuanceCookieManager : ICookieManager
    {
        private readonly ChunkingCookieManager cookies = new();

        public string? GetRequestCookie(HttpContext context, string key) => null;

        public void AppendResponseCookie(HttpContext context, string key, string? value, CookieOptions options) =>
            cookies.AppendResponseCookie(context, key, value, options);

        public void DeleteCookie(HttpContext context, string key, CookieOptions options) =>
            cookies.DeleteCookie(context, key, options);
    }
}
