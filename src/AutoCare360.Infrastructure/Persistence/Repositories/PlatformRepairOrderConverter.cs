using System.Data;
using AutoCare360.Application.RepairOrders;
using AutoCare360.Application.Tenancy;
using AutoCare360.Application.Users;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.Infrastructure.Persistence.Repositories;

// Unregistered. Callers must authenticate the platform cookie and pin the
// selected garage for the entire operation; these input values are not proof.
internal sealed class PlatformRepairOrderConverter(DbContextOptions<AutoCare360DbContext> options, TimeProvider clock)
{
    internal async Task<RepairOrderDto?> ConvertAsync(Guid sessionId, PlatformIdentityKey identity, PlatformGarageSelection selection,
        Guid requestId, string? version, string? key, Guid correlationId, CancellationToken ct)
    {
        if (sessionId == Guid.Empty || identity is null || selection is null || selection.GarageId == Guid.Empty ||
            selection.ActorId == Guid.Empty || requestId == Guid.Empty || correlationId == Guid.Empty) return null;
        var normalized = RepairOrderService.ValidateConversion(version, key);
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
        var (result, replayed) = await new RepairOrderRepository(db, scope, clock)
            .ConvertWithReplayAsync(requestId, normalized, key!, actorId, ct, preserveExpiredReplays: true);
        await attribution.RecordRepairOrderAsync(actorId, sessionId, result.Id, correlationId, replayed, clock, ct);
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
