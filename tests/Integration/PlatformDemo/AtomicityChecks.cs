using System.Data.Common;
using AutoCare360.Application.Users;
using AutoCare360.Infrastructure.Persistence;
using AutoCare360.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace AutoCare360.PlatformDemoValidation;

internal static class AtomicityChecks
{
    internal static async Task RunAsync(Factory factory, PlatformAssignmentStore store, AtomicityFault fault, string issuer)
    {
        var failedIdentity = new PlatformIdentityKey(issuer, "synthetic-atomic-grant");
        var failedCorrelation = Guid.NewGuid();
        fault.Arm();
        try { await store.GrantAsync(failedIdentity, issuer, failedCorrelation, TimeProvider.System, default); throw new InvalidOperationException(); }
        catch (Exception) when (fault.Injected && fault.FirstCompleted) { }
        finally { fault.Disarm(); }
        await using (var db = factory.CreateDbContext())
            Program.Check(!await db.Set<PlatformAssignmentRecord>().AnyAsync(x => x.SubjectId == failedIdentity.SubjectId) &&
                !await db.Set<PlatformAuditRecord>().AnyAsync(x => x.CorrelationId == failedCorrelation), "grant rollback");

        var identity = new PlatformIdentityKey(issuer, "synthetic-atomic-revoke");
        var id = await store.GrantAsync(identity, issuer, Guid.NewGuid(), TimeProvider.System, default);
        var revokeCorrelation = Guid.NewGuid();
        var originalRevision = (await store.FindAsync(identity, PlatformPermission.GarageDirectoryRead, default)).Single().Revision!;
        fault.Arm();
        try { await store.RevokeAsync(id, originalRevision, revokeCorrelation, TimeProvider.System, default); throw new InvalidOperationException(); }
        catch (Exception) when (fault.Injected && fault.FirstCompleted) { }
        finally { fault.Disarm(); }
        await using (var db = factory.CreateDbContext())
            Program.Check((await db.Set<PlatformAssignmentRecord>().SingleAsync(x => x.Id == id)).IsActive &&
                !await db.Set<PlatformAuditRecord>().AnyAsync(x => x.CorrelationId == revokeCorrelation), "revoke rollback");

        // Two independently loaded copies reproduce concurrent revocation using the same
        // EF concurrency token and audit schema as the store's lifecycle operation.
        await using var first = factory.CreateDbContext();
        await using var second = factory.CreateDbContext();
        var a = await first.Set<PlatformAssignmentRecord>().SingleAsync(x => x.Id == id);
        var b = await second.Set<PlatformAssignmentRecord>().SingleAsync(x => x.Id == id);
        a.IsActive = false; b.IsActive = false;
        var firstCorrelation = Guid.NewGuid(); var secondCorrelation = Guid.NewGuid();
        first.Add(Audit(id, firstCorrelation)); second.Add(Audit(id, secondCorrelation));
        await first.SaveChangesAsync();
        try { await second.SaveChangesAsync(); throw new InvalidOperationException(); }
        catch (DbUpdateConcurrencyException) { }
        await using var verify = factory.CreateDbContext();
        Program.Check(!(await verify.Set<PlatformAssignmentRecord>().SingleAsync(x => x.Id == id)).IsActive &&
            await verify.Set<PlatformAuditRecord>().CountAsync(x => x.CorrelationId == firstCorrelation) == 1 &&
            !await verify.Set<PlatformAuditRecord>().AnyAsync(x => x.CorrelationId == secondCorrelation), "concurrent revocation");

        var reactivateFailure = Guid.NewGuid();
        var inactiveRevision = (await store.FindAsync(identity, PlatformPermission.GarageDirectoryRead, default)).Single().Revision!;
        fault.Arm();
        try { await store.ReactivateAsync(id, identity, issuer, inactiveRevision, reactivateFailure, TimeProvider.System, default); throw new InvalidOperationException(); }
        catch (Exception) when (fault.Injected && fault.FirstCompleted) { }
        finally { fault.Disarm(); }
        await using (var db = factory.CreateDbContext())
            Program.Check(!(await db.Set<PlatformAssignmentRecord>().SingleAsync(x => x.Id == id)).IsActive &&
                !await db.Set<PlatformAuditRecord>().AnyAsync(x => x.CorrelationId == reactivateFailure), "reactivation rollback");

        Program.Check(!await store.ReactivateAsync(id, identity with { SubjectId = "other" }, issuer, inactiveRevision, Guid.NewGuid(), TimeProvider.System, default), "reactivation identity mismatch");
        var reactivateCorrelation = Guid.NewGuid();
        Program.Check(await store.ReactivateAsync(id, identity, issuer, inactiveRevision, reactivateCorrelation, TimeProvider.System, default), "reactivation");
        await using var stale = factory.CreateDbContext();
        var staleRow = await stale.Set<PlatformAssignmentRecord>().SingleAsync(x => x.Id == id);
        var activeRevision = (await store.FindAsync(identity, PlatformPermission.GarageDirectoryRead, default)).Single().Revision!;
        Program.Check(await store.RevokeAsync(id, activeRevision, Guid.NewGuid(), TimeProvider.System, default), "ABA revoke");
        Program.Check(!await store.ReactivateAsync(id, identity, issuer, inactiveRevision, Guid.NewGuid(), TimeProvider.System, default), "stale reactivation refused");
        var currentRevision = (await store.FindAsync(identity, PlatformPermission.GarageDirectoryRead, default)).Single().Revision!;
        Program.Check(await store.ReactivateAsync(id, identity, issuer, currentRevision, Guid.NewGuid(), TimeProvider.System, default), "ABA reactivate");
        var staleCorrelation = Guid.NewGuid();
        staleRow.IsActive = false;
        stale.Add(Audit(id, staleCorrelation));
        try { await stale.SaveChangesAsync(); throw new InvalidOperationException(); }
        catch (DbUpdateConcurrencyException) { }
        await using (var db = factory.CreateDbContext())
            Program.Check((await db.Set<PlatformAssignmentRecord>().SingleAsync(x => x.Id == id)).IsActive &&
                !await db.Set<PlatformAuditRecord>().AnyAsync(x => x.CorrelationId == staleCorrelation) &&
                await db.Set<PlatformAuditRecord>().CountAsync(x => x.CorrelationId == reactivateCorrelation &&
                    x.Action == (int)PlatformAuditAction.AssignmentReactivated) == 1, "ABA concurrency and reactivation audit");
        Program.Check(!await store.RevokeAsync(id, activeRevision, Guid.NewGuid(), TimeProvider.System, default), "stale revoke refused");
        var finalRevision = (await store.FindAsync(identity, PlatformPermission.GarageDirectoryRead, default)).Single().Revision!;
        Program.Check(await store.RevokeAsync(id, finalRevision, Guid.NewGuid(), TimeProvider.System, default), "final revoke");

        var superIdentity = new PlatformIdentityKey(issuer, "synthetic-super-administrator");
        var superId = await store.GrantAsync(superIdentity, issuer, PlatformPermission.SuperAdministrator, Guid.NewGuid(), TimeProvider.System, default);
        Program.Check((await store.FindAsync(superIdentity, PlatformPermission.GarageDirectoryRead, default)).Count == 0 &&
            (await store.FindAsync(superIdentity, PlatformPermission.SuperAdministrator, default)).Single().IsActive, "super permission remains distinct");
        var superActiveRevision = (await store.FindAsync(superIdentity, PlatformPermission.SuperAdministrator, default)).Single().Revision!;
        Program.Check(await store.RevokeAsync(superId, superActiveRevision, Guid.NewGuid(), TimeProvider.System, default), "super revoke");
        var superRevision = (await store.FindAsync(superIdentity, PlatformPermission.SuperAdministrator, default)).Single().Revision!;
        Program.Check(!await store.ReactivateAsync(superId, superIdentity, issuer, PlatformPermission.GarageDirectoryRead, superRevision, Guid.NewGuid(), TimeProvider.System, default), "super permission mismatch");
        Program.Check(await store.ReactivateAsync(superId, superIdentity, issuer, PlatformPermission.SuperAdministrator, superRevision, Guid.NewGuid(), TimeProvider.System, default), "super reactivation");
        var superFinalRevision = (await store.FindAsync(superIdentity, PlatformPermission.SuperAdministrator, default)).Single().Revision!;
        Program.Check(await store.RevokeAsync(superId, superFinalRevision, Guid.NewGuid(), TimeProvider.System, default), "super final revoke");

        var inactiveSuperRevision = (await store.FindAsync(superIdentity, PlatformPermission.SuperAdministrator, default)).Single().Revision!;
        var firstReactivate = Guid.NewGuid(); var secondReactivate = Guid.NewGuid();
        var attempts = await Task.WhenAll(
            TryReactivate(store, superId, superIdentity, issuer, inactiveSuperRevision, firstReactivate),
            TryReactivate(store, superId, superIdentity, issuer, inactiveSuperRevision, secondReactivate));
        Program.Check(attempts.Count(x => x) == 1, "concurrent reactivation has one winner");
        await using (var db = factory.CreateDbContext())
            Program.Check(await db.Set<PlatformAuditRecord>().CountAsync(x => x.CorrelationId == firstReactivate || x.CorrelationId == secondReactivate) == 1,
                "losing reactivation leaves no audit");
        var cleanupRevision = (await store.FindAsync(superIdentity, PlatformPermission.SuperAdministrator, default)).Single().Revision!;
        Program.Check(await store.RevokeAsync(superId, cleanupRevision, Guid.NewGuid(), TimeProvider.System, default), "concurrent reactivation cleanup");
    }

    private static async Task<bool> TryReactivate(PlatformAssignmentStore store, Guid id, PlatformIdentityKey identity,
        string issuer, string revision, Guid correlation)
    {
        try { return await store.ReactivateAsync(id, identity, issuer, PlatformPermission.SuperAdministrator, revision, correlation, TimeProvider.System, default); }
        catch (DbUpdateConcurrencyException) { return false; }
    }

    private static PlatformAuditRecord Audit(Guid id, Guid correlation) => new()
    {
        Id = Guid.NewGuid(), Action = (int)PlatformAuditAction.AssignmentRevoked,
        Outcome = (int)PlatformAuditOutcome.Succeeded, AssignmentId = id, CorrelationId = correlation,
        OccurredAt = DateTimeOffset.UtcNow
    };
}

// Injects a failure before the second lifecycle SQL command, after the first has
// completed. MaxBatchSize(1) is essential to exercise rollback of a partial save.
internal sealed class AtomicityFault : DbCommandInterceptor
{
    private bool armed;
    internal bool FirstCompleted { get; private set; }
    internal bool Injected { get; private set; }
    internal void Arm() { armed = true; FirstCompleted = false; Injected = false; }
    internal void Disarm() => armed = false;

    private static bool IsLifecycleWrite(DbCommand command) =>
        (command.CommandText.Contains("INSERT INTO [PlatformAccessAssignments]", StringComparison.Ordinal) ||
         command.CommandText.Contains("UPDATE [PlatformAccessAssignments]", StringComparison.Ordinal) ||
         command.CommandText.Contains("INSERT INTO [PlatformAccessAuditEvents]", StringComparison.Ordinal) ||
         command.CommandText.Contains("INSERT INTO [PlatformSessions]", StringComparison.Ordinal) ||
         command.CommandText.Contains("UPDATE [PlatformSessions]", StringComparison.Ordinal) ||
         command.CommandText.Contains("INSERT INTO [GarageActors]", StringComparison.Ordinal) ||
         command.CommandText.Contains("INSERT INTO [PlatformOperationAuditEvents]", StringComparison.Ordinal));

    private void Before(DbCommand command)
    {
        if (armed && IsLifecycleWrite(command) && FirstCompleted) { Injected = true; throw new InvalidOperationException("Synthetic lifecycle failure."); }
    }
    private void After(DbCommand command) { if (armed && IsLifecycleWrite(command)) FirstCompleted = true; }

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    { Before(command); return result; }
    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken ct = default)
    { Before(command); return ValueTask.FromResult(result); }
    public override DbDataReader ReaderExecuted(DbCommand command, CommandExecutedEventData eventData, DbDataReader result)
    { After(command); return result; }
    public override ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData, DbDataReader result, CancellationToken ct = default)
    { After(command); return ValueTask.FromResult(result); }
    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    { Before(command); return result; }
    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
    { Before(command); return ValueTask.FromResult(result); }
    public override int NonQueryExecuted(DbCommand command, CommandExecutedEventData eventData, int result)
    { After(command); return result; }
    public override ValueTask<int> NonQueryExecutedAsync(DbCommand command, CommandExecutedEventData eventData, int result, CancellationToken ct = default)
    { After(command); return ValueTask.FromResult(result); }
}
