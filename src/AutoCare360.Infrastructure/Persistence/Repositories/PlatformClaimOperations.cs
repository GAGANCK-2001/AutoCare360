using System.Data;
using AutoCare360.Application.Claims;
using AutoCare360.Application.Tenancy;
using AutoCare360.Application.Users;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.Infrastructure.Persistence.Repositories;

// Unregistered: the caller must authenticate the platform cookie and pin the
// selected garage. IDs and identity values are not authentication credentials.
internal sealed class PlatformClaimOperations(DbContextOptions<AutoCare360DbContext> options, TimeProvider clock)
{
    internal async Task<ClaimDto?> ExecuteAsync(Guid sessionId, PlatformIdentityKey identity, PlatformGarageSelection selection,
        ClaimCommand command, Guid correlationId, CancellationToken ct)
    {
        if (sessionId == Guid.Empty || identity is null || selection is null || selection.GarageId == Guid.Empty ||
            selection.ActorId == Guid.Empty || command is null || correlationId == Guid.Empty) return null;
        ClaimService.ValidateCommand(command);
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
        var (result, replayed) = await new ClaimRepository(db, scope, clock)
            .ExecuteWithReplayAsync(command, actor, ct, preserveExpiredReplays: true, platformSelfReview: true);
        var operation = command.Action switch
        {
            "create" => replayed ? PlatformOperationAuditCodes.ClaimCreateReplayed : PlatformOperationAuditCodes.ClaimCreated,
            "draft" => PlatformOperationAuditCodes.ClaimDrafted,
            "submit" => PlatformOperationAuditCodes.ClaimSubmitted,
            "amend" => replayed ? PlatformOperationAuditCodes.ClaimAmendReplayed : PlatformOperationAuditCodes.ClaimAmended,
            "review" => result.SubmittedById == actor ? PlatformOperationAuditCodes.ClaimSelfReviewed : PlatformOperationAuditCodes.ClaimReviewed,
            "decide" => PlatformOperationAuditCodes.ClaimDecided,
            "close" => PlatformOperationAuditCodes.ClaimClosed,
            _ => throw new InvalidOperationException()
        };
        await attribution.RecordClaimAsync(actor, sessionId, result.Id, correlationId, operation, clock, ct);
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
