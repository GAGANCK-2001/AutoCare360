using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using AutoCare360.Api.Controllers;
using AutoCare360.Api.Security;
using AutoCare360.Application.Tenancy;
using AutoCare360.Application.Users;
using AutoCare360.Domain.Customers;
using AutoCare360.Domain.Users;
using AutoCare360.Domain.WorkExecution;
using AutoCare360.Domain.Inventory;
using AutoCare360.Infrastructure.Persistence;
using AutoCare360.Infrastructure.Persistence.Repositories;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Options;

namespace AutoCare360.PlatformDemoValidation;

internal static class Program
{
    private const string Issuer = "https://localhost:8443/realms/autocare360";
    private static readonly PlatformIdentityKey Identity = new(Issuer, "synthetic-platform-subject");
    private static string phase = "preflight";
    private static bool creationAttempted;
    internal static void Stage(string value) => phase = value;

    private static async Task<int> Main(string[] args)
    {
        try
        {
            if (args is ["--verify-offline"]) return await OfflineChecks.RunAsync();
            if (args is ["--cleanup-history-negative"]) return await CleanupHistoryNegativeAsync(PlatformDemoTarget.PlatformHistoryNegativeCatalog);
            if (args is ["--cleanup-test-fixture"]) return await CleanupHistoryNegativeAsync(PlatformDemoTarget.PlatformCleanupCatalog);
            if (args is ["--cleanup-history-mismatch"]) return await CleanupHistoryNegativeAsync(PlatformDemoTarget.PlatformHistoryMismatchCatalog);
            if (args is ["--cleanup-stale-tab"]) return await CleanupHistoryNegativeAsync(PlatformDemoTarget.PlatformStaleTabCatalog);
            if (args is ["--cleanup-claim-ui"]) return await CleanupHistoryNegativeAsync(PlatformDemoTarget.PlatformClaimUiCatalog);
            phase = "validate fixed target arguments";
            var catalog = PlatformDemoTarget.CheckArguments(args, Environment.MachineName);
            phase = "validate migration model";
            await using (var model = new AutoCare360DbContext(new DbContextOptionsBuilder<AutoCare360DbContext>()
                .UseSqlServer(Connection(catalog)).Options))
            {
                var migrations = model.Database.GetMigrations().ToArray();
                Check(migrations.Length == 35 && migrations[^1] == "20261231081932_LinkPlatformInspectionAudit", "known migration set");
                Check(!model.Database.HasPendingModelChanges(), "migration model snapshot");
            }
            var masterString = Connection("master");
            Check(PlatformDemoTarget.IsConnectionAllowed(masterString, "master"), "master connection configuration");
            phase = "verify master and refuse an existing catalog";
            await using (var master = new SqlConnection(masterString))
            {
                await master.OpenAsync();
                await Guard.VerifyAsync(master, "master");
                await using var visibility = master.CreateCommand();
                visibility.CommandText = "SELECT CONVERT(int, HAS_PERMS_BY_NAME(NULL, NULL, 'VIEW ANY DATABASE'))";
                var visible = await visibility.ExecuteScalarAsync();
                await using var exists = master.CreateCommand();
                exists.CommandText = "SELECT IIF(DB_ID(@catalog) IS NULL, 0, 1)";
                exists.Parameters.AddWithValue("@catalog", catalog);
                var existing = await exists.ExecuteScalarAsync();
                Check(PlatformDemoTarget.CanCreateFresh(visible is int v ? v : null, existing is int e ? e : null), "catalog visibility and absence");
                phase = "create the fixed fresh catalog";
                await using var create = master.CreateCommand();
                create.CommandText = PlatformDemoTarget.CreateSql(catalog);
                creationAttempted = true;
                await create.ExecuteNonQueryAsync();
            }

            var fault = new AtomicityFault();
            var writeFault = new ServiceRequestWriteFault();
            var options = new DbContextOptionsBuilder<AutoCare360DbContext>()
                .UseSqlServer(Connection(catalog), sql => sql.MaxBatchSize(1))
                .AddInterceptors(new Guard(catalog), fault, writeFault).Options;
            var factory = new Factory(options);
            var fixtures = new SyntheticFixtures();
            var stagedEmployee = new UserAccount(fixtures.North.Id, "synthetic-staged-employee", "Synthetic Staged Employee");
            var lateEmployee = new UserAccount(fixtures.North.Id, "synthetic-late-employee", "Synthetic Late Employee");
            ServiceRequestMigrationChecks.Fixture historicalRequest;
            RepairOrderMigrationChecks.Fixture historicalRepair;
            EstimateMigrationChecks.Fixture historicalEstimate;
            phase = "apply baseline migrations and stage a synthetic employee";
            await using (var db = factory.CreateDbContext())
            {
                await db.Database.GetService<IMigrator>().MigrateAsync("20261229193402_AddPlatformAssignmentRowVersion");
                db.AddRange(fixtures.North, fixtures.South, stagedEmployee);
                await db.SaveChangesAsync();
                phase = "apply and verify the actor foundation migration";
                await db.Database.GetService<IMigrator>().MigrateAsync("20261230061233_AddPlatformSelectionAuditSession");
                db.Add(lateEmployee);
                await db.SaveChangesAsync();
                phase = "reconcile employees added after the earlier backfill";
                await db.Database.GetService<IMigrator>().MigrateAsync("20261230062732_MaintainEmployeeGarageActors");
                await fixtures.SeedAsync(options, async scoped => { await scoped.SaveChangesAsync(); }, tenantsAlreadySeeded: true);
                phase = "create employee service request before actor reference migration";
                historicalRequest = await ServiceRequestMigrationChecks.BeforeMigrationAsync(options, fixtures, stagedEmployee);
                phase = "apply service request actor reference migration";
                await db.Database.GetService<IMigrator>().MigrateAsync("20261230093053_AddPlatformServiceRequestAuditTarget");
                await ServiceRequestMigrationChecks.AfterMigrationAsync(options, fixtures, historicalRequest);
                phase = "create employee repair order before actor reference migration";
                historicalRepair = await RepairOrderMigrationChecks.BeforeMigrationAsync(options, fixtures, historicalRequest);
                phase = "apply repair order actor reference migration";
                await db.Database.GetService<IMigrator>().MigrateAsync("20261230102339_AddPlatformCheckInAuditCode");
                await RepairOrderMigrationChecks.AfterMigrationAsync(options, fixtures, historicalRepair);
                phase = "create employee estimate before actor reference migration";
                historicalEstimate = await EstimateMigrationChecks.BeforeMigrationAsync(options, fixtures, historicalRepair);
                phase = "apply estimate actor reference migration";
                await db.Database.GetService<IMigrator>().MigrateAsync("20261230144251_AddPlatformEstimateAuditCodes");
                Guid historicalWorkEventId;
                await using (var scoped = new AutoCare360DbContext(options, new TenantScope(fixtures.North.Id)))
                {
                    var workshop = await scoped.Set<Workshop>().SingleAsync(x => x.Code == "NORTH");
                    var work = new WorkExecution(fixtures.North.Id, historicalRepair.OrderId, workshop.Id);
                    var workEvent = new WorkEvent(fixtures.North.Id, work.Id, 1, stagedEmployee.Id,
                        "synthetic-history", null, DateTime.UtcNow);
                    scoped.AddRange(work, workEvent);
                    await scoped.SaveChangesAsync();
                    historicalWorkEventId = workEvent.Id;
                }
                phase = "apply work-event actor reference migration";
                await db.Database.GetService<IMigrator>().MigrateAsync("20261230151233_UseGarageActorsForWorkEvents");
                Guid historicalClaimId;
                await using (var scoped = new AutoCare360DbContext(options, new TenantScope(fixtures.North.Id)))
                {
                    var now = DateTime.UtcNow;
                    var claim = new AutoCare360.Domain.Claims.InsuranceClaim(fixtures.North.Id, historicalRepair.OrderId, 999,
                        "Synthetic historical claim", DateOnly.FromDateTime(now), "SYNTHETIC", now);
                    claim.Bind(historicalEstimate.Id, historicalEstimate.RevisionId);
                    claim.Submit(stagedEmployee.Id, false, now);
                    var evidence = new AutoCare360.Domain.Claims.DisclosureConsent("SYNTHETIC", "Estimate", historicalEstimate.RevisionId,
                        "InPerson", now, "SYNTHETIC-HISTORY");
                    scoped.AddRange(claim,
                        new AutoCare360.Domain.Claims.ClaimSubmission(fixtures.North.Id, claim.Id, historicalRepair.OrderId,
                            historicalEstimate.Id, historicalEstimate.RevisionId, 1, 100, "USD", evidence, stagedEmployee.Id, now),
                        new AutoCare360.Domain.Claims.InsuranceClaimEvent(fixtures.North.Id, claim.Id, 1, "submit", stagedEmployee.Id, now, null));
                    await scoped.SaveChangesAsync();
                    historicalClaimId = claim.Id;
                }
                phase = "apply claim actor reference migration";
                await db.Database.GetService<IMigrator>().MigrateAsync("20261230153841_UseGarageActorsForWorkExecution");
                var historicalStockAdjustmentId = Guid.NewGuid();
                await using (var scoped = new AutoCare360DbContext(options, new TenantScope(fixtures.North.Id)))
                {
                    var workshop = await scoped.Set<Workshop>().SingleAsync(x => x.Code == "NORTH");
                    var part = new StockPart(fixtures.North.Id, "SYNTHETIC-HISTORY", "Synthetic historic part", "each");
                    var location = new StockLocation(fixtures.North.Id, workshop.Id);
                    var balance = new StockBalance(fixtures.North.Id, part.Id, location.Id);
                    scoped.AddRange(part, location, balance);
                    await scoped.SaveChangesAsync();
                    var now = DateTime.UtcNow;
                    var version = Convert.ToBase64String(balance.RowVersion);
                    await scoped.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO [StockAdjustments] ([Id], [TenantId], [BalanceId], [Delta], [BalanceVersion], [Damaged], [Reason], [RequestedBy], [RequestedAtUtc], [ApprovedBy], [ApprovedAtUtc], [CreatedAtUtc]) VALUES ({historicalStockAdjustmentId}, {fixtures.North.Id}, {balance.Id}, {1m}, {version}, {false}, {"Synthetic historical adjustment"}, {stagedEmployee.Id}, {now}, {lateEmployee.Id}, {now}, {now})");
                }
                phase = "apply stock actor reference migration";
                await db.Database.MigrateAsync();
                Check(!db.Database.HasPendingModelChanges(), "migration snapshot");
                Check((await db.Database.GetPendingMigrationsAsync()).Count() == 0, "migrations complete");
                var applied = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
                Check(applied.Length == 35 && applied[^1] == "20261231081932_LinkPlatformInspectionAudit", "applied migration set");
                await using var verified = new AutoCare360DbContext(options, new TenantScope(fixtures.North.Id));
                Check(await verified.Set<WorkEvent>().AnyAsync(x => x.Id == historicalWorkEventId && x.ActorId == stagedEmployee.Id),
                    "employee work event history retained");
                await using var foreign = new AutoCare360DbContext(options, new TenantScope(fixtures.South.Id));
                Check(!await foreign.Set<WorkEvent>().AnyAsync(x => x.Id == historicalWorkEventId), "work event tenant isolation");
                var employeeClaim = await verified.Set<AutoCare360.Domain.Claims.InsuranceClaim>().SingleAsync(x => x.Id == historicalClaimId);
                Check(employeeClaim.SubmittedById == stagedEmployee.Id &&
                    await verified.Set<AutoCare360.Domain.Claims.ClaimSubmission>().AnyAsync(x => x.ClaimId == historicalClaimId && x.SubmittedById == stagedEmployee.Id),
                    "employee claim attribution retained");
                try { employeeClaim.Review(stagedEmployee.Id, DateTime.UtcNow); Check(false, "employee self-review accepted"); }
                catch (AutoCare360.Domain.Claims.ClaimConflictException) { }
                Check(!await foreign.Set<AutoCare360.Domain.Claims.InsuranceClaim>().AnyAsync(x => x.Id == historicalClaimId), "claim tenant isolation");
                var oldAdjustment = await verified.Set<StockAdjustment>().SingleAsync(x => x.Id == historicalStockAdjustmentId);
                Check(oldAdjustment.RequestedBy == stagedEmployee.Id && oldAdjustment.ApprovedBy == lateEmployee.Id &&
                    oldAdjustment.RequestedActorKind == 1 && oldAdjustment.ApprovedActorKind == 1,
                    "historical stock adjustment actor kinds backfilled");
                Check(!await foreign.Set<StockAdjustment>().AnyAsync(x => x.Id == historicalStockAdjustmentId), "stock adjustment tenant isolation");
            }
            await using (var northScope = new AutoCare360DbContext(options, new TenantScope(fixtures.North.Id)))
            {
                var actors = await northScope.Set<GarageActorRecord>().AsNoTracking().ToArrayAsync();
                Check(actors.Length == 2 && actors.All(x => x.Id == x.EmployeeId && x.Kind == 1 && x.PlatformAssignmentId is null) &&
                    actors.Select(x => x.Id).ToHashSet().SetEquals([stagedEmployee.Id, lateEmployee.Id]), "employee actor backfill and reconciliation");
            }
            await using (var southScope = new AutoCare360DbContext(options, new TenantScope(fixtures.South.Id)))
                Check(!await southScope.Set<GarageActorRecord>().AnyAsync(), "employee actor tenant isolation");
            await EstimateMigrationChecks.AfterMigrationAsync(options, fixtures, historicalEstimate);
            Console.WriteLine("MIGRATIONS_APPLIED=35; MODEL=PASS; EMPLOYEE_ACTOR_BACKFILL_AND_RECONCILIATION=PASS; SERVICE_REQUEST_HISTORY_AND_REPLAY=PASS; REPAIR_ORDER_HISTORY_AND_REPLAY=PASS; ESTIMATE_HISTORY_AND_REPLAY=PASS");

            phase = "create synthetic tenant fixtures";
            var north = fixtures.North; var south = fixtures.South;
            var northCustomer = fixtures.NorthCustomer; var southCustomer = fixtures.SouthCustomer;
            await using (var db = new AutoCare360DbContext(options, new TenantScope(north.Id)))
            {
                var visible = await db.Customers.AsNoTracking().Select(c => c.Id).ToArrayAsync();
                Check(visible.SequenceEqual([northCustomer.Id]), "north tenant filter");
            }
            await using (var db = new AutoCare360DbContext(options, new TenantScope(south.Id)))
            {
                var visible = await db.Customers.AsNoTracking().Select(c => c.Id).ToArrayAsync();
                Check(visible.SequenceEqual([southCustomer.Id]), "south tenant filter");
            }
            Console.WriteLine("SYNTHETIC_TENANT_BOUNDARIES=PASS");

            phase = "exercise actual assignment store and test-only HTTP policy";
            var store = new PlatformAssignmentStore(factory);
            await using var host = await TestHttp.StartAsync(factory, store, Identity);
            using var browser = host.GetTestClient();
            browser.DefaultRequestHeaders.Add("X-Synthetic-Identity", "platform");
            Check((await browser.GetAsync("/api/v1/platform/garages")).StatusCode == HttpStatusCode.Forbidden, "unassigned denial");
            var grantId = await store.GrantAsync(Identity, Issuer, Guid.NewGuid(), TimeProvider.System, default);
            var page = await browser.GetFromJsonAsync<PlatformGaragePage>("/api/v1/platform/garages?pageNumber=1&pageSize=10");
            Check(page is { TotalCount: 2 } && page.Items.Select(x => x.Id).ToHashSet().SetEquals([north.Id, south.Id]), "authorized list");
            var detail = await browser.GetFromJsonAsync<PlatformGarageDetail>($"/api/v1/platform/garages/{north.Id}?pageNumber=1&pageSize=10");
            Check(detail?.Workshops.TotalCount == 1 && detail.Workshops.Items.Single().Code == "NORTH", "workshop tenant boundary");
            browser.DefaultRequestHeaders.Remove("X-Synthetic-Identity");
            browser.DefaultRequestHeaders.Add("X-Synthetic-Identity", "other");
            Check((await browser.GetAsync("/api/v1/platform/garages")).StatusCode == HttpStatusCode.Forbidden, "other subject denial");
            browser.DefaultRequestHeaders.Remove("X-Synthetic-Identity");
            browser.DefaultRequestHeaders.Add("X-Synthetic-Identity", "employee");
            Check((await browser.GetAsync("/fixture/employee")).StatusCode == HttpStatusCode.NoContent, "synthetic employee authenticated");
            Check((await browser.GetAsync("/api/v1/platform/garages")).StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden, "employee denial");
            browser.DefaultRequestHeaders.Remove("X-Synthetic-Identity");
            browser.DefaultRequestHeaders.Add("X-Synthetic-Identity", "platform");
            await MustRejectDuplicate(() => store.GrantAsync(Identity, Issuer, Guid.NewGuid(), TimeProvider.System, default));
            var activeRevision = (await store.FindAsync(Identity, PlatformPermission.GarageDirectoryRead, default)).Single().Revision!;
            Check(await store.RevokeAsync(grantId, activeRevision, Guid.NewGuid(), TimeProvider.System, default), "revoke");
            Check((await browser.GetAsync("/api/v1/platform/garages")).StatusCode == HttpStatusCode.Forbidden, "revoked denial");
            await MustRejectDuplicate(() => store.GrantAsync(Identity, Issuer, Guid.NewGuid(), TimeProvider.System, default));
            var rows = await store.FindAsync(Identity, PlatformPermission.GarageDirectoryRead, default);
            Check(rows.Count == 1 && !rows[0].IsActive, "inactive record retained");
            await using (var db = factory.CreateDbContext())
            {
                var audit = await db.Set<PlatformAuditRecord>().AsNoTracking().ToArrayAsync();
                Check(audit.Count(x => x.Action == (int)PlatformAuditAction.AssignmentGranted && x.AssignmentId == grantId) == 1 &&
                      audit.Count(x => x.Action == (int)PlatformAuditAction.AssignmentRevoked && x.AssignmentId == grantId) == 1 &&
                      audit.Any(x => x.Action == (int)PlatformAuditAction.DirectoryAssignmentEvaluation && x.Outcome == (int)PlatformAuditOutcome.Eligible) &&
                      audit.Any(x => x.Action == (int)PlatformAuditAction.DirectoryAssignmentEvaluation && x.Outcome == (int)PlatformAuditOutcome.Ineligible), "audit persistence");
            }
            Console.WriteLine("ASSIGNMENT_HTTP_REVOCATION_AUDIT=PASS");

            phase = "test transactional failure and concurrency";
            await AtomicityChecks.RunAsync(factory, store, fault, Issuer);
            Console.WriteLine("LIFECYCLE_ATOMICITY_AND_CONCURRENCY=PASS");
            phase = "verify synthetic actor attribution and isolation";
            await ActorFoundationChecks.RunAsync(options, factory, store, fault, fixtures, stagedEmployee, Issuer);
            Console.WriteLine("ACTOR_ATTRIBUTION_ISOLATION_AND_ROLLBACK=PASS");
            phase = "verify synthetic session state and locking";
            await SessionFoundationChecks.RunAsync(options, factory, store, fault, fixtures, Issuer);
            Console.WriteLine("SESSION_STATE_LOCKING_AND_AUDIT_ROLLBACK=PASS");
            phase = "verify OIDC ticket bound to SQL session state";
            await TicketBindingChecks.RunAsync(factory, options, fixtures, store, historicalRequest, writeFault);
            Console.WriteLine("SYNTHETIC_OIDC_SQL_TICKET_BINDING=PASS");
            phase = "verify synthetic employee actor creation and rollback";
            await EmployeeActorChecks.RunAsync(options, factory, fixtures);
            Console.WriteLine("EMPLOYEE_ACTOR_CREATION_AND_ROLLBACK=PASS");
            if (catalog == PlatformDemoTarget.PlatformCleanupCatalog)
            {
                phase = "stage synthetic cleanup regression";
                var cleanupIdentity = new PlatformIdentityKey(Issuer, "synthetic-oidc-ticket-subject");
                var prior = (await store.FindAsync(cleanupIdentity, PlatformPermission.SuperAdministrator, default)).Single();
                Check(!prior.IsActive && prior.Revision is not null, "cleanup test inactive baseline");
                var reactivated = await store.ReactivateVersionedAsync(prior.Id, cleanupIdentity, Issuer,
                    PlatformPermission.SuperAdministrator, prior.Revision!, Guid.NewGuid(), TimeProvider.System, default);
                Check(reactivated is not null, "cleanup test reactivate");
                var session = await new PlatformSessionStateStore(factory).CreateAsync(cleanupIdentity, Issuer,
                    Guid.NewGuid(), TimeProvider.System, default);
                Check(await CleanupHistoryNegativeAsync(PlatformDemoTarget.PlatformCleanupCatalog) == 0, "cleanup test execution");
                await using var verify = factory.CreateDbContext();
                Check(await verify.Set<PlatformAuditRecord>().CountAsync(x => x.AssignmentId == prior.Id &&
                    x.Action == (int)PlatformAuditAction.AssignmentRevoked) == 2 &&
                    await verify.Set<PlatformAuditRecord>().CountAsync(x => x.SessionId == session.Id &&
                    x.Action == (int)PlatformAuditAction.SessionRevoked) == 1, "cleanup test audit persistence");
                Console.WriteLine("SYNTHETIC_CLEANUP_SQL_AUDITS=PASS");
            }
            Console.WriteLine("CATALOG_RETAINED=" + catalog);
            return 0;
        }
        catch (Exception ex)
        {
            // Do not log SQL, connection strings, credentials, identities or exception messages.
            Console.WriteLine("FAILED_PHASE=" + phase);
            Console.WriteLine("FAILURE_TYPE=" + ex.GetType().Name);
            if (ex is HarnessCheckException failure) Console.WriteLine("FAILED_CHECK=" + failure.Label);
            for (Exception? current = ex; current is not null; current = current.InnerException)
                if (current is SqlException sql) { Console.WriteLine("SQL_ERROR_NUMBER=" + sql.Number); break; }
            Console.WriteLine(creationAttempted ? "The catalog may exist; retain it and do not rerun against it." : "No CREATE DATABASE was attempted.");
            return 1;
        }
    }

    private static string Connection(string catalog)
    {
        if (catalog != "master" && !PlatformDemoTarget.AllowedCatalog(catalog)) throw new InvalidOperationException();
        return new SqlConnectionStringBuilder { DataSource = PlatformDemoTarget.Server, InitialCatalog = catalog,
            IntegratedSecurity = true, Encrypt = true, TrustServerCertificate = true }.ConnectionString;
    }

    // Recovery is deliberately limited to the synthetic identity in the one
    // catalog whose fixture failed before its normal audited cleanup.
    private static async Task<int> CleanupHistoryNegativeAsync(string catalog)
    {
        phase = "verify fixed synthetic cleanup target";
        Check(Environment.MachineName.Equals("MSI", StringComparison.OrdinalIgnoreCase), "cleanup machine");
        Check(catalog is PlatformDemoTarget.PlatformHistoryNegativeCatalog or PlatformDemoTarget.PlatformCleanupCatalog or PlatformDemoTarget.PlatformHistoryMismatchCatalog or PlatformDemoTarget.PlatformStaleTabCatalog or PlatformDemoTarget.PlatformClaimUiCatalog,
            "cleanup fixed catalog");
        var options = new DbContextOptionsBuilder<AutoCare360DbContext>()
            .UseSqlServer(Connection(catalog)).AddInterceptors(new Guard(catalog)).Options;
        var factory = new Factory(options);
        var identity = new PlatformIdentityKey(Issuer, "synthetic-oidc-ticket-subject");
        await using var db = factory.CreateDbContext();
        var migrations = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        Check(migrations.Length == 35 && migrations[^1] == "20261231081932_LinkPlatformInspectionAudit", "cleanup migration set");
        var canViewSessions = await db.Database.SqlQueryRaw<int>(
            "SELECT CONVERT(int, HAS_PERMS_BY_NAME(NULL, NULL, 'VIEW SERVER STATE')) AS [Value]").SingleAsync();
        Check(canViewSessions == 1, "cleanup session visibility");
        var otherSessions = await db.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS [Value] FROM sys.dm_exec_sessions WHERE database_id = DB_ID() AND session_id <> @@SPID").SingleAsync();
        Check(otherSessions == 0, "cleanup other target sessions");
        var assignments = await db.Set<PlatformAssignmentRecord>().AsNoTracking().Where(x => x.IsActive).ToArrayAsync();
        var sessions = await db.Set<PlatformSessionRecord>().AsNoTracking().Where(x => x.RevokedAt == null).ToArrayAsync();
        Check(assignments.Length == 1 && assignments[0].Issuer == identity.Issuer && assignments[0].SubjectId == identity.SubjectId &&
            assignments[0].Permission == (int)PlatformPermission.SuperAdministrator, "cleanup synthetic assignment");
        Check(sessions.Length == 1 && sessions[0].Issuer == identity.Issuer && sessions[0].SubjectId == identity.SubjectId,
            "cleanup synthetic session");
        phase = "audited synthetic assignment revocation";
        var assignmentsStore = new PlatformAssignmentStore(factory);
        var assignmentCorrelation = Guid.NewGuid();
        Check(await assignmentsStore.RevokeAsync(assignments[0].Id, Convert.ToBase64String(assignments[0].RowVersion),
            assignmentCorrelation, TimeProvider.System, default), "cleanup assignment revoke");
        phase = "audited synthetic session revocation";
        var sessionsStore = new PlatformSessionStateStore(factory);
        var sessionCorrelation = Guid.NewGuid();
        Check(await sessionsStore.RevokeAsync(sessions[0].Id, Convert.ToBase64String(sessions[0].RowVersion),
            sessionCorrelation, TimeProvider.System, default), "cleanup session revoke");
        phase = "verify synthetic cleanup";
        Check(!await db.Set<PlatformAssignmentRecord>().AsNoTracking().AnyAsync(x => x.IsActive) &&
            !await db.Set<PlatformSessionRecord>().AsNoTracking().AnyAsync(x => x.RevokedAt == null), "cleanup final state");
        Check(await db.Set<PlatformAuditRecord>().AsNoTracking().CountAsync(x => x.AssignmentId == assignments[0].Id &&
            x.CorrelationId == assignmentCorrelation && x.Action == (int)PlatformAuditAction.AssignmentRevoked) == 1 &&
            await db.Set<PlatformAuditRecord>().AsNoTracking().CountAsync(x => x.SessionId == sessions[0].Id &&
            x.CorrelationId == sessionCorrelation && x.Action == (int)PlatformAuditAction.SessionRevoked) == 1,
            "cleanup audit persistence");
        Console.WriteLine("SYNTHETIC_ASSIGNMENT_AND_SESSION_REVOKED_WITH_AUDIT=PASS");
        return 0;
    }

    internal static void Check(bool value, string label) { if (!value) throw new HarnessCheckException(label); }
    private static async Task MustRejectDuplicate(Func<Task<Guid>> action)
    {
        try { await action(); }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException sql && sql.Number is 2601 or 2627) { return; }
        throw new InvalidOperationException("Duplicate assignment was not rejected.");
    }
}

// Labels are fixed fixture/check names, never exception text or request data.
internal sealed class HarnessCheckException(string label) : Exception("Synthetic check failed.")
{
    internal string Label { get; } = label;
}

internal sealed class TenantScope(Guid id) : ICurrentTenant { public Guid TenantId => id; }
internal sealed class Factory(DbContextOptions<AutoCare360DbContext> options) : IDbContextFactory<AutoCare360DbContext>
{
    public AutoCare360DbContext CreateDbContext() => new(options);
    public Task<AutoCare360DbContext> CreateDbContextAsync(CancellationToken ct = default) => Task.FromResult(CreateDbContext());
}

internal sealed class Guard(string catalog) : DbConnectionInterceptor
{
    private void VerifyConfiguration(DbConnection connection)
    {
        if (!PlatformDemoTarget.AllowedCatalog(catalog) || !PlatformDemoTarget.IsConnectionAllowed(connection.ConnectionString, catalog))
            throw new InvalidOperationException("SQL target configuration rejected.");
    }
    public override InterceptionResult ConnectionOpening(DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
    { VerifyConfiguration(connection); return result; }
    public override ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection, ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
    { VerifyConfiguration(connection); return ValueTask.FromResult(result); }
    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData) => VerifyAsync(connection, catalog).GetAwaiter().GetResult();
    public override Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default) => VerifyAsync(connection, catalog, cancellationToken);
    internal static async Task VerifyAsync(DbConnection connection, string catalog, CancellationToken ct = default)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT CONCAT(CONVERT(nvarchar(128),SERVERPROPERTY('MachineName')),'|',CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName')),'|',DB_NAME())";
        var identity = await command.ExecuteScalarAsync(ct) as string;
        if (!PlatformDemoTarget.Matches(connection.DataSource, catalog, connection.Database, identity))
            throw new InvalidOperationException("SQL target verification failed.");
    }
}
