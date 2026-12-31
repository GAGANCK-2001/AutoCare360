using System.Data.Common;
using System.Net;
using System.Reflection;
using System.Security.Cryptography.X509Certificates;
using AutoCare360.Api.Security;
using AutoCare360.Application.Users;
using AutoCare360.Infrastructure.Persistence;
using AutoCare360.Infrastructure.Persistence.Repositories;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace AutoCare360.KeycloakSqlDemo;

internal sealed class DemoSqlGuard : DbConnectionInterceptor
{
    private static void CheckConfiguration(DbConnection connection)
    {
        if (!DemoTarget.IsAllowed(connection.ConnectionString, Environment.MachineName))
            throw new InvalidOperationException("Demo SQL target rejected.");
    }
    public override InterceptionResult ConnectionOpening(DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
    { CheckConfiguration(connection); return result; }
    public override ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection, ConnectionEventData eventData,
        InterceptionResult result, CancellationToken ct = default)
    { CheckConfiguration(connection); return ValueTask.FromResult(result); }
    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData) => Verify(connection).GetAwaiter().GetResult();
    public override Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken ct = default) => Verify(connection, ct);
    private static async Task Verify(DbConnection connection, CancellationToken ct = default)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT CONCAT(CONVERT(nvarchar(128),SERVERPROPERTY('MachineName')),'|',CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName')),'|',DB_NAME())";
        var value = (await command.ExecuteScalarAsync(ct) as string)?.Split('|');
        if (value is not [var machine, var instance, var catalog] || !DemoTarget.IsLiveTarget(machine, instance, catalog) ||
            connection.Database != DemoTarget.Catalog || !string.Equals(connection.DataSource, DemoTarget.Server, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Demo SQL identity rejected.");
    }
}

internal sealed class DemoFactory(DbContextOptions<AutoCare360DbContext> options) : IDbContextFactory<AutoCare360DbContext>
{
    public AutoCare360DbContext CreateDbContext() => new(options);
    public Task<AutoCare360DbContext> CreateDbContextAsync(CancellationToken ct = default) => Task.FromResult(CreateDbContext());
}

public class DeniedDatabaseProxy : DispatchProxy
{
    protected override object? Invoke(MethodInfo? method, object?[]? args) => throw new InvalidOperationException("Disabled in the isolated demonstration.");
}

internal sealed class DemoBoundary(DemoSession session) : IStartupFilter
{
    private const string CookieName = "__Host-AutoCare360-Platform";
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use(async (context, nextMiddleware) =>
        {
            var request = context.Request;
            static bool Loopback(IPAddress? ip) => ip is not null && IPAddress.IsLoopback(ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip);
            if (!request.IsHttps || request.Host.Host != "localhost" || request.Host.Port != 55643 ||
                !Loopback(context.Connection.LocalIpAddress) || !Loopback(context.Connection.RemoteIpAddress))
            { context.Response.StatusCode = 403; return; }
            var path = request.Path;
            var get = HttpMethods.IsGet(request.Method);
            var allowed = get && (path == "/api/v1/auth/platform/sign-in" || path == "/api/v1/auth/platform/callback" ||
                path == "/api/v1/auth/platform/session" || path == "/api/v1/auth/csrf" || path.StartsWithSegments("/api/v1/platform/garages")) ||
                HttpMethods.IsPost(request.Method) && path == "/api/v1/auth/platform/logout";
            if (!allowed) { context.Response.StatusCode = 404; return; }
            if (get && path == "/api/v1/auth/platform/session")
            {
                var ticket = await context.AuthenticateAsync("LocalPlatformSession");
                session.Observe(ticket, request.Cookies[CookieName]);
            }
            await nextMiddleware(context);
        });
        next(app);
    };
}

internal sealed class DemoWebFactory(string root, string clientSecret, X509Certificate2 certificate,
    DemoFactory factory, PlatformAssignmentStore store, DemoSession session, DemoManifest manifest) : WebApplicationFactory<global::Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        foreach (var (key, value) in new Dictionary<string, string>
        {
            ["LocalDevelopment:Enabled"] = "true", ["AuthenticationTesting:Enabled"] = "false",
            ["AuthenticationTesting:KeyDirectory"] = root, ["AuthenticationTesting:PasswordBlocklist"] = Path.Combine(root, "blocklist.txt"),
            // Satisfies the existing host startup guard only; registrations below
            // replace all application database access before the server starts.
            ["ConnectionStrings:AutoCare360"] = @"Server=MSI\SQLEXPRESS;Database=AutoCare360;Integrated Security=true",
            ["PlatformIdentity:LocalSignInEnabled"] = "true", ["PlatformIdentity:Provider"] = "Keycloak",
            ["PlatformIdentity:ClientId"] = "autocare360-platform", ["PlatformIdentity:ClientSecret"] = clientSecret
        }) builder.UseSetting(key, value);
        builder.ConfigureLogging(logging => logging.ClearProviders());
        builder.ConfigureKestrel(options => options.ConfigureHttpsDefaults(https => https.ServerCertificate = certificate));
        builder.ConfigureTestServices(services =>
        {
            services.Insert(0, ServiceDescriptor.Singleton<IExceptionHandler>(new DemoCallbackDiagnostics(Console.WriteLine)));
            foreach (var descriptor in services.Where(d => d.ImplementationType?.Namespace?.StartsWith("AutoCare360.Infrastructure.Persistence", StringComparison.Ordinal) == true).ToArray())
            {
                services.Remove(descriptor);
                services.Add(ServiceDescriptor.Describe(descriptor.ServiceType, _ => descriptor.ServiceType.IsInterface
                    ? DispatchProxy.Create(descriptor.ServiceType, typeof(DeniedDatabaseProxy))
                    : throw new InvalidOperationException("Disabled in the isolated demonstration."), descriptor.Lifetime));
            }
            services.RemoveAll<IDbContextFactory<AutoCare360DbContext>>();
            services.RemoveAll<AutoCare360DbContext>();
            services.RemoveAll<DbContextOptions<AutoCare360DbContext>>();
            services.AddSingleton<IDbContextFactory<AutoCare360DbContext>>(factory);
            services.AddScoped<AutoCare360DbContext>(_ => throw new InvalidOperationException("Direct context access disabled."));
            services.AddScoped<DbContextOptions<AutoCare360DbContext>>(_ => throw new InvalidOperationException("Direct context options disabled."));
            services.RemoveAll<IPlatformGarageDirectory>();
            services.AddSingleton<IPlatformGarageDirectory>(new DemoDirectory(new PlatformGarageDirectory(factory), manifest));
            services.AddSingleton<IStartupFilter>(new DemoBoundary(session));
            services.AddSingleton<IAuthorizationHandler>(new PlatformDirectoryAssignmentAuthorization(DemoTarget.Issuer, store, store, TimeProvider.System));
            services.PostConfigure<AuthorizationOptions>(options => options.AddPolicy("platform.garages.read", policy => policy
                .AddAuthenticationSchemes("LocalPlatformSession").RequireAuthenticatedUser()
                .AddRequirements(new PlatformDirectoryAssignmentRequirement())
                .RequireAssertion(context => context.Resource is HttpContext http && session.Allows(http.Request.Cookies["__Host-AutoCare360-Platform"]))));
        });
    }
}
