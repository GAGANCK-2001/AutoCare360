using System.Data;
using AutoCare360.Application.Tenancy;
using AutoCare360.Application.Users;
using AutoCare360.Application.WorkExecution;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.Infrastructure.Persistence.Repositories;

// Unregistered. The caller must authenticate the platform cookie and pin its
// selected garage; IDs and identities supplied to this store are not credentials.
internal sealed class PlatformWorkOperations(DbContextOptions<AutoCare360DbContext> options, TimeProvider clock)
{
    internal async Task<WorkDetail?> ExecuteAsync(Guid sessionId, PlatformIdentityKey identity, PlatformGarageSelection selection,
        WorkCommand command, Guid correlationId, CancellationToken ct)
    {
        if (sessionId == Guid.Empty || identity is null || selection is null || selection.GarageId == Guid.Empty ||
            selection.ActorId == Guid.Empty || command is null || correlationId == Guid.Empty) return null;
        WorkService.ValidateCommand(command);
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
        var (result, replayed, selfInspection) = await new WorkRepository(db, scope, clock)
            .ExecuteWithReplayAsync(command, actor, ct, platformActor: true);
        var operation = command.Action switch
        {
            "create" => PlatformOperationAuditCodes.WorkCreated,
            "assign" => PlatformOperationAuditCodes.WorkAssigned,
            "authorize" => PlatformOperationAuditCodes.WorkAuthorized,
            "revoke" => PlatformOperationAuditCodes.WorkRevoked,
            "start" => PlatformOperationAuditCodes.WorkStarted,
            "pause" => PlatformOperationAuditCodes.WorkPaused,
            "resume" => PlatformOperationAuditCodes.WorkResumed,
            "task" => PlatformOperationAuditCodes.WorkTaskCreated,
            "complete-task" => PlatformOperationAuditCodes.WorkTaskCompleted,
            "record" => PlatformOperationAuditCodes.WorkRecorded,
            "request-correction" => PlatformOperationAuditCodes.WorkCorrectionRequested,
            "correct" => PlatformOperationAuditCodes.WorkCorrected,
            "request-completion" => PlatformOperationAuditCodes.WorkCompletionRequested,
            "inspect-approve" => selfInspection ? PlatformOperationAuditCodes.WorkSelfInspectionApproved : PlatformOperationAuditCodes.WorkInspectionApproved,
            "inspect-reject" => selfInspection ? PlatformOperationAuditCodes.WorkSelfInspectionRejected : PlatformOperationAuditCodes.WorkInspectionRejected,
            "close" => PlatformOperationAuditCodes.WorkClosed,
            "cancel" => PlatformOperationAuditCodes.WorkCancelled,
            "issue" => PlatformOperationAuditCodes.WorkStockIssued,
            "return" => PlatformOperationAuditCodes.WorkStockReturned,
            "release" => PlatformOperationAuditCodes.WorkStockReleased,
            _ => throw new InvalidOperationException()
        };
        // Replay codes preserve the requested action. The original audit entry
        // retains whether an inspection used the platform-only exception.
        if (replayed) operation += 20;
        long? inspectionSequence = null;
        if (!replayed && selfInspection)
        {
            var inspection = result.History.LastOrDefault();
            if (inspection is null || inspection.ActorId != actor || inspection.Action != command.Action)
                throw new InvalidOperationException("Platform inspection attribution is unavailable.");
            inspectionSequence = inspection.Sequence;
        }
        await attribution.RecordWorkAsync(actor, sessionId, result.Execution.Id, correlationId, operation, clock, ct, inspectionSequence);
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
