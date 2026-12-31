using AutoCare360.Application.Users;
using AutoCare360.Domain.Users;
using AutoCare360.Infrastructure.Persistence;
using AutoCare360.Infrastructure.Persistence.Repositories;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.PlatformDemoValidation;

// SQL fixture only. None of these records is evidence of an authenticated user.
internal static class ActorFoundationChecks
{
    internal static async Task RunAsync(DbContextOptions<AutoCare360DbContext> options, Factory factory,
        PlatformAssignmentStore store, AtomicityFault fault, SyntheticFixtures fixtures, UserAccount employee, string issuer)
    {
        var identity = new PlatformIdentityKey(issuer, "synthetic-actor-assignment");
        Program.Stage("actor fixture grant and north attribution");
        var assignmentId = await store.GrantAsync(identity, issuer, PlatformPermission.SuperAdministrator, Guid.NewGuid(), TimeProvider.System, default);
        Guid northActor; Guid southActor; var auditCorrelation = Guid.NewGuid();
        await using (var db = Scoped(options, fixtures.North.Id))
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            var attribution = new PlatformActorAttributionStore(db, new TenantScope(fixtures.North.Id));
            northActor = await attribution.GetOrCreateAsync(assignmentId, default);
            Program.Check(await attribution.GetOrCreateAsync(assignmentId, default) == northActor, "stable platform actor");
            await attribution.RecordAsync(northActor, auditCorrelation, 1, true, TimeProvider.System, default);
            await transaction.CommitAsync();
        }
        Program.Stage("south actor and tenant visibility");
        await using (var db = Scoped(options, fixtures.South.Id))
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            var attribution = new PlatformActorAttributionStore(db, new TenantScope(fixtures.South.Id));
            southActor = await attribution.GetOrCreateAsync(assignmentId, default);
            Program.Check(await db.Set<GarageActorRecord>().CountAsync() == 1 && !await db.Set<PlatformOperationAuditRecord>().AnyAsync(), "south cannot see north attribution");
            await transaction.CommitAsync();
        }
        await using (var db = Scoped(options, fixtures.North.Id))
        {
            Program.Check(await db.Set<GarageActorRecord>().CountAsync() == 3 &&
                await db.Set<PlatformOperationAuditRecord>().AnyAsync(x => x.CorrelationId == auditCorrelation && x.ActorId == northActor), "north actor audit attribution");
        }

        Program.Stage("cross-tenant audit constraint");
        await MustReject(async () =>
        {
            await using var db = Scoped(options, fixtures.North.Id);
            db.Add(Audit(fixtures.North.Id, southActor, Guid.NewGuid()));
            await db.SaveChangesAsync();
        }, 547);
        Program.Stage("actor kind constraint");
        await MustReject(async () =>
        {
            await using var db = Scoped(options, fixtures.North.Id);
            db.Add(new GarageActorRecord { TenantId = fixtures.North.Id, Id = Guid.NewGuid(), Kind = 3 });
            await db.SaveChangesAsync();
        }, 547);
        Program.Stage("employee attribution spoof constraint");
        await MustReject(async () =>
        {
            await using var db = Scoped(options, fixtures.North.Id);
            db.Add(new GarageActorRecord { TenantId = fixtures.North.Id, Id = Guid.NewGuid(), Kind = 1, EmployeeId = employee.Id });
            await db.SaveChangesAsync();
        }, 547, 2601, 2627);
        Program.Stage("duplicate platform actor constraint");
        await MustReject(async () =>
        {
            await using var db = Scoped(options, fixtures.North.Id);
            db.Add(new GarageActorRecord { TenantId = fixtures.North.Id, Id = Guid.NewGuid(), Kind = 2, PlatformAssignmentId = assignmentId });
            await db.SaveChangesAsync();
        }, 2601, 2627);

        var rollbackIdentity = new PlatformIdentityKey(issuer, "synthetic-actor-rollback");
        Program.Stage("actor and audit rollback");
        var rollbackAssignment = await store.GrantAsync(rollbackIdentity, issuer, PlatformPermission.SuperAdministrator, Guid.NewGuid(), TimeProvider.System, default);
        var rollbackActor = Guid.Empty; var rollbackCorrelation = Guid.NewGuid();
        fault.Arm();
        try
        {
            await using var db = Scoped(options, fixtures.North.Id);
            await using var transaction = await db.Database.BeginTransactionAsync();
            var attribution = new PlatformActorAttributionStore(db, new TenantScope(fixtures.North.Id));
            rollbackActor = await attribution.GetOrCreateAsync(rollbackAssignment, default);
            await attribution.RecordAsync(rollbackActor, rollbackCorrelation, 1, true, TimeProvider.System, default);
            await transaction.CommitAsync();
            throw new InvalidOperationException();
        }
        catch (Exception) when (fault.Injected && fault.FirstCompleted) { }
        finally { fault.Disarm(); }
        await using (var db = Scoped(options, fixtures.North.Id))
            Program.Check(rollbackActor != Guid.Empty && !await db.Set<GarageActorRecord>().AnyAsync(x => x.Id == rollbackActor) &&
                !await db.Set<PlatformOperationAuditRecord>().AnyAsync(x => x.CorrelationId == rollbackCorrelation) &&
                await db.Set<PlatformOperationAuditRecord>().AnyAsync(x => x.CorrelationId == auditCorrelation), "actor audit transaction rollback");

        foreach (var (key, id) in new[] { (identity, assignmentId), (rollbackIdentity, rollbackAssignment) })
        {
            Program.Stage("actor fixture revocation");
            var row = (await store.FindAsync(key, PlatformPermission.SuperAdministrator, default)).Single();
            Program.Check(await store.RevokeAsync(id, row.Revision!, Guid.NewGuid(), TimeProvider.System, default), "actor fixture revocation");
        }
        await using (var db = Scoped(options, fixtures.North.Id))
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            var attribution = new PlatformActorAttributionStore(db, new TenantScope(fixtures.North.Id));
            try { await attribution.GetOrCreateAsync(assignmentId, default); throw new InvalidOperationException("Revoked assignment was accepted."); }
            catch (InvalidOperationException ex) when (ex.Message == "Platform attribution is unavailable.") { }
        }

        Program.Stage("assignment lock serializes revocation");
        var lockIdentity = new PlatformIdentityKey(issuer, "synthetic-actor-lock");
        var lockId = await store.GrantAsync(lockIdentity, issuer, PlatformPermission.SuperAdministrator, Guid.NewGuid(), TimeProvider.System, default);
        var lockRevision = (await store.FindAsync(lockIdentity, PlatformPermission.SuperAdministrator, default)).Single().Revision!;
        await using (var db = Scoped(options, fixtures.North.Id))
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            var attribution = new PlatformActorAttributionStore(db, new TenantScope(fixtures.North.Id));
            await attribution.GetOrCreateAsync(lockId, default);
            var blocked = false;
            await using (var competitor = Scoped(options, fixtures.North.Id))
            {
                await competitor.Database.OpenConnectionAsync();
                await competitor.Database.ExecuteSqlRawAsync("SET LOCK_TIMEOUT 500");
                try { await competitor.Database.ExecuteSqlInterpolatedAsync($"UPDATE [PlatformAccessAssignments] SET [IsActive] = 0 WHERE [Id] = {lockId}"); }
                catch (SqlException ex) when (ex.Number == 1222) { blocked = true; }
                finally { await competitor.Database.ExecuteSqlRawAsync("SET LOCK_TIMEOUT -1"); }
            }
            Program.Check(blocked, "revocation blocked by assignment lock");
            await transaction.CommitAsync();
        }
        Program.Check(await store.RevokeAsync(lockId, lockRevision, Guid.NewGuid(), TimeProvider.System, default), "revocation after actor transaction");
    }

    private static AutoCare360DbContext Scoped(DbContextOptions<AutoCare360DbContext> options, Guid tenant) => new(options, new TenantScope(tenant));
    private static PlatformOperationAuditRecord Audit(Guid tenant, Guid actor, Guid id) => new()
    {
        TenantId = tenant, Id = id, ActorId = actor, CorrelationId = Guid.NewGuid(), Operation = 1, Outcome = 1, OccurredAt = DateTimeOffset.UtcNow
    };

    private static async Task MustReject(Func<Task> operation, params int[] numbers)
    {
        try { await operation(); }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException sql && numbers.Contains(sql.Number)) { return; }
        throw new InvalidOperationException("Synthetic actor constraint was not enforced.");
    }
}
