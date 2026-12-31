using System.Data;
using AutoCare360.Application.Tenancy;
using AutoCare360.Application.Users;
using AutoCare360.Domain.Users;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.Infrastructure.Persistence.Repositories;

// Unregistered persistence component. The caller must authenticate the platform
// cookie and obtain session/identity from its server-held ticket, not request data.
internal sealed class PlatformGarageSelectionStore(DbContextOptions<AutoCare360DbContext> options, TimeProvider clock)
    : IPlatformGarageSelectionStore
{
    public async Task<PlatformGarageSelection?> SelectAsync(Guid sessionId, PlatformIdentityKey identity, Guid garageId,
        Guid correlationId, CancellationToken ct)
    {
        if (sessionId == Guid.Empty || identity is null || garageId == Guid.Empty || correlationId == Guid.Empty) return null;
        var scope = new SelectionTenant(garageId);
        await using var db = new AutoCare360DbContext(options, scope);
        var candidates = await FindAssignments(db, identity, ct);
        if (candidates.Length != 1 || !candidates[0].Active) return null;
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var expiry = await new PlatformSessionStateGuard(db, clock).LockAndCheckAsync(sessionId, identity, candidates[0].Id, ct);
        if (expiry is null) return null;
        var confirmed = await FindAssignments(db, identity, ct);
        if (confirmed.Length != 1 || confirmed[0] != candidates[0] || !confirmed[0].Active) return null;
        var attribution = new PlatformActorAttributionStore(db, scope);
        var actorId = await attribution.GetOrCreateAsync(candidates[0].Id, ct);
        await attribution.RecordSelectionAsync(actorId, sessionId, correlationId, clock, ct);
        if (clock.GetUtcNow() >= expiry.Value) return null;
        await transaction.CommitAsync(ct);
        return new(garageId, actorId, expiry.Value);
    }

    public async Task<bool> IsCurrentAsync(Guid sessionId, PlatformIdentityKey identity, PlatformGarageSelection selection, CancellationToken ct)
    {
        if (sessionId == Guid.Empty || identity is null || selection is null || selection.GarageId == Guid.Empty || selection.ActorId == Guid.Empty) return false;
        var scope = new SelectionTenant(selection.GarageId);
        await using var db = new AutoCare360DbContext(options, scope);
        var candidates = await FindAssignments(db, identity, ct);
        if (candidates.Length != 1 || !candidates[0].Active) return false;
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var expiry = await new PlatformSessionStateGuard(db, clock).LockAndCheckAsync(sessionId, identity, candidates[0].Id, ct);
        if (expiry is null || expiry.Value != selection.SessionExpiresAt) return false;
        var confirmed = await FindAssignments(db, identity, ct);
        if (confirmed.Length != 1 || confirmed[0] != candidates[0] || !confirmed[0].Active) return false;
        var tenant = await db.Set<Tenant>().FromSqlInterpolated($"SELECT * FROM [Tenants] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {selection.GarageId}")
            .AsNoTracking().SingleOrDefaultAsync(ct);
        if (tenant is null || !tenant.IsActive) return false;
        var actor = await db.Set<GarageActorRecord>().AsNoTracking().SingleOrDefaultAsync(x =>
            x.TenantId == selection.GarageId && x.Id == selection.ActorId, ct);
        if (actor is null || actor.Kind != 2 || actor.EmployeeId is not null || actor.PlatformAssignmentId != candidates[0].Id ||
            clock.GetUtcNow() >= expiry.Value) return false;
        await transaction.CommitAsync(ct);
        return true;
    }

    private sealed record Candidate(Guid Id, bool Active);
    private static Task<Candidate[]> FindAssignments(AutoCare360DbContext db, PlatformIdentityKey identity, CancellationToken ct) =>
        db.Set<PlatformAssignmentRecord>().AsNoTracking().Where(x => x.Issuer == identity.Issuer && x.SubjectId == identity.SubjectId &&
            x.Permission == (int)PlatformPermission.SuperAdministrator).Select(x => new Candidate(x.Id, x.IsActive)).Take(2).ToArrayAsync(ct);

    private sealed record SelectionTenant(Guid TenantId) : ICurrentTenant;
}
