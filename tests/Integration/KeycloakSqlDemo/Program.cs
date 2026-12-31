using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.AccessControl;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using AutoCare360.Application.Users;
using AutoCare360.Domain.Customers;
using AutoCare360.Domain.Users;
using AutoCare360.Infrastructure.Persistence;
using AutoCare360.Infrastructure.Persistence.Repositories;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AutoCare360.KeycloakSqlDemo;

// Explicitly invoked test executable only. There is no runtime configuration switch.
internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        if (args is ["--bound-session-validation"]) return await BoundSessionValidation.RunAsync();
        if (args is ["--service-request-validation"]) return await KeycloakRequestValidation.RunAsync();
        string? root = null;
        Guid? grantedId = null;
        string? grantedRevision = null;
        var grantAttempted = false;
        var recoveryAttempted = false;
        var revokeAttempted = false;
        var stage = "preflight";
        PlatformAssignmentStore? store = null;
        var session = new DemoSession(TimeProvider.System);
        try
        {
            if (args is not ["--local-sql-demo"] || !OperatingSystem.IsWindows() || Console.IsInputRedirected || Console.IsOutputRedirected ||
                !DemoTarget.IsAllowed(DemoTarget.Connection, Environment.MachineName)) throw new InvalidOperationException();
            var secret = Required("AC360_CLIENT_SECRET");
            using var certificate = X509CertificateLoader.LoadPkcs12FromFile(Required("AC360_CERTIFICATE"), Required("AC360_CERTIFICATE_PASSWORD"));
            var options = new DbContextOptionsBuilder<AutoCare360DbContext>().UseSqlServer(DemoTarget.Connection)
                .AddInterceptors(new DemoSqlGuard()).Options;
            var dbFactory = new DemoFactory(options);
            store = new PlatformAssignmentStore(dbFactory);
            stage = "fixture verification";
            var (existingIdentity, manifest) = await VerifyFixture(dbFactory);
            stage = "host startup";
            var sid = WindowsIdentity.GetCurrent().User ?? throw new InvalidOperationException();
            var security = new DirectorySecurity(); security.SetOwner(sid); security.SetAccessRuleProtection(true, false);
            security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            root = Path.Combine(Path.GetTempPath(), "ac360-sql-demo-" + Guid.NewGuid().ToString("N"));
            FileSystemAclExtensions.Create(new DirectoryInfo(root), security);
            File.WriteAllText(Path.Combine(root, "blocklist.txt"), "synthetic-blocked-password\n");
            Environment.SetEnvironmentVariable("ASPNETCORE_TEST_CONTENTROOT_AUTOCARE360_API", Path.GetFullPath("src/AutoCare360.Api"));
            using var host = new DemoWebFactory(root, secret, certificate, dbFactory, store, session, manifest);
            host.UseKestrel();
            using var ignored = host.CreateClient();
            var addresses = host.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses;
            if (addresses is null || addresses.Count == 0 || addresses.Any(a => !Uri.TryCreate(a, UriKind.Absolute, out var u) ||
                u.Scheme != "https" || u.Port != 55643 || u.Host != "localhost")) throw new InvalidOperationException();
            var listeners = System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners()
                .Where(x => x.Port == 55643).ToArray();
            if (listeners.Length == 0 || listeners.Any(x => !IPAddress.IsLoopback(x.Address))) throw new InvalidOperationException();
            Console.WriteLine("Isolated demo target: " + DemoTarget.Server + " / " + DemoTarget.Catalog);
            Console.WriteLine("Sign in at https://localhost:55643/api/v1/auth/platform/sign-in, then press Enter here.");
            Console.WriteLine("The five-minute window begins when the browser reaches the authenticated session page.");
            stage = "session capture";
            Console.ReadLine();
            var captured = session.Snapshot();
            if (captured is null)
            {
                Console.WriteLine("SESSION_CAPTURE_STATUS=" + session.Status());
                throw new InvalidOperationException();
            }
            var snapshot = captured.Value;
            stage = "assignment lookup";
            if (snapshot.Identity.SubjectId is "synthetic-platform-subject" or "synthetic-atomic-revoke" ||
                existingIdentity is not null && existingIdentity != snapshot.Identity) throw new InvalidOperationException();
            var matches = await store.FindAsync(snapshot.Identity, PlatformPermission.GarageDirectoryRead, default);
            if (matches.Count > 1 || matches.Any(x => x.Identity != snapshot.Identity || x.Permission != PlatformPermission.GarageDirectoryRead))
                throw new InvalidOperationException();
            Console.WriteLine("Verify this issuer and subject privately against the Keycloak administrator's user record:");
            Console.WriteLine("Issuer: " + snapshot.Identity.Issuer);
            Console.WriteLine("Subject: " + snapshot.Identity.SubjectId);
            Console.WriteLine("Target: " + DemoTarget.Server + " / " + DemoTarget.Catalog);
            Console.WriteLine("Permission: platform directory read. The identity must be independently confirmed.");
            using var browserCheck = LocalBrowserCheck();
            if (matches.Count == 1 && matches[0].IsActive)
            {
                stage = "recovery approval";
                Console.WriteLine("An active assignment already exists. Type REVOKE to recover it; any other input stops.");
                if (!OperatorConfirmation.IsRevoke(Console.ReadLine()) || !await Revalidate(browserCheck, session, snapshot)) return 1;
                session.Disable();
                recoveryAttempted = true;
                if (matches[0].Revision is not { Length: > 0 } recoveryRevision ||
                    !await store.RevokeAsync(matches[0].Id, recoveryRevision, Guid.NewGuid(), TimeProvider.System, default)) throw new InvalidOperationException();
                await VerifyRevoked(store, snapshot.Identity);
                Console.WriteLine("Existing assignment revoked. Restart the host to clear its session.");
                return 0;
            }
            stage = "pre-grant session and denial";
            if (!await Revalidate(browserCheck, session, snapshot)) throw new InvalidOperationException();
            var before = await GetStatus(browserCheck, snapshot.Cookie, "/api/v1/platform/garages");
            if (before is not (HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized)) throw new InvalidOperationException();
            Console.WriteLine(matches.Count == 1
                ? "Access denied before reactivation. After independent verification, type GRANT to reactivate this exact assignment; any other input stops."
                : "Access denied before grant. After independent verification, type GRANT to approve this exact assignment; any other input stops.");
            stage = "grant approval";
            if (!OperatorConfirmation.IsGrant(Console.ReadLine()))
            {
                Console.WriteLine("No grant was attempted; the full word GRANT was not entered.");
                return 1;
            }
            stage = "pre-grant revalidation";
            if (!await Revalidate(browserCheck, session, snapshot)) throw new InvalidOperationException();
            var currentMatches = await store.FindAsync(snapshot.Identity, PlatformPermission.GarageDirectoryRead, default);
            if (matches.Count == 0 ? currentMatches.Count != 0 :
                currentMatches.Count != 1 || currentMatches[0] != matches[0] || currentMatches[0].IsActive)
                throw new InvalidOperationException();
            var beforeGrant = session.Snapshot() ?? throw new InvalidOperationException();
            stage = "grant";
            grantAttempted = true;
            PlatformAccessAssignment changed;
            if (matches.Count == 0)
                changed = await store.GrantVersionedAsync(snapshot.Identity, DemoTarget.Issuer, PlatformPermission.GarageDirectoryRead, Guid.NewGuid(), TimeProvider.System, default);
            else
            {
                if (matches[0].Revision is not { Length: > 0 } revision) throw new InvalidOperationException();
                changed = await store.ReactivateVersionedAsync(matches[0].Id, snapshot.Identity, DemoTarget.Issuer,
                    PlatformPermission.GarageDirectoryRead, revision, Guid.NewGuid(), TimeProvider.System, default)
                    ?? throw new InvalidOperationException();
            }
            grantedId = changed.Id;
            if (changed.Revision is not { Length: > 0 } capturedRevision) throw new InvalidOperationException();
            grantedRevision = capturedRevision;
            stage = "post-grant verification";
            if (!await Revalidate(browserCheck, session, beforeGrant) || !session.Enable(snapshot.Identity, snapshot.Cookie, beforeGrant.Validations))
                throw new InvalidOperationException();
            if (await GetStatus(browserCheck, snapshot.Cookie, "/api/v1/platform/garages") != HttpStatusCode.OK) throw new InvalidOperationException();
            Console.WriteLine("Granted. View the synthetic garage JSON at https://localhost:55643/api/v1/platform/garages.");
            Console.WriteLine("Press Enter to revoke and verify denial; the host also attempts revocation when the five-minute window expires.");
            var operatorInput = Task.Run(Console.ReadLine);
            await Task.WhenAny(operatorInput, Task.Delay(session.Remaining()));
            session.Disable();
            stage = "revocation";
            revokeAttempted = true;
            if (!await store.RevokeAsync(grantedId.Value, grantedRevision, Guid.NewGuid(), TimeProvider.System, default)) throw new InvalidOperationException();
            await VerifyRevoked(store, snapshot.Identity);
            grantedId = null;
            stage = "post-revocation denial";
            var after = await GetStatus(browserCheck, snapshot.Cookie, "/api/v1/platform/garages");
            if (after is not (HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized)) throw new InvalidOperationException();
            Console.WriteLine("Assignment revoked; the next request was denied.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine("DEMO_STOP_STAGE=" + stage);
            Console.WriteLine("FAILURE_TYPE=" + ex.GetType().Name);
            Console.WriteLine(grantAttempted || recoveryAttempted
                ? "Demo stopped. An assignment may remain active; use the documented recovery procedure."
                : "Demo stopped before any grant or recovery was attempted.");
            return 1;
        }
        finally
        {
            session.Disable();
            if (grantedId is { } id && grantedRevision is { } revision && store is not null && !revokeAttempted)
            {
                try
                {
                    if (!await store.RevokeAsync(id, revision, Guid.NewGuid(), TimeProvider.System, default))
                        Console.WriteLine("Automatic revocation could not be confirmed. Follow the documented recovery procedure.");
                }
                catch { Console.WriteLine("Automatic revocation could not be confirmed. Follow the documented recovery procedure."); }
            }
            if (root is not null && Directory.Exists(root))
            {
                var temp = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                var full = Path.GetFullPath(root);
                if (full.StartsWith(temp, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(full).StartsWith("ac360-sql-demo-", StringComparison.Ordinal))
                    Directory.Delete(full, true);
            }
        }
    }

    private static string Required(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : throw new InvalidOperationException();

    private static async Task<(PlatformIdentityKey? Existing, DemoManifest Manifest)> VerifyFixture(DemoFactory factory)
    {
        await using var db = factory.CreateDbContext();
        var migrations = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        if (migrations.Length != 17 || migrations[^1] != "20261230044721_AddPlatformSessionFoundation" ||
            !migrations.SequenceEqual(db.Database.GetMigrations()) || db.Database.HasPendingModelChanges())
            throw new InvalidOperationException();
        var tenants = await db.Set<Tenant>().AsNoTracking().OrderBy(x => x.Code).ToArrayAsync();
        if (tenants.Length != 2 || tenants[0].Code != "PDEMO-NORTH" || tenants[0].Name != "Synthetic North" ||
            tenants[1].Code != "PDEMO-SOUTH" || tenants[1].Name != "Synthetic South" || tenants.Any(x => !x.IsActive)) throw new InvalidOperationException();
        var workshops = await db.Set<Workshop>().AsNoTracking().ToArrayAsync();
        if (workshops.Length != 2 || !workshops.Any(x => x.TenantId == tenants[0].Id && x.Code == "NORTH" && x.Name == "Synthetic North Workshop") ||
            !workshops.Any(x => x.TenantId == tenants[1].Id && x.Code == "SOUTH" && x.Name == "Synthetic South Workshop")) throw new InvalidOperationException();
        var customers = await db.Set<Customer>().IgnoreQueryFilters().AsNoTracking().ToArrayAsync();
        if (customers.Length != 2 || !customers.Any(x => x.TenantId == tenants[0].Id && x.Email == "north@example.test") ||
            !customers.Any(x => x.TenantId == tenants[1].Id && x.Email == "south@example.test")) throw new InvalidOperationException();
        var rows = await db.Set<PlatformAssignmentRecord>().AsNoTracking().ToArrayAsync();
        if (rows.Any(x => x.Issuer != DemoTarget.Issuer || x.Permission != (int)PlatformPermission.GarageDirectoryRead || x.Id == Guid.Empty)) throw new InvalidOperationException();
        foreach (var name in new[] { "synthetic-platform-subject", "synthetic-atomic-revoke" })
            if (rows.Count(x => x.SubjectId == name && !x.IsActive) != 1) throw new InvalidOperationException();
        if (rows.Count(x => x.SubjectId is not ("synthetic-platform-subject" or "synthetic-atomic-revoke")) > 1) throw new InvalidOperationException();
        var extra = rows.SingleOrDefault(x => x.SubjectId is not ("synthetic-platform-subject" or "synthetic-atomic-revoke"));
        var northWorkshop = workshops.Single(x => x.TenantId == tenants[0].Id);
        var southWorkshop = workshops.Single(x => x.TenantId == tenants[1].Id);
        var manifest = new DemoManifest(
            new(new(tenants[0].Id, tenants[0].Code, tenants[0].Name, tenants[0].IsActive), new(northWorkshop.Id, northWorkshop.Code, northWorkshop.Name)),
            new(new(tenants[1].Id, tenants[1].Code, tenants[1].Name, tenants[1].IsActive), new(southWorkshop.Id, southWorkshop.Code, southWorkshop.Name)));
        return (extra is null ? null : new PlatformIdentityKey(extra.Issuer, extra.SubjectId), manifest);
    }

    private static HttpClient LocalBrowserCheck()
    {
        var handler = new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false, UseCookies = false,
            ConnectCallback = async (context, ct) =>
            {
                if (context.DnsEndPoint.Host != "localhost" || context.DnsEndPoint.Port != 55643) throw new HttpRequestException();
                var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                try { await socket.ConnectAsync(new IPEndPoint(IPAddress.Loopback, 55643), ct); return new NetworkStream(socket, ownsSocket: true); }
                catch { socket.Dispose(); throw; }
            } };
        return new HttpClient(handler) { BaseAddress = new Uri("https://localhost:55643"), Timeout = TimeSpan.FromSeconds(10) };
    }

    private static async Task<HttpStatusCode> GetStatus(HttpClient client, string cookie, string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.TryAddWithoutValidation("Cookie", "__Host-AutoCare360-Platform=" + cookie);
        using var response = await client.SendAsync(request);
        return response.StatusCode;
    }

    private static async Task<bool> Revalidate(HttpClient client, DemoSession session, (PlatformIdentityKey Identity, string Cookie, int Validations) previous)
    {
        if (await GetStatus(client, previous.Cookie, "/api/v1/auth/platform/session") != HttpStatusCode.OK) return false;
        var now = session.Snapshot();
        return now is { } current && current.Identity == previous.Identity && current.Cookie == previous.Cookie && current.Validations > previous.Validations;
    }

    private static async Task VerifyRevoked(PlatformAssignmentStore store, PlatformIdentityKey identity)
    {
        var rows = await store.FindAsync(identity, PlatformPermission.GarageDirectoryRead, default);
        if (rows.Count != 1 || rows[0].IsActive || rows[0].Identity != identity) throw new InvalidOperationException();
    }
}
