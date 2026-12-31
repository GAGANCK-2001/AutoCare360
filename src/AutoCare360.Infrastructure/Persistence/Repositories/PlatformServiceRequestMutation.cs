using System.Data;
using AutoCare360.Application.ServiceRequests;
using AutoCare360.Application.Tenancy;
using AutoCare360.Application.Users;
using AutoCare360.Domain.Service;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.Infrastructure.Persistence.Repositories;

// Unregistered. The caller authenticates the platform cookie and pins the
// selected garage; the supplied session ID and identity are not credentials.
internal sealed class PlatformServiceRequestMutation(DbContextOptions<AutoCare360DbContext> options, TimeProvider clock)
{
    internal async Task<ServiceRequestDto?> ExecuteAsync(Guid sessionId, PlatformIdentityKey identity, PlatformGarageSelection selection,
        string action, Guid requestId, string version, IntakeDetails? details, DateTime? localTime, string? reason,
        Guid correlationId, CancellationToken ct)
    {
        if (sessionId == Guid.Empty || identity is null || selection is null || selection.GarageId == Guid.Empty ||
            selection.ActorId == Guid.Empty || requestId == Guid.Empty || correlationId == Guid.Empty ||
            action is not ("update" or "schedule" or "cancel")) return null;
        if (action == "update" && details is null || action == "schedule" && localTime is null)
            throw new ServiceRequestValidationException(new Dictionary<string, string[]> { ["request"] = ["Required request details are missing."] });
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
        var repository = new ServiceRequestRepository(db, scope, clock);
        var zone = action == "schedule" ? await repository.GetWorkshopZoneAsync(ct) : null;
        var utc = action == "schedule" ? AppointmentTime.ToUtc(localTime ?? default, zone) : default;
        var result = await repository.MutateAsync(requestId, version, actor, (request, now) =>
        {
            switch (action)
            {
                case "update": request.Update(details!, actor, now); break;
                case "schedule": request.Schedule(utc, zone!, actor, now); break;
                case "cancel": request.Cancel(reason, actor, now); break;
            }
            return Task.CompletedTask;
        }, ct);
        var operation = action switch
        {
            "update" => PlatformOperationAuditCodes.ServiceRequestUpdated,
            "schedule" => PlatformOperationAuditCodes.ServiceRequestScheduled,
            "cancel" => PlatformOperationAuditCodes.ServiceRequestCancelled,
            _ => throw new InvalidOperationException()
        };
        await attribution.RecordRequestMutationAsync(actor, sessionId, result.Id, correlationId, operation, clock, ct);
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
