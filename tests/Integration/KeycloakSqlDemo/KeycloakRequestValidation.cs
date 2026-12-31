using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using AutoCare360.Api.Security;
using AutoCare360.Application.ServiceRequests;
using AutoCare360.Application.RepairOrders;
using AutoCare360.Application.Estimates;
using AutoCare360.Domain.Estimates;
using AutoCare360.Application.Users;
using AutoCare360.Domain.Service;
using AutoCare360.Infrastructure.Persistence;
using AutoCare360.Infrastructure.Persistence.Repositories;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AutoCare360.KeycloakSqlDemo;

// Separate opt-in test executable mode. It cannot configure production policy.
internal static class KeycloakRequestValidation
{
    private const string ReferenceCatalog = "AutoCare360_PlatformDemo_Rerun_Integration";
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(75);
    private sealed record Manifest(Guid North, Guid South, Guid NorthCustomer, Guid NorthVehicle, Guid SouthCustomer);
    private sealed record Snapshot(HashSet<string> Requests, HashSet<string> History, HashSet<string> Orders, HashSet<string> Estimates,
        HashSet<string> EstimateRevisions, HashSet<string> EstimateEvents, HashSet<string> EstimateReplays, HashSet<string> Replays,
        HashSet<string> ConversionReplays, HashSet<string> OperationAudits, HashSet<string> AccessAudits);
    private sealed class Signals
    {
        internal readonly TaskCompletionSource<DatabaseBoundPlatformTicketStore.BoundSession> Observed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource<DatabaseBoundPlatformTicketStore.BoundSession> Denied = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Granted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource<Guid> Written = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Revoked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal Guid? RequestId;
        internal string? RequestVersion;
        internal string? CheckedInVersion;
        internal Guid? OrderId;
        internal EstimateDto? Estimate;
    }

    internal static async Task<int> RunAsync()
    {
        var stage = "read-only preflight";
        WebApplication? app = null;
        Process? browser = null;
        PlatformAssignmentStore? assignments = null;
        PlatformIdentityKey? expected = null;
        var grantCorrelation = Guid.NewGuid();
        var grantAttempted = false;
        var revoked = false;
        var signals = new Signals();
        KeycloakRequestFactory? sessionFactory = null;
        try
        {
            if (!OperatingSystem.IsWindows() || !string.Equals(Environment.MachineName, "MSI", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException();
            await VerifyMaster();
            expected = await ReadPreviouslyConfirmedIdentity();
            var manifest = await ReadManifest();
            var before = await ReadSnapshot();
            var options = new DbContextOptionsBuilder<AutoCare360DbContext>()
                .UseSqlServer(KeycloakRequestTarget.Connection(KeycloakRequestTarget.Catalog), sql => sql.MaxBatchSize(1))
                .AddInterceptors(new KeycloakRequestSqlGuard(), new KeycloakRequestCommandGuard(manifest.North, manifest.South)).Options;
            var factory = new KeycloakRequestFactory(options);
            sessionFactory = factory;
            assignments = new PlatformAssignmentStore(factory);
            if ((await assignments.FindAsync(expected, PlatformPermission.SuperAdministrator, default)).Count != 0) throw new InvalidOperationException();
            Console.WriteLine("KEYCLOAK_REQUEST_TARGET_AND_BASELINE=PASS");

            stage = "loopback host startup";
            using var certificate = X509CertificateLoader.LoadPkcs12FromFile(Required("AC360_CERTIFICATE"), Required("AC360_CERTIFICATE_PASSWORD"));
            var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            app = BuildHost(certificate, Required("AC360_CLIENT_SECRET"), options, factory, manifest, expected, signals, nonce);
            await app.StartAsync();
            var listeners = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Where(x => x.Port == 55643).ToArray();
            if (listeners.Length == 0 || listeners.Any(x => !IPAddress.IsLoopback(x.Address))) throw new InvalidOperationException();
            Console.WriteLine("KEYCLOAK_REQUEST_LOOPBACK_HOST=PASS");
            browser = StartBrowser(nonce);

            stage = "validated identity and denial";
            var bound = await signals.Denied.Task.WaitAsync(Deadline);
            if (bound.Identity != expected) throw new InvalidOperationException();
            if ((await assignments.FindAsync(expected, PlatformPermission.SuperAdministrator, default)).Count != 0) throw new InvalidOperationException();
            if (await new PlatformSessionStateStore(factory).FindLiveAsync(bound.Id, bound.Identity, TimeProvider.System, default) is null) throw new InvalidOperationException();
            Console.WriteLine("VALIDATED_CONFIRMED_IDENTITY_AND_PREGRANT_DENIAL=PASS");
            stage = "temporary assignment grant";
            grantAttempted = true;
            var granted = await assignments.GrantVersionedAsync(expected, PlatformAuthentication.KeycloakIssuer,
                PlatformPermission.SuperAdministrator, grantCorrelation, TimeProvider.System, default);
            if (!granted.IsActive) throw new InvalidOperationException();
            signals.Granted.TrySetResult();
            stage = "real browser service request";
            var requestId = await signals.Written.Task.WaitAsync(Deadline);
            stage = "temporary assignment revocation";
            revoked = await RevokeKnownGrant(factory, assignments, expected, grantCorrelation);
            if (!revoked) throw new InvalidOperationException();
            signals.Revoked.TrySetResult();
            await browser.WaitForExitAsync().WaitAsync(Deadline);
            var output = await browser.StandardOutput.ReadToEndAsync();
            _ = await browser.StandardError.ReadToEndAsync();
            if (browser.ExitCode != 0 || !output.Split('\n', StringSplitOptions.TrimEntries).Contains("KEYCLOAK_REQUEST_BROWSER=PASS")) throw new InvalidOperationException();
            stage = "post-run state verification";
            var after = await ReadSnapshot();
            if (!before.Requests.IsSubsetOf(after.Requests) || !before.History.IsSubsetOf(after.History) || !before.Orders.IsSubsetOf(after.Orders) ||
                !before.Estimates.IsSubsetOf(after.Estimates) || !before.EstimateRevisions.IsSubsetOf(after.EstimateRevisions) ||
                !before.EstimateEvents.IsSubsetOf(after.EstimateEvents) || !before.EstimateReplays.IsSubsetOf(after.EstimateReplays) ||
                !before.Replays.IsSubsetOf(after.Replays) || !before.ConversionReplays.IsSubsetOf(after.ConversionReplays) || !before.OperationAudits.IsSubsetOf(after.OperationAudits) ||
                !before.AccessAudits.IsSubsetOf(after.AccessAudits)) throw new InvalidOperationException();
            if (signals.OrderId is not { } orderId || signals.Estimate is not { } estimate) throw new InvalidOperationException();
            await VerifyResult(factory, manifest, bound, requestId, orderId, estimate.Id, expected);
            Console.WriteLine("REAL_KEYCLOAK_REQUEST_REPAIR_ESTIMATE_REPLAY_ISOLATION_AND_REVOCATION=PASS");
            Console.WriteLine("EXISTING_REPLAY_AND_AUDIT_HISTORY_PRESERVED=PASS");
            Console.WriteLine("TEMPORARY_ASSIGNMENT_INACTIVE=PASS");
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine("KEYCLOAK_REQUEST_STOP_STAGE=" + stage);
            Console.WriteLine("FAILURE_TYPE=" + ex.GetType().Name);
            for (Exception? current = ex; current is not null; current = current.InnerException)
                if (current is SqlException sql) { Console.WriteLine("SQL_ERROR_NUMBER=" + sql.Number); break; }
            return 1;
        }
        finally
        {
            if (browser is { HasExited: false }) { try { browser.Kill(true); } catch { } }
            browser?.Dispose();
            if (app is not null)
            {
                try { using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(3)); await app.StopAsync(stop.Token); }
                catch { /* Proceed to assignment cleanup even if the host was interrupted. */ }
            }
            if (grantAttempted && !revoked && assignments is not null && expected is not null)
            {
                try
                {
                    var options = new DbContextOptionsBuilder<AutoCare360DbContext>()
                        .UseSqlServer(KeycloakRequestTarget.Connection(KeycloakRequestTarget.Catalog), sql => sql.MaxBatchSize(1))
                        .AddInterceptors(new KeycloakRequestSqlGuard(), new KeycloakRequestCommandGuard(Guid.NewGuid())).Options;
                    var factory = new KeycloakRequestFactory(options);
                    revoked = await RevokeKnownGrant(factory, assignments, expected, grantCorrelation, allowMissing: true);
                    Console.WriteLine(revoked ? "FAILURE_CLEANUP_NO_ACTIVE_TEMP_ASSIGNMENT=PASS" : "FAILURE_CLEANUP_STATE_UNCERTAIN");
                }
                catch { Console.WriteLine("FAILURE_CLEANUP_STATE_UNCERTAIN"); }
            }
            if (signals.Observed.Task.IsCompletedSuccessfully && sessionFactory is not null)
            {
                try
                {
                    var bound = signals.Observed.Task.Result;
                    var sessions = new PlatformSessionStateStore(sessionFactory);
                    var live = await sessions.FindLiveAsync(bound.Id, bound.Identity, TimeProvider.System, default);
                    if (live is not null && !await sessions.RevokeAsync(bound.Id, live.Value.Revision, Guid.NewGuid(), TimeProvider.System, default))
                        Console.WriteLine("SESSION_CLEANUP_STATE_UNCERTAIN");
                }
                catch { Console.WriteLine("SESSION_CLEANUP_STATE_UNCERTAIN"); }
            }
            if (app is not null) await app.DisposeAsync();
        }
    }

    private static string Required(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : throw new InvalidOperationException();

    private static async Task VerifyMaster()
    {
        await using var connection = new SqlConnection(KeycloakRequestTarget.Connection("master"));
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT CONCAT(CONVERT(nvarchar(128),SERVERPROPERTY('MachineName')),'|',CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName')),'|',DB_NAME()), CONVERT(int,HAS_PERMS_BY_NAME(NULL,NULL,'VIEW ANY DATABASE')), DB_ID(N'AutoCare360_KeycloakFinal33_Integration')";
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync() || reader.GetString(0) != "MSI|SQLEXPRESS|master" || reader.IsDBNull(1) || reader.GetInt32(1) != 1 || reader.IsDBNull(2)) throw new InvalidOperationException();
    }

    private static async Task<PlatformIdentityKey> ReadPreviouslyConfirmedIdentity()
    {
        var cs = new SqlConnectionStringBuilder { DataSource = KeycloakRequestTarget.Server, InitialCatalog = ReferenceCatalog,
            IntegratedSecurity = true, Encrypt = true, TrustServerCertificate = true }.ConnectionString;
        await using var connection = new SqlConnection(cs);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT CONCAT(CONVERT(nvarchar(128),SERVERPROPERTY('MachineName')),'|',CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName')),'|',DB_NAME()); SELECT Issuer, SubjectId, IsActive, Permission FROM dbo.PlatformAccessAssignments WHERE SubjectId NOT IN (N'synthetic-platform-subject',N'synthetic-atomic-revoke')";
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync() || reader.GetString(0) != "MSI|SQLEXPRESS|" + ReferenceCatalog || !await reader.NextResultAsync() || !await reader.ReadAsync()) throw new InvalidOperationException();
        var identity = new PlatformIdentityKey(reader.GetString(0), reader.GetString(1));
        if (identity.Issuer != PlatformAuthentication.KeycloakIssuer || reader.GetBoolean(2) || reader.GetInt32(3) != (int)PlatformPermission.GarageDirectoryRead || await reader.ReadAsync()) throw new InvalidOperationException();
        return identity;
    }

    private static async Task<Manifest> ReadManifest()
    {
        await using var connection = new SqlConnection(KeycloakRequestTarget.Connection(KeycloakRequestTarget.Catalog));
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT CONCAT(CONVERT(nvarchar(128),SERVERPROPERTY('MachineName')),'|',CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName')),'|',DB_NAME()), (SELECT COUNT(*) FROM dbo.__EFMigrationsHistory), (SELECT COUNT(*) FROM dbo.Tenants), (SELECT COUNT(*) FROM dbo.Customers), (SELECT COUNT(*) FROM dbo.Vehicles), (SELECT COUNT(*) FROM dbo.ServiceRequests), (SELECT COUNT(*) FROM dbo.ServiceRequestReplays), (SELECT COUNT(*) FROM dbo.PlatformAccessAssignments WHERE IsActive=1), (SELECT COUNT(*) FROM dbo.PlatformAccessAssignments WHERE IsActive=0), (SELECT COUNT(*) FROM dbo.PlatformSessions WHERE RevokedAt IS NULL), (SELECT COUNT(*) FROM dbo.PlatformOperationAuditEvents), (SELECT COUNT(*) FROM dbo.__EFMigrationsHistory WHERE MigrationId=N'20261231033700_AddPlatformReadAudits'), (SELECT COUNT(*) FROM dbo.RepairOrders), (SELECT COUNT(*) FROM dbo.RepairOrderConversionReplays), (SELECT COUNT(*) FROM dbo.Estimates), (SELECT COUNT(*) FROM dbo.EstimateReplays), (SELECT CONVERT(int,HAS_PERMS_BY_NAME(NULL,NULL,'VIEW SERVER STATE'))), (SELECT COUNT(*) FROM sys.dm_exec_sessions WHERE database_id=DB_ID() AND session_id<>@@SPID), (SELECT COUNT(*) FROM sys.dm_exec_requests WHERE database_id=DB_ID() AND session_id<>@@SPID); SELECT MigrationId FROM dbo.__EFMigrationsHistory ORDER BY MigrationId; SELECT n.Id,s.Id,nc.Id,nv.Id,sc.Id FROM dbo.Tenants n CROSS JOIN dbo.Tenants s JOIN dbo.Customers nc ON nc.TenantId=n.Id AND nc.Email=N'north@example.test' JOIN dbo.Vehicles nv ON nv.TenantId=n.Id AND nv.CustomerId=nc.Id AND nv.RegistrationNumber=N'SYNTH-001' JOIN dbo.Customers sc ON sc.TenantId=s.Id AND sc.Email=N'south@example.test' WHERE n.Code=N'PDEMO-NORTH' AND s.Code=N'PDEMO-SOUTH' AND n.IsActive=1 AND s.IsActive=1";
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync() || reader.GetString(0) != "MSI|SQLEXPRESS|" + KeycloakRequestTarget.Catalog ||
            reader.GetInt32(1) != 33 || reader.GetInt32(2) != 3 || reader.GetInt32(3) != 2 || reader.GetInt32(4) != 2 ||
            reader.GetInt32(5) != 16 || reader.GetInt32(6) != 17 || reader.GetInt32(7) != 0 || reader.GetInt32(8) != 8 ||
            reader.GetInt32(9) != 0 || reader.GetInt32(10) != 119 || reader.GetInt32(11) != 1 || reader.GetInt32(12) != 10 ||
            reader.GetInt32(13) != 11 || reader.GetInt32(14) != 6 || reader.GetInt32(15) != 8 || reader.IsDBNull(16) ||
            reader.GetInt32(16) != 1 || reader.GetInt32(17) != 0 || reader.GetInt32(18) != 0 || !await reader.NextResultAsync()) throw new InvalidOperationException();
        var actualMigrations = new List<string>();
        while (await reader.ReadAsync()) actualMigrations.Add(reader.GetString(0));
        await using var model = new AutoCare360DbContext(new DbContextOptionsBuilder<AutoCare360DbContext>()
            .UseSqlServer(KeycloakRequestTarget.Connection(KeycloakRequestTarget.Catalog)).Options);
        if (!actualMigrations.SequenceEqual(model.Database.GetMigrations()) || model.Database.HasPendingModelChanges() ||
            !await reader.NextResultAsync() || !await reader.ReadAsync()) throw new InvalidOperationException();
        var result = new Manifest(reader.GetGuid(0), reader.GetGuid(1), reader.GetGuid(2), reader.GetGuid(3), reader.GetGuid(4));
        if (await reader.ReadAsync()) throw new InvalidOperationException();
        return result;
    }

    private static async Task<Snapshot> ReadSnapshot()
    {
        await using var connection = new SqlConnection(KeycloakRequestTarget.Connection(KeycloakRequestTarget.Catalog));
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM dbo.ServiceRequests; SELECT * FROM dbo.ServiceRequestHistory; SELECT * FROM dbo.RepairOrders; SELECT * FROM dbo.Estimates; SELECT * FROM dbo.EstimateRevisions; SELECT * FROM dbo.EstimateEvents; SELECT * FROM dbo.EstimateReplays; SELECT * FROM dbo.ServiceRequestReplays; SELECT * FROM dbo.RepairOrderConversionReplays; SELECT * FROM dbo.PlatformOperationAuditEvents; SELECT * FROM dbo.PlatformAccessAuditEvents";
        await using var reader = await command.ExecuteReaderAsync();
        var requests = await Rows(reader); if (!await reader.NextResultAsync()) throw new InvalidOperationException();
        var history = await Rows(reader); if (!await reader.NextResultAsync()) throw new InvalidOperationException();
        var orders = await Rows(reader); if (!await reader.NextResultAsync()) throw new InvalidOperationException();
        var estimates = await Rows(reader); if (!await reader.NextResultAsync()) throw new InvalidOperationException();
        var revisions = await Rows(reader); if (!await reader.NextResultAsync()) throw new InvalidOperationException();
        var events = await Rows(reader); if (!await reader.NextResultAsync()) throw new InvalidOperationException();
        var estimateReplays = await Rows(reader); if (!await reader.NextResultAsync()) throw new InvalidOperationException();
        var replays = await Rows(reader); if (!await reader.NextResultAsync()) throw new InvalidOperationException();
        var conversions = await Rows(reader); if (!await reader.NextResultAsync()) throw new InvalidOperationException();
        var operations = await Rows(reader); if (!await reader.NextResultAsync()) throw new InvalidOperationException();
        return new(requests, history, orders, estimates, revisions, events, estimateReplays, replays, conversions, operations, await Rows(reader));
    }
    private static async Task<HashSet<string>> Rows(SqlDataReader reader)
    {
        var rows = new HashSet<string>(StringComparer.Ordinal);
        while (await reader.ReadAsync())
        {
            var values = new object[reader.FieldCount]; reader.GetValues(values);
            if (!rows.Add(JsonSerializer.Serialize(values))) throw new InvalidOperationException();
        }
        return rows;
    }

    private static async Task<bool> RevokeKnownGrant(KeycloakRequestFactory factory, PlatformAssignmentStore store, PlatformIdentityKey identity, Guid correlation, bool allowMissing = false)
    {
        var matches = await store.FindAsync(identity, PlatformPermission.SuperAdministrator, default);
        await using var db = factory.CreateDbContext();
        var grants = await db.Set<PlatformAuditRecord>().AsNoTracking().Where(x => x.CorrelationId == correlation && x.Action == (int)PlatformAuditAction.AssignmentGranted)
            .Select(x => x.AssignmentId).Take(2).ToArrayAsync();
        var decision = KeycloakRequestCleanup.Decide(identity, matches, grants, allowMissing);
        if (decision == RequestCleanupDecision.NoGrant) return true;
        if (decision == RequestCleanupDecision.Uncertain) return false;
        if (decision == RequestCleanupDecision.Revoke && !await store.RevokeAsync(matches[0].Id, matches[0].Revision!, Guid.NewGuid(), TimeProvider.System, default)) return false;
        var after = await store.FindAsync(identity, PlatformPermission.SuperAdministrator, default);
        return after.Count == 1 && !after[0].IsActive && await db.Set<PlatformAuditRecord>().CountAsync(x => x.AssignmentId == matches[0].Id && x.Action == (int)PlatformAuditAction.AssignmentRevoked) == 1;
    }

    private static async Task VerifyResult(KeycloakRequestFactory factory, Manifest manifest, DatabaseBoundPlatformTicketStore.BoundSession bound, Guid requestId, Guid orderId, Guid estimateId, PlatformIdentityKey identity)
    {
        await using var db = factory.CreateDbContext();
        var rows = await db.Set<PlatformOperationAuditRecord>().IgnoreQueryFilters().AsNoTracking().Where(x => x.TargetId == requestId && x.SessionId == bound.Id).ToArrayAsync();
        if (rows.Length != 3 || rows.Any(x => x.TenantId != manifest.North) || rows.Select(x => x.ActorId).Distinct().Count() != 1 ||
            rows.Count(x => x.Operation == PlatformOperationAuditCodes.ServiceRequestCreated) != 1 || rows.Count(x => x.Operation == PlatformOperationAuditCodes.ServiceRequestCreateReplayed) != 1 ||
            rows.Count(x => x.Operation == PlatformOperationAuditCodes.ServiceRequestCheckedIn) != 1)
            throw new InvalidOperationException();
        var actor = await db.Set<GarageActorRecord>().IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.TenantId == manifest.North && x.Id == rows[0].ActorId);
        var assignment = await db.Set<PlatformAssignmentRecord>().AsNoTracking().SingleAsync(x => x.Id == actor.PlatformAssignmentId);
        var request = await db.ServiceRequests.IgnoreQueryFilters().AsNoTracking().Include(x => x.History).SingleAsync(x => x.Id == requestId);
        var order = await db.Set<RepairOrder>().IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.Id == orderId);
        var orderAudits = await db.Set<PlatformOperationAuditRecord>().IgnoreQueryFilters().AsNoTracking().Where(x => x.TargetId == orderId && x.SessionId == bound.Id).ToArrayAsync();
        var estimate = await db.Set<Estimate>().IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.Id == estimateId);
        var revisions = await db.Set<EstimateRevision>().AsNoTracking().Where(x => x.TenantId == manifest.North && x.EstimateId == estimateId).ToArrayAsync();
        var events = await db.Set<EstimateEvent>().AsNoTracking().Where(x => x.TenantId == manifest.North && x.EstimateId == estimateId).ToArrayAsync();
        var estimateAudits = await db.Set<PlatformOperationAuditRecord>().IgnoreQueryFilters().AsNoTracking().Where(x => x.TargetId == estimateId && x.SessionId == bound.Id).ToArrayAsync();
        if (actor.Kind != 2 || actor.EmployeeId is not null || assignment.IsActive || assignment.Issuer != identity.Issuer || assignment.SubjectId != identity.SubjectId ||
            request.TenantId != manifest.North || request.CreatedById != actor.Id || request.UpdatedById != actor.Id || request.Status != ServiceRequestStatus.Converted ||
            request.History.Count != 3 || request.History.Any(x => x.ActorId != actor.Id) || order.TenantId != manifest.North || order.SourceRequestId != requestId ||
            order.CreatedById != actor.Id || orderAudits.Length != 2 || orderAudits.Any(x => x.ActorId != actor.Id || x.TenantId != manifest.North) ||
            orderAudits.Count(x => x.Operation == PlatformOperationAuditCodes.RepairOrderConverted) != 1 ||
            orderAudits.Count(x => x.Operation == PlatformOperationAuditCodes.RepairOrderConversionReplayed) != 1 ||
            estimate.TenantId != manifest.North || estimate.RepairOrderId != orderId || estimate.CreatedById != actor.Id || estimate.Status != EstimateStatus.Approved ||
            revisions.Length != 1 || revisions[0].CreatedById != actor.Id || events.Length != 4 || events.Any(x => x.ActorId != actor.Id) ||
            estimateAudits.Length != 5 || estimateAudits.Any(x => x.ActorId != actor.Id || x.TenantId != manifest.North) ||
            new[] { PlatformOperationAuditCodes.EstimateCreated, PlatformOperationAuditCodes.EstimateCreateReplayed, PlatformOperationAuditCodes.EstimateDrafted,
                PlatformOperationAuditCodes.EstimateSubmitted, PlatformOperationAuditCodes.EstimateApproved }.Any(code => estimateAudits.Count(x => x.Operation == code) != 1))
            throw new InvalidOperationException();
    }

    private static WebApplication BuildHost(X509Certificate2 certificate, string secret, DbContextOptions<AutoCare360DbContext> options,
        KeycloakRequestFactory factory, Manifest manifest, PlatformIdentityKey expected, Signals signals, string nonce)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["PlatformIdentity:Provider"] = "Keycloak", ["PlatformIdentity:ClientId"] = PlatformAuthentication.KeycloakClientId,
            ["PlatformIdentity:ClientSecret"] = secret
        });
        builder.WebHost.ConfigureKestrel(server => server.ListenLocalhost(55643, listen => listen.UseHttps(certificate)));
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddAntiforgery(options =>
        {
            options.Cookie.Name = "__Host-AutoCare360-Antiforgery";
            options.Cookie.Path = "/";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.HeaderName = "X-XSRF-TOKEN";
            options.SuppressReadingTokenFromFormBody = true;
        });
        builder.Services.AddSingleton<IAntiforgeryAdditionalDataProvider, PlatformAntiforgeryAdditionalData>();
        builder.AddLocalPlatformSignIn();
        builder.Services.PostConfigure<CookieAuthenticationOptions>(PlatformAuthentication.CookieScheme, cookie =>
            cookie.SessionStore = new DatabaseBoundPlatformTicketStore(new LocalPlatformTicketStore(TimeProvider.System),
                new PlatformSessionStateStore(factory), TimeProvider.System));
        var selection = new PlatformGarageSelectionCoordinator(new PlatformGarageSelectionStore(options, TimeProvider.System), TimeProvider.System);
        var creator = new PlatformServiceRequestCreator(options, TimeProvider.System);
        var checkIn = new PlatformServiceRequestCheckIn(options, TimeProvider.System);
        var converter = new PlatformRepairOrderConverter(options, TimeProvider.System);
        var estimates = new PlatformEstimateOperations(options, TimeProvider.System, new SyntheticPricing());
        var request = new CreateServiceRequest(manifest.NorthCustomer, manifest.NorthVehicle,
            new IntakeDetails(RequestType.Diagnostic, RequestSource.WalkIn, RequestPriority.Normal,
                "Synthetic Keycloak request", [], null, null, null));
        const string key = "synthetic-keycloak-request-key";
        var app = builder.Build();
        app.Use(async (http, next) =>
        {
            static bool Loopback(IPAddress? address) => address is not null && IPAddress.IsLoopback(address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address);
            if (!http.Request.IsHttps || http.Request.Host.Host != "localhost" || http.Request.Host.Port != 55643 ||
                !Loopback(http.Connection.LocalIpAddress) || !Loopback(http.Connection.RemoteIpAddress)) { http.Response.StatusCode = 403; return; }
            if (http.Request.Path.StartsWithSegments("/fixture"))
            {
                var supplied = http.Request.Headers["X-Test-Nonce"].ToString();
                if (supplied.Length != nonce.Length || !CryptographicOperations.FixedTimeEquals(System.Text.Encoding.ASCII.GetBytes(supplied), System.Text.Encoding.ASCII.GetBytes(nonce)))
                { http.Response.StatusCode = 403; return; }
                if (http.Request.Method == "POST" && !await PlatformAntiforgery.ValidateAsync(http, http.RequestServices.GetRequiredService<IAntiforgery>()))
                { http.Response.StatusCode = 400; return; }
            }
            await next(http);
        });
        app.UseAuthentication();
        app.MapGet("/api/v1/auth/platform/sign-in", () => Results.Challenge(new AuthenticationProperties
            { RedirectUri = "/api/v1/auth/platform/session" }, [PlatformAuthentication.OidcScheme]));
        app.MapGet("/api/v1/auth/platform/session", async (HttpContext http) =>
        {
            if (!(await http.AuthenticateAsync(PlatformAuthentication.CookieScheme)).Succeeded ||
                http.Items[DatabaseBoundPlatformTicketStore.Current] is not DatabaseBoundPlatformTicketStore.BoundSession bound) return Results.Unauthorized();
            signals.Observed.TrySetResult(bound);
            return Results.Ok(new { authenticated = true });
        });
        app.MapGet("/fixture/csrf", async (HttpContext http, IAntiforgery antiforgery) =>
            await PlatformAntiforgery.IssueAsync(http, antiforgery) ? Results.NoContent() : Results.Unauthorized());
        app.MapPost("/fixture/denied", async (HttpContext http) =>
        {
            var result = await http.AuthenticateAsync(PlatformAuthentication.CookieScheme);
            if (!result.Succeeded || http.Items[DatabaseBoundPlatformTicketStore.Current] is not DatabaseBoundPlatformTicketStore.BoundSession bound ||
                bound.Identity != expected || await selection.SelectAsync(http, manifest.North, http.RequestAborted)) return Results.StatusCode(403);
            signals.Denied.TrySetResult(bound);
            return Results.NoContent();
        });
        app.MapGet("/fixture/wait-grant", async () => { await signals.Granted.Task.WaitAsync(Deadline); return Results.NoContent(); });
        app.MapPost("/fixture/select", async (HttpContext http) =>
            await selection.SelectAsync(http, manifest.North, http.RequestAborted) ? Results.NoContent() : Results.StatusCode(403));
        app.MapPost("/fixture/select-south", async (HttpContext http) =>
            await selection.SelectAsync(http, manifest.South, http.RequestAborted) ? Results.NoContent() : Results.StatusCode(403));
        async Task<IResult> Create(HttpContext http, CreateServiceRequest input, string requestKey, bool replay)
        {
            try
            {
                ServiceRequestDto? result = null;
                var allowed = await selection.WithSelectedGarageAsync(http, async (bound, chosen, ct) =>
                {
                    if (bound.Identity != expected) return false;
                    result = await creator.CreateAsync(bound.Id, bound.Identity, chosen, input, requestKey, Guid.NewGuid(), ct);
                    return result is not null;
                }, http.RequestAborted);
                if (!allowed || result is null) return Results.StatusCode(403);
                if (replay && result.Id != signals.RequestId || !replay && signals.RequestId is not null) return Results.StatusCode(409);
                signals.RequestId = result.Id;
                if (!replay) signals.RequestVersion = result.Version;
                return Results.NoContent();
            }
            catch (ServiceRequestValidationException) { return Results.StatusCode(400); }
            catch (ServiceRequestConflictException) { return Results.StatusCode(409); }
            catch (ServiceRequestNotFoundException) { return Results.StatusCode(404); }
        }
        app.MapPost("/fixture/create", (Delegate)((HttpContext http) => Create(http, request, key, false)));
        app.MapPost("/fixture/replay", (Delegate)((HttpContext http) => Create(http, request, key, true)));
        app.MapPost("/fixture/cross", (Delegate)((HttpContext http) => Create(http, request with { CustomerId = manifest.SouthCustomer }, "synthetic-keycloak-cross-key", true)));
        app.MapPost("/fixture/invalid", (Delegate)((HttpContext http) => Create(http, request, "bad", true)));
        app.MapPost("/fixture/conflict", (Delegate)((HttpContext http) => Create(http, request with { Details = request.Details with { ReportedConcerns = "Different synthetic concern" } }, key, true)));
        app.MapPost("/fixture/check-in", async (HttpContext http) =>
        {
            try
            {
                if (signals.RequestId is not { } id || signals.RequestVersion is not { } version) return Results.StatusCode(403);
                ServiceRequestDto? result = null;
                var allowed = await selection.WithSelectedGarageAsync(http, async (bound, chosen, ct) =>
                {
                    if (bound.Identity != expected) return false;
                    result = await checkIn.CheckInAsync(bound.Id, bound.Identity, chosen, id, version, Guid.NewGuid(), ct);
                    return result is not null;
                }, http.RequestAborted);
                if (!allowed || result is null) return Results.StatusCode(403);
                signals.CheckedInVersion = result.Version;
                return Results.NoContent();
            }
            catch (ServiceRequestValidationException) { return Results.StatusCode(400); }
            catch (ServiceRequestConflictException) { return Results.StatusCode(409); }
            catch (ServiceRequestStateException) { return Results.StatusCode(409); }
            catch (ServiceRequestNotFoundException) { return Results.StatusCode(404); }
        });
        async Task<IResult> Convert(HttpContext http, bool replay)
        {
            try
            {
                if (signals.RequestId is not { } id || signals.CheckedInVersion is not { } version) return Results.StatusCode(403);
                RepairOrderDto? result = null;
                var allowed = await selection.WithSelectedGarageAsync(http, async (bound, chosen, ct) =>
                {
                    if (bound.Identity != expected) return false;
                    result = await converter.ConvertAsync(bound.Id, bound.Identity, chosen, id, version,
                        "synthetic-keycloak-repair-key", Guid.NewGuid(), ct);
                    return result is not null;
                }, http.RequestAborted);
                if (!allowed || result is null) return Results.StatusCode(403);
                if (replay && result.Id != signals.OrderId || !replay && signals.OrderId is not null) return Results.StatusCode(409);
                signals.OrderId = result.Id;
                return Results.NoContent();
            }
            catch (ServiceRequestValidationException) { return Results.StatusCode(400); }
            catch (ServiceRequestConflictException) { return Results.StatusCode(409); }
            catch (ServiceRequestNotFoundException) { return Results.StatusCode(404); }
        }
        app.MapPost("/fixture/convert", (Delegate)((HttpContext http) => Convert(http, false)));
        app.MapPost("/fixture/convert-replay", (Delegate)((HttpContext http) => Convert(http, true)));
        async Task<IResult> Estimate(HttpContext http, string action)
        {
            try
            {
                if (signals.OrderId is not { } orderId) return Results.StatusCode(403);
                var draft = new EstimateDraft([new EstimateLineInput(EstimateLineType.Labor,
                    action == "draft" ? "Synthetic revised draft" : "Synthetic labor", 1, 100, 0)]);
                var current = signals.Estimate;
                EstimateCommand command = action switch
                {
                    "create" or "replay" => new("create", orderId, null, draft, Key: "synthetic-keycloak-estimate-key"),
                    "draft" when current is not null => new("draft", current.Id, current.Version, draft),
                    "submit" when current is not null => new("submit", current.Id, current.Version, null),
                    "approve" when current is not null => new("approve", current.Id, current.Version, null, current.CurrentRevision.Id,
                        Evidence: new ConsentEvidence("SYNTHETIC-CONSENT", "InPerson", DateTime.UtcNow)),
                    _ => throw new InvalidOperationException()
                };
                EstimateDto? result = null;
                var allowed = await selection.WithSelectedGarageAsync(http, async (bound, chosen, ct) =>
                {
                    if (bound.Identity != expected) return false;
                    result = await estimates.ExecuteAsync(bound.Id, bound.Identity, chosen, command, Guid.NewGuid(), ct);
                    return result is not null;
                }, http.RequestAborted);
                if (!allowed || result is null) return Results.StatusCode(403);
                if (action == "replay" && result.Id != current?.Id || action == "create" && current is not null) return Results.StatusCode(409);
                if (action != "replay") signals.Estimate = result;
                return Results.NoContent();
            }
            catch (EstimateValidationException) { return Results.StatusCode(400); }
            catch (EstimateConflictException) { return Results.StatusCode(409); }
            catch (EstimateNotFoundException) { return Results.StatusCode(404); }
            catch (EstimatePolicyUnavailableException) { return Results.StatusCode(503); }
        }
        app.MapPost("/fixture/estimate-create", (Delegate)((HttpContext http) => Estimate(http, "create")));
        app.MapPost("/fixture/estimate-replay", (Delegate)((HttpContext http) => Estimate(http, "replay")));
        app.MapPost("/fixture/estimate-draft", (Delegate)((HttpContext http) => Estimate(http, "draft")));
        app.MapPost("/fixture/estimate-submit", (Delegate)((HttpContext http) => Estimate(http, "submit")));
        app.MapPost("/fixture/estimate-approve", (Delegate)((HttpContext http) => Estimate(http, "approve")));
        app.MapPost("/fixture/done", async () =>
        {
            if (signals.RequestId is not { } id || signals.OrderId is null || signals.Estimate is null) return Results.StatusCode(403);
            signals.Written.TrySetResult(id);
            await signals.Revoked.Task.WaitAsync(Deadline);
            return Results.NoContent();
        });
        app.MapPost("/fixture/logout", async (HttpContext http) => { await http.SignOutAsync(PlatformAuthentication.CookieScheme); return Results.NoContent(); });
        return app;
    }

    private static Process StartBrowser(string nonce)
    {
        var start = new ProcessStartInfo("node") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        start.Environment.Remove("AC360_CLIENT_SECRET"); start.Environment.Remove("AC360_CERTIFICATE_PASSWORD");
        start.Environment["AC360_REQUEST_NONCE"] = nonce;
        start.ArgumentList.Add(Path.GetFullPath("tests/Integration/KeycloakSqlDemo/keycloak-request-browser.cjs"));
        return Process.Start(start) ?? throw new InvalidOperationException();
    }

    private sealed class SyntheticPricing : IEstimatePricingPolicies
    {
        public PricingPolicy Get(Guid tenant) => new("USD", 2, 0.08m, 0.2m, "synthetic");
    }
}
