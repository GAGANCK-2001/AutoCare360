using System.Data;
using AutoCare360.Application.Billing;
using AutoCare360.Application.Tenancy;
using AutoCare360.Application.Users;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.Infrastructure.Persistence.Repositories;

// Unregistered. The caller must authenticate the platform cookie and pin its
// garage selection. Supplied session IDs and identity values are not credentials.
internal sealed class PlatformBillingOperations(DbContextOptions<AutoCare360DbContext> options, TimeProvider clock, IEstimatePricingPolicies policies)
{
    internal async Task<InvoiceDto?> ExecuteAsync(Guid sessionId, PlatformIdentityKey identity, PlatformGarageSelection selection,
        BillingCommand command, Guid correlationId, CancellationToken ct)
    {
        if (sessionId == Guid.Empty || identity is null || selection is null || selection.GarageId == Guid.Empty ||
            selection.ActorId == Guid.Empty || command is null || correlationId == Guid.Empty) return null;
        BillingService.ValidateCommand(command);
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
        var (result, replayed, selfReversal) = await new BillingRepository(db, scope, clock, policies)
            .ExecuteWithReplayAsync(command, actor, ct, platformActor: true);
        var operation = command.Action switch
        {
            "create" => PlatformOperationAuditCodes.BillingCreated,
            "draft" => PlatformOperationAuditCodes.BillingDrafted,
            "issue" => PlatformOperationAuditCodes.BillingIssued,
            "payment" => PlatformOperationAuditCodes.BillingPayment,
            "reverse" => selfReversal ? PlatformOperationAuditCodes.BillingSelfReversal : PlatformOperationAuditCodes.BillingReversal,
            _ => throw new InvalidOperationException()
        };
        if (replayed) operation += 10;
        await attribution.RecordBillingAsync(actor, sessionId, result.Id, correlationId, operation, clock, ct);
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
