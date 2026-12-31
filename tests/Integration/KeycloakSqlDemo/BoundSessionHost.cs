using System.Reflection;
using System.Security.Cryptography.X509Certificates;
using AutoCare360.Api.Security;
using AutoCare360.Application.Users;
using AutoCare360.Infrastructure.Persistence;
using AutoCare360.Infrastructure.Persistence.Repositories;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace AutoCare360.KeycloakSqlDemo;

internal sealed class BoundSessionCapture : IStartupFilter
{
    private readonly object gate = new();
    private DatabaseBoundPlatformTicketStore.BoundSession? captured;
    internal DatabaseBoundPlatformTicketStore.BoundSession? Snapshot() { lock (gate) return captured; }
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use(async (context, following) =>
        {
            await following(context);
            if (context.Request.Path == "/api/v1/auth/platform/session" && context.Response.StatusCode == 200 &&
                context.Items[DatabaseBoundPlatformTicketStore.Current] is DatabaseBoundPlatformTicketStore.BoundSession current)
            {
                lock (gate)
                {
                    if (captured is not null && captured != current) throw new InvalidOperationException("Multiple test sessions rejected.");
                    captured = current;
                }
            }
        });
        next(app);
    };
}

internal sealed class BoundSessionHost(string root, string secret, X509Certificate2 certificate, BoundSessionFactory sessions,
    BoundSessionCapture capture) : WebApplicationFactory<global::Program>
{
    private int blocked;
    internal int BlockedAttempts => Volatile.Read(ref blocked);
    internal void ResetCounter() => Interlocked.Exchange(ref blocked, 0);
    private object Block() { Interlocked.Increment(ref blocked); throw new InvalidOperationException("Database service disabled in session test."); }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        foreach (var (key, value) in new Dictionary<string, string>
        {
            ["LocalDevelopment:Enabled"] = "true", ["AuthenticationTesting:Enabled"] = "false",
            ["AuthenticationTesting:KeyDirectory"] = root, ["AuthenticationTesting:PasswordBlocklist"] = Path.Combine(root, "blocklist.txt"),
            // Parsed by the existing host guard; all normal database services are blocked below.
            ["ConnectionStrings:AutoCare360"] = @"Server=MSI\SQLEXPRESS;Database=AutoCare360;Integrated Security=true",
            ["PlatformIdentity:LocalSignInEnabled"] = "true", ["PlatformIdentity:Provider"] = "Keycloak",
            ["PlatformIdentity:ClientId"] = "autocare360-platform", ["PlatformIdentity:ClientSecret"] = secret
        }) builder.UseSetting(key, value);
        builder.ConfigureLogging(logging => logging.ClearProviders());
        builder.ConfigureKestrel(options => options.ConfigureHttpsDefaults(https => https.ServerCertificate = certificate));
        builder.ConfigureTestServices(services =>
        {
            foreach (var descriptor in services.Where(d => d.ImplementationType?.Namespace?.StartsWith("AutoCare360.Infrastructure.Persistence", StringComparison.Ordinal) == true).ToArray())
            {
                services.Remove(descriptor);
                services.Add(ServiceDescriptor.Describe(descriptor.ServiceType, _ =>
                {
                    if (!descriptor.ServiceType.IsInterface) return Block();
                    var proxy = DispatchProxy.Create(descriptor.ServiceType, typeof(BoundBlockedProxy));
                    ((BoundBlockedProxy)proxy).OnCall = () => { Block(); };
                    return proxy;
                }, descriptor.Lifetime));
            }
            services.RemoveAll<IDbContextFactory<AutoCare360DbContext>>();
            services.RemoveAll<AutoCare360DbContext>();
            services.RemoveAll<DbContextOptions<AutoCare360DbContext>>();
            services.AddScoped<IDbContextFactory<AutoCare360DbContext>>(_ => (IDbContextFactory<AutoCare360DbContext>)Block());
            services.AddScoped<AutoCare360DbContext>(_ => (AutoCare360DbContext)Block());
            services.AddScoped<DbContextOptions<AutoCare360DbContext>>(_ => (DbContextOptions<AutoCare360DbContext>)Block());
            services.AddSingleton<IStartupFilter>(capture);
            services.PostConfigure<CookieAuthenticationOptions>(PlatformAuthentication.CookieScheme, options =>
                options.SessionStore = new DatabaseBoundPlatformTicketStore(new LocalPlatformTicketStore(TimeProvider.System),
                    new PlatformSessionStateStore(sessions), TimeProvider.System));
            // Do not replace or alter the application's deny-all platform policy.
        });
    }
}

public class BoundBlockedProxy : DispatchProxy
{
    internal Action? OnCall { get; set; }
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    { OnCall?.Invoke(); throw new InvalidOperationException("Database service disabled in session test."); }
}
