using System.Data;
using AutoCare360.Application.ServiceRequests;
using AutoCare360.Application.Tenancy;
using AutoCare360.Application.Users;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.Infrastructure.Persistence.Repositories;

// Unregistered. The cookie and selected garage must be authenticated and
// pinned by the caller; IDs and identity values are not credentials.
internal sealed class PlatformServiceRequestCheckIn(DbContextOptions<AutoCare360DbContext> options, TimeProvider clock)
{
    internal async Task<ServiceRequestDto?> CheckInAsync(Guid sessionId, PlatformIdentityKey identity, PlatformGarageSelection selection,
        Guid requestId, string? version, Guid correlationId, CancellationToken ct)
    {
        if (sessionId == Guid.Empty || identity is null || selection is null || selection.GarageId == Guid.Empty ||
            selection.ActorId == Guid.Empty || requestId == Guid.Empty || correlationId == Guid.Empty) return null;
        var scope = new Scope(selection.GarageId);
        await using var db = new AutoCare360DbContext(options, scope);
        var before = await FindAssignments(db, identity, ct);
        if (before.Length != 1 || !before[0].Active) return null;
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var expiry = await new PlatformSessionStateGuard(db, clock).LockAndCheckAsync(sessionId, identity, before[0].Id, ct);
        if (expiry is null || expiry.Value != selection.SessionExpiresAt) return null;
        var after = await FindAssignments(db, identity, ct);
        if (after.Length != 1 || after[0] != before[0] || !after[0].Active) return null;
        var attribution = new PlatformActorAttributionStore(db, scope);
        var actorId = await attribution.GetOrCreateAsync(before[0].Id, ct);
        if (actorId != selection.ActorId) return null;
        var result = await new ServiceRequestRepository(db, scope, clock).MutateAsync(requestId, version!, actorId,
            (request, now) => { request.CheckIn(actorId, now); return Task.CompletedTask; }, ct);
        await attribution.RecordCheckInAsync(actorId, sessionId, result.Id, correlationId, clock, ct);
        if (clock.GetUtcNow() >= expiry.Value) return null;
        await transaction.CommitAsync(ct);
        return result;
    }

    private sealed record Candidate(Guid Id, bool Active);
    private static Task<Candidate[]> FindAssignments(AutoCare360DbContext db, PlatformIdentityKey identity, CancellationToken ct) =>
        db.Set<PlatformAssignmentRecord>().AsNoTracking().Where(x => x.Issuer == identity.Issuer && x.SubjectId == identity.SubjectId &&
            x.Permission == (int)PlatformPermission.SuperAdministrator).Select(x => new Candidate(x.Id, x.IsActive)).Take(2).ToArrayAsync(ct);
    private sealed record Scope(Guid TenantId) : ICurrentTenant;
}
