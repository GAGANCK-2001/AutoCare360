using System.Diagnostics;
using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using AutoCare360.Infrastructure.Persistence;
using AutoCare360.Application.Users;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace AutoCare360.LocalKeycloakValidation;

// Explicitly invoked executable, never registered in the application or normal test run.
internal static class IsolatedHost
{
    private static int Main(string[] args)
    {
        var stage = "preflight";
        string? root = null;
        try
        {
            if (!OperatingSystem.IsWindows()) throw new InvalidOperationException();
            var secret = Required("AC360_CLIENT_SECRET");
            var cert = X509CertificateLoader.LoadPkcs12FromFile(Required("AC360_CERTIFICATE"), Required("AC360_CERTIFICATE_PASSWORD"));
            var interactive = args is ["--interactive"];
            var syntheticPermissions = args is ["--synthetic-permissions"];
            if (!interactive && !syntheticPermissions && args.Length != 0) throw new InvalidOperationException();
            if (!interactive) { _ = Required("AC360_DEMO_USER"); _ = Required("AC360_DEMO_PASSWORD"); _ = Required("AC360_BROWSER"); }
            var sid = WindowsIdentity.GetCurrent().User ?? throw new InvalidOperationException();
            var security = new DirectorySecurity();
            security.SetOwner(sid);
            security.SetAccessRuleProtection(true, false);
            security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            root = Path.Combine(Path.GetTempPath(), "ac360-keycloak-" + Guid.NewGuid().ToString("N"));
            FileSystemAclExtensions.Create(new DirectoryInfo(root), security);
            File.WriteAllText(Path.Combine(root, "blocklist.txt"), "synthetic-blocked-password\n");
            Environment.SetEnvironmentVariable("ASPNETCORE_TEST_CONTENTROOT_AUTOCARE360_API", Path.GetFullPath("src/AutoCare360.Api"));
            stage = "test host startup";
            using var factory = new IsolatedFactory(root, secret, cert, syntheticPermissions);
            factory.UseKestrel();
            stage = "test host initialization";
            using var client = factory.CreateClient();
            stage = "listener verification";
            var addresses = factory.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses
                ?? throw new InvalidOperationException();
            if (addresses.Count == 0 || addresses.Any(address => !Uri.TryCreate(address, UriKind.Absolute, out var uri) ||
                uri.Scheme != "https" || uri.Port != 55643 || !(uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                IPAddress.TryParse(uri.Host.Trim('[', ']'), out var ip) && IPAddress.IsLoopback(ip))))
                throw new InvalidOperationException();
            foreach (var address in addresses) Console.WriteLine("TEST_HOST_LISTENER=" + address);
            var listeners = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Where(p => p.Port == 55643).ToArray();
            if (listeners.Length == 0 || listeners.Any(p => !IPAddress.IsLoopback(p.Address))) throw new InvalidOperationException();
            foreach (var listener in listeners) Console.WriteLine("TEST_HOST_BOUND=" + listener);

            // Prove the registered database boundary fails closed before exercising the browser.
            stage = "database guard self-check";
            using (var scope = factory.Services.CreateScope())
            {
                try { _ = scope.ServiceProvider.GetRequiredService<IDbContextFactory<AutoCare360DbContext>>(); throw new InvalidOperationException(); }
                catch (DatabaseBlockedException) { }
                try { _ = scope.ServiceProvider.GetRequiredService<IAccountStore>().FindTenantAsync(Guid.Empty, CancellationToken.None); throw new InvalidOperationException(); }
                catch (DatabaseBlockedException) { }
            }
            if (factory.BlockedAttempts != 2) throw new InvalidOperationException();
            factory.ResetCounter();
            Console.WriteLine("DATABASE_GUARD_SELF_CHECK=PASS");

            if (interactive)
            {
                Console.WriteLine("Ready: https://localhost:55643/api/v1/auth/platform/sign-in");
                Console.WriteLine("Press Enter here to stop the isolated host and discard its sessions.");
                Console.ReadLine();
                if (factory.BlockedAttempts != 0) throw new InvalidOperationException();
                Console.WriteLine("DATABASE_BOUNDARY_ATTEMPTS=0");
                return 0;
            }

            stage = "browser check";
            var start = new ProcessStartInfo("node") { UseShellExecute = false, RedirectStandardInput = syntheticPermissions, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            start.Environment.Remove("AC360_CLIENT_SECRET");
            start.Environment.Remove("AC360_CERTIFICATE_PASSWORD");
            start.ArgumentList.Add(Path.GetFullPath(syntheticPermissions ? "tests/Integration/LocalKeycloak/synthetic-permissions.cjs" : "tests/Integration/LocalKeycloak/browser.cjs"));
            using var browser = Process.Start(start) ?? throw new InvalidOperationException();
            var lines = new ConcurrentQueue<string>();
            var commandIndex = 0;
            var commands = new[] { "CONTROL=GRANT_OTHER", "CONTROL=GRANT_CAPTURED", "CONTROL=REVOKE" };
            browser.OutputDataReceived += (_, e) =>
            {
                if (e.Data is null) return;
                if (syntheticPermissions && e.Data.StartsWith("CONTROL=", StringComparison.Ordinal))
                {
                    try
                    {
                        if (commandIndex >= commands.Length || e.Data != commands[commandIndex++]) throw new InvalidOperationException();
                        if (e.Data == commands[0]) factory.Assignment.Grant(true);
                        else if (e.Data == commands[1]) factory.Assignment.Grant(false);
                        else factory.Assignment.Revoke();
                        browser.StandardInput.WriteLine("OK");
                    }
                    catch { browser.StandardInput.WriteLine("ERROR"); }
                }
                else lines.Enqueue(e.Data);
            };
            browser.BeginOutputReadLine();
            var stderr = browser.StandardError.ReadToEndAsync();
            if (!browser.WaitForExit(60000)) { browser.Kill(true); throw new InvalidOperationException(); }
            browser.WaitForExit();
            var output = lines.ToArray();
            _ = stderr.GetAwaiter().GetResult(); // Suppress browser diagnostics, which can contain URLs.
            if (browser.ExitCode != 0)
            {
                foreach (var label in new[] { "browser startup", "sign-in", "session", "replay", "directory denial", "logout", "without assignment", "different assignment", "assigned access", "employee isolation", "revocation" })
                    if (output.Any(line => line.Trim() == (syntheticPermissions ? "SYNTHETIC_CHECK_FAILED_AT=" : "BROWSER_CHECK_FAILED_AT=") + label)) Console.WriteLine("BROWSER_CHECK_FAILED_AT=" + label);
                throw new InvalidOperationException();
            }
            var expectedResults = syntheticPermissions ? new[] { "KEYCLOAK_PLATFORM_SESSION=PASS", "NO_ASSIGNMENT_DENIES_LIST_AND_DETAIL=PASS", "DIFFERENT_IDENTITY_ASSIGNMENT_DENIED=PASS",
                "ASSIGNMENT_READS_SYNTHETIC_LIST_AND_DETAIL=PASS", "AUTHENTICATED_EMPLOYEE_FORGED_CLAIMS_DENIED=PASS", "REMOVED_ASSIGNMENT_DENIES_LIST_AND_DETAIL=PASS" }
                : new[] { "SIGN_IN_CALLBACK_VALIDATED_SESSION=PASS", "CALLBACK_REPLAY_DENIED=PASS", "PRODUCTION_PLATFORM_DIRECTORY_POLICY_DENIES=PASS", "LOGOUT_AND_SESSION_DENIAL=PASS" };
            foreach (var expected in expectedResults)
            {
                if (!output.Any(line => line.Trim() == expected)) throw new InvalidOperationException();
                Console.WriteLine(expected);
            }
            if (syntheticPermissions && commandIndex != commands.Length) throw new InvalidOperationException();
            stage = "database guard verification";
            if (factory.BlockedAttempts != 0) throw new InvalidOperationException();
            Console.WriteLine("DATABASE_BOUNDARY_ATTEMPTS=0");
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine("VALIDATION_FAILED_AT=" + stage);
            Console.WriteLine("FAILURE_TYPE=" + ex.GetType().Name);
            if (stage == "test host initialization")
            {
                Console.WriteLine("STARTUP_LOCATION=" + ex.TargetSite?.DeclaringType?.FullName + "." + ex.TargetSite?.Name);
                if (ex.Message.Contains("solution root", StringComparison.OrdinalIgnoreCase)) Console.WriteLine("STARTUP_DIAGNOSIS=solution root unavailable");
                if (ex.Message.Contains("content root", StringComparison.OrdinalIgnoreCase)) Console.WriteLine("STARTUP_DIAGNOSIS=content root unavailable");
                if (ex.InnerException is not null) Console.WriteLine("INNER_FAILURE_TYPE=" + ex.InnerException.GetType().Name);
            }
            return 1;
        }
        finally { if (root is not null && Directory.Exists(root)) Directory.Delete(root, true); }
    }

    private static string Required(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } value
        ? value : throw new InvalidOperationException();
}

internal sealed class DatabaseBlockedException : Exception;

public class DatabaseBlockedProxy : DispatchProxy
{
    internal Action? OnCall { get; set; }
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        OnCall?.Invoke();
        throw new DatabaseBlockedException();
    }
}

internal sealed class IsolatedFactory(string root, string secret, X509Certificate2 certificate, bool syntheticPermissions) : WebApplicationFactory<global::Program>
{
    internal SyntheticAssignment Assignment { get; } = new();
    private int attempts;
    internal int BlockedAttempts => Volatile.Read(ref attempts);
    internal void ResetCounter() => Interlocked.Exchange(ref attempts, 0);
    private object Block() { Interlocked.Increment(ref attempts); throw new DatabaseBlockedException(); }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        foreach (var (key, value) in new Dictionary<string, string>
        {
            ["LocalDevelopment:Enabled"] = "true", ["AuthenticationTesting:Enabled"] = "false",
            ["AuthenticationTesting:KeyDirectory"] = root, ["AuthenticationTesting:PasswordBlocklist"] = Path.Combine(root, "blocklist.txt"),
            // Parsed by the existing local guard only; all registered database access is replaced below.
            ["ConnectionStrings:AutoCare360"] = @"Server=localhost\SQLEXPRESS;Database=AutoCare360;Integrated Security=true",
            ["PlatformIdentity:LocalSignInEnabled"] = "true", ["PlatformIdentity:Provider"] = "Keycloak",
            ["PlatformIdentity:ClientId"] = "autocare360-platform", ["PlatformIdentity:ClientSecret"] = secret
        }) builder.UseSetting(key, value);
        builder.ConfigureLogging(logging => logging.ClearProviders());
        builder.ConfigureKestrel(options => options.ConfigureHttpsDefaults(https => https.ServerCertificate = certificate));
        builder.ConfigureTestServices(services =>
        {
            var databaseServices = services.Where(d => d.ImplementationType?.Namespace?.StartsWith("AutoCare360.Infrastructure.Persistence", StringComparison.Ordinal) == true).ToArray();
            foreach (var descriptor in databaseServices)
            {
                services.Remove(descriptor);
                services.Add(ServiceDescriptor.Describe(descriptor.ServiceType, _ =>
                {
                    if (!descriptor.ServiceType.IsInterface) return Block();
                    var proxy = DispatchProxy.Create(descriptor.ServiceType, typeof(DatabaseBlockedProxy));
                    ((DatabaseBlockedProxy)proxy).OnCall = () => { Block(); };
                    return proxy;
                }, descriptor.Lifetime));
            }
            services.RemoveAll<IDbContextFactory<AutoCare360DbContext>>();
            services.RemoveAll<AutoCare360DbContext>();
            services.RemoveAll<DbContextOptions<AutoCare360DbContext>>();
            services.AddScoped<IDbContextFactory<AutoCare360DbContext>>(_ => (IDbContextFactory<AutoCare360DbContext>)Block());
            services.AddScoped<AutoCare360DbContext>(_ => (AutoCare360DbContext)Block());
            services.AddScoped<DbContextOptions<AutoCare360DbContext>>(_ => (DbContextOptions<AutoCare360DbContext>)Block());
            if (syntheticPermissions)
            {
                services.AddSingleton(Assignment);
                services.AddSingleton<IStartupFilter, SyntheticProbe>();
                services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, SyntheticEmployee>("SyntheticEmployee", _ => { });
                services.RemoveAll<IPlatformGarageDirectory>();
                services.AddSingleton<IPlatformGarageDirectory, SyntheticGarageDirectory>();
                services.PostConfigure<AuthorizationOptions>(options => options.AddPolicy("platform.garages.read", policy => policy
                    .AddAuthenticationSchemes("LocalPlatformSession").RequireAuthenticatedUser().RequireAssertion(context => Assignment.Allows(context.User))));
            }
        });
    }

    protected override void Dispose(bool disposing) { if (disposing) Assignment.Revoke(); base.Dispose(disposing); }
}
