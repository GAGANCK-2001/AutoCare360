using AutoCare360.Application.Users;
using AutoCare360.Infrastructure.Persistence;
using AutoCare360.Infrastructure.Persistence.Repositories;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.PlatformDemoValidation;

// Synthetic state only. This fixture does not authenticate a browser or prove
// a session ID came from a validated cookie.
internal static class SessionFoundationChecks
{
    internal static async Task RunAsync(DbContextOptions<AutoCare360DbContext> options, Factory factory,
        PlatformAssignmentStore assignments, AtomicityFault fault, SyntheticFixtures fixtures, string issuer)
    {
        var sessions = new PlatformSessionStateStore(factory);
        var rollbackIdentity = new PlatformIdentityKey(issuer, "synthetic-session-rollback");
        var failedCreation = Guid.NewGuid();
        Program.Stage("session creation audit rollback");
        fault.Arm();
        try { await sessions.CreateAsync(rollbackIdentity, issuer, failedCreation, TimeProvider.System, default); throw new InvalidOperationException(); }
        catch (Exception) when (fault.Injected && fault.FirstCompleted) { }
        finally { fault.Disarm(); }
        await using (var db = factory.CreateDbContext())
            Program.Check(!await db.Set<PlatformSessionRecord>().AnyAsync(x => x.SubjectId == rollbackIdentity.SubjectId) &&
                !await db.Set<PlatformAuditRecord>().AnyAsync(x => x.CorrelationId == failedCreation), "session creation rollback");

        var identity = new PlatformIdentityKey(issuer, "synthetic-session-state");
        var assignmentId = await assignments.GrantAsync(identity, issuer, PlatformPermission.SuperAdministrator, Guid.NewGuid(), TimeProvider.System, default);
        var createdCorrelation = Guid.NewGuid();
        var ticketExpiry = TimeProvider.System.GetUtcNow().AddMinutes(5);
        var session = await sessions.CreateForTicketAsync(identity, issuer, ticketExpiry, createdCorrelation, TimeProvider.System, default);
        var liveState = await sessions.FindLiveAsync(session.Id, identity, TimeProvider.System, default);
        Program.Check(liveState is not null && liveState.Value.ExpiresAt == ticketExpiry, "ticket lifetime bounds session");
        Program.Stage("selection actor and audit rollback");
        var failedSelection = Guid.NewGuid();
        fault.Arm();
        try
        {
            await new PlatformGarageSelectionStore(options, TimeProvider.System)
                .SelectAsync(session.Id, identity, fixtures.North.Id, failedSelection, default);
            throw new InvalidOperationException();
        }
        catch (Exception) when (fault.Injected && fault.FirstCompleted) { }
        finally { fault.Disarm(); }
        await using (var db = Scoped(options, fixtures.North.Id))
            Program.Check(!await db.Set<GarageActorRecord>().AnyAsync(x => x.PlatformAssignmentId == assignmentId) &&
                !await db.Set<PlatformOperationAuditRecord>().AnyAsync(x => x.CorrelationId == failedSelection),
                "selection audit failure rolls back actor");
        Program.Check(await sessions.FindLiveAsync(session.Id, identity with { SubjectId = "other" }, TimeProvider.System, default) is null,
            "ticket state subject mismatch");
        Program.Check(await sessions.FindLiveAsync(session.Id, identity, new FixedTime(ticketExpiry.AddSeconds(1)), default) is null,
            "ticket state expiry");
        var capStart = TimeProvider.System.GetUtcNow();
        var longTicket = await sessions.CreateForTicketAsync(identity, issuer, capStart.AddHours(2), Guid.NewGuid(), TimeProvider.System, default);
        var cappedState = await sessions.FindLiveAsync(longTicket.Id, identity, TimeProvider.System, default);
        Program.Check(cappedState is not null && cappedState.Value.ExpiresAt <= TimeProvider.System.GetUtcNow().AddMinutes(30),
            "session lifetime capped");
        Program.Check(await sessions.RevokeAsync(longTicket.Id, longTicket.Revision, Guid.NewGuid(), TimeProvider.System, default),
            "capped test session revoked");
        var failedRevocation = Guid.NewGuid();
        Program.Stage("session revocation audit rollback");
        fault.Arm();
        try { await sessions.RevokeAsync(session.Id, session.Revision, failedRevocation, TimeProvider.System, default); throw new InvalidOperationException(); }
        catch (Exception) when (fault.Injected && fault.FirstCompleted) { }
        finally { fault.Disarm(); }
        await using (var db = factory.CreateDbContext())
            Program.Check((await db.Set<PlatformSessionRecord>().SingleAsync(x => x.Id == session.Id)).RevokedAt is null &&
                !await db.Set<PlatformAuditRecord>().AnyAsync(x => x.CorrelationId == failedRevocation), "session revocation rollback");

        Program.Stage("session and assignment state verification");
        await using (var db = Scoped(options, fixtures.North.Id))
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            var guard = new PlatformSessionStateGuard(db, TimeProvider.System);
            Program.Check(await guard.LockAndCheckAsync(session.Id, identity, assignmentId, default) is not null, "live synthetic session state");
            Program.Check(await guard.LockAndCheckAsync(session.Id, identity with { SubjectId = "other" }, assignmentId, default) is null, "wrong subject denial");
            Program.Check(await guard.LockAndCheckAsync(session.Id, identity, Guid.NewGuid(), default) is null, "missing assignment denial");
            var expired = new PlatformSessionStateGuard(db, new FixedTime(TimeProvider.System.GetUtcNow().AddHours(1)));
            Program.Check(await expired.LockAndCheckAsync(session.Id, identity, assignmentId, default) is null, "expired session denial");

            var attribution = new PlatformActorAttributionStore(db, new TenantScope(fixtures.North.Id));
            var actorId = await attribution.GetOrCreateAsync(assignmentId, default);
            await attribution.RecordAsync(actorId, Guid.NewGuid(), 1, true, TimeProvider.System, default);

            var blocked = false;
            await using (var competitor = Scoped(options, fixtures.North.Id))
            {
                await competitor.Database.OpenConnectionAsync();
                await competitor.Database.ExecuteSqlRawAsync("SET LOCK_TIMEOUT 500");
                try { await competitor.Database.ExecuteSqlInterpolatedAsync($"UPDATE [PlatformSessions] SET [RevokedAt] = SYSDATETIMEOFFSET() WHERE [Id] = {session.Id}"); }
                catch (SqlException ex) when (ex.Number == 1222) { blocked = true; }
                finally { await competitor.Database.ExecuteSqlRawAsync("SET LOCK_TIMEOUT -1"); }
            }
            Program.Check(blocked, "session revocation blocked by transaction lock");
            await transaction.CommitAsync();
        }
        Program.Stage("session revocation and audit verification");
        var revokeCorrelation = Guid.NewGuid();
        Program.Check(await sessions.RevokeAsync(session.Id, session.Revision, revokeCorrelation, TimeProvider.System, default), "session revoke");
        Program.Check(!await sessions.RevokeAsync(session.Id, session.Revision, Guid.NewGuid(), TimeProvider.System, default), "stale session revoke denied");
        Program.Check(await sessions.FindLiveAsync(session.Id, identity, TimeProvider.System, default) is null, "revoked ticket state denied");
        await using (var db = Scoped(options, fixtures.North.Id))
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            Program.Check(await new PlatformSessionStateGuard(db, TimeProvider.System).LockAndCheckAsync(session.Id, identity, assignmentId, default) is null,
                "revoked session denial");
        }
        await using (var db = factory.CreateDbContext())
            Program.Check(await db.Set<PlatformAuditRecord>().CountAsync(x => x.CorrelationId == createdCorrelation || x.CorrelationId == revokeCorrelation) == 2,
                "session audit persistence");
        var assignment = (await assignments.FindAsync(identity, PlatformPermission.SuperAdministrator, default)).Single();
        Program.Check(await assignments.RevokeAsync(assignmentId, assignment.Revision!, Guid.NewGuid(), TimeProvider.System, default), "session fixture assignment revoked");
    }

    private static AutoCare360DbContext Scoped(DbContextOptions<AutoCare360DbContext> options, Guid tenant) => new(options, new TenantScope(tenant));
    private sealed class FixedTime(DateTimeOffset now) : TimeProvider { public override DateTimeOffset GetUtcNow() => now; }
}
