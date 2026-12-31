using System.Data;
using AutoCare360.Application.Inventory;
using AutoCare360.Application.Tenancy;
using AutoCare360.Application.Users;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.Infrastructure.Persistence.Repositories;

// Unregistered: only an authenticated platform cookie with a pinned selection
// can call this boundary. Identity and session IDs alone are not credentials.
internal sealed class PlatformStockOperations(DbContextOptions<AutoCare360DbContext> options, TimeProvider clock)
{
    internal async Task<StockResult?> ExecuteAsync(Guid sessionId, PlatformIdentityKey identity, PlatformGarageSelection selection,
        StockCommand command, Guid correlationId, CancellationToken ct)
    {
        if (sessionId == Guid.Empty || identity is null || selection is null || selection.GarageId == Guid.Empty ||
            selection.ActorId == Guid.Empty || command is null || correlationId == Guid.Empty) return null;
        StockService.ValidateCommand(command);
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
        var actor = await attribution.GetOrCreateAsync(before[0].Id, ct);
        if (actor != selection.ActorId) return null;
        var (result, replayed, selfApproval) = await new StockRepository(db, scope, clock)
            .ExecuteWithReplayAsync(command, actor, ct, platformActor: true);
        var (operation, target) = command.Action switch
        {
            "part" => (PlatformOperationAuditCodes.StockPartCreated, result.Part?.Id),
            "receipt" => (PlatformOperationAuditCodes.StockReceived, result.Movement?.Id),
            "reserve" => (PlatformOperationAuditCodes.StockReserved, result.Reservation?.Id),
            "release" => (PlatformOperationAuditCodes.StockReleased, result.Reservation?.Id),
            "adjust" => (PlatformOperationAuditCodes.StockAdjustmentRequested, result.Adjustment?.Id),
            "approve" => (selfApproval ? PlatformOperationAuditCodes.StockAdjustmentSelfApproved : PlatformOperationAuditCodes.StockAdjustmentApproved, result.Adjustment?.Id),
            _ => throw new InvalidOperationException()
        };
        // Preserve the action on replay; the original event records whether an
        // approval used the exceptional same-platform-actor path.
        if (replayed) operation += 10;
        if (target is not { } targetId || targetId == Guid.Empty) throw new InvalidOperationException();
        await attribution.RecordStockAsync(actor, sessionId, targetId, correlationId, operation, clock, ct);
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
