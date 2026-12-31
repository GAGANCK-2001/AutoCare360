using AutoCare360.Application.Tenancy;
using AutoCare360.Application.Users;
using AutoCare360.Domain.Users;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.Infrastructure.Persistence.Repositories;

// Persistence only, deliberately not registered. A caller must separately
// authenticate and transactionally revalidate the platform session; actor rows
// or assignment IDs are never proof of authorization.
internal sealed class PlatformActorAttributionStore(AutoCare360DbContext db, ICurrentTenant currentTenant)
{
    internal async Task<Guid> GetOrCreateAsync(Guid assignmentId, CancellationToken ct)
    {
        var tenantId = RequireTransactionAndTenant();
        await LockActiveAssignmentAsync(assignmentId, ct);
        await LockActiveTenantAsync(tenantId, ct);

        var existing = await db.Set<GarageActorRecord>().SingleOrDefaultAsync(x =>
            x.TenantId == tenantId && x.PlatformAssignmentId == assignmentId, ct);
        if (existing is not null)
        {
            if (existing.Kind != 2 || existing.EmployeeId is not null || existing.Id == Guid.Empty)
                throw new InvalidOperationException("Platform attribution is unavailable.");
            return existing.Id;
        }

        var row = new GarageActorRecord { TenantId = tenantId, Id = Guid.NewGuid(), Kind = 2, PlatformAssignmentId = assignmentId };
        db.Add(row);
        await db.SaveChangesAsync(ct);
        return row.Id;
    }

    // The operation code must be selected by trusted server code. This method
    // does not establish that an operation was authorized or actually occurred.
    internal Task RecordAsync(Guid actorId, Guid correlationId, int operation, bool succeeded, TimeProvider clock, CancellationToken ct) =>
        RecordCoreAsync(actorId, null, null, correlationId, operation, succeeded, clock, ct);

    internal Task RecordSelectionAsync(Guid actorId, Guid sessionId, Guid correlationId, TimeProvider clock, CancellationToken ct) =>
        RecordCoreAsync(actorId, sessionId, null, correlationId, PlatformOperationAuditCodes.GarageSelected, true, clock, ct);

    internal Task RecordServiceRequestAsync(Guid actorId, Guid sessionId, Guid requestId, Guid correlationId, bool replayed, TimeProvider clock, CancellationToken ct) =>
        RecordCoreAsync(actorId, sessionId, requestId, correlationId,
            replayed ? PlatformOperationAuditCodes.ServiceRequestCreateReplayed : PlatformOperationAuditCodes.ServiceRequestCreated, true, clock, ct);

    internal Task RecordRepairOrderAsync(Guid actorId, Guid sessionId, Guid orderId, Guid correlationId, bool replayed, TimeProvider clock, CancellationToken ct) =>
        RecordCoreAsync(actorId, sessionId, orderId, correlationId,
            replayed ? PlatformOperationAuditCodes.RepairOrderConversionReplayed : PlatformOperationAuditCodes.RepairOrderConverted, true, clock, ct);

    internal Task RecordCheckInAsync(Guid actorId, Guid sessionId, Guid requestId, Guid correlationId, TimeProvider clock, CancellationToken ct) =>
        RecordCoreAsync(actorId, sessionId, requestId, correlationId, PlatformOperationAuditCodes.ServiceRequestCheckedIn, true, clock, ct);

    internal Task RecordEstimateAsync(Guid actorId, Guid sessionId, Guid estimateId, Guid correlationId, int operation, TimeProvider clock, CancellationToken ct)
    {
        if (operation is < PlatformOperationAuditCodes.EstimateCreated or > PlatformOperationAuditCodes.EstimateRevisionReplayed)
            throw new ArgumentException("Invalid estimate attribution.");
        return RecordCoreAsync(actorId, sessionId, estimateId, correlationId, operation, true, clock, ct);
    }

    internal Task RecordClaimAsync(Guid actorId, Guid sessionId, Guid claimId, Guid correlationId, int operation, TimeProvider clock, CancellationToken ct)
    {
        if (operation is < PlatformOperationAuditCodes.ClaimCreated or > PlatformOperationAuditCodes.ClaimClosed)
            throw new ArgumentException("Invalid claim attribution.");
        return RecordCoreAsync(actorId, sessionId, claimId, correlationId, operation, true, clock, ct);
    }

    internal Task RecordWorkAsync(Guid actorId, Guid sessionId, Guid workId, Guid correlationId, int operation, TimeProvider clock, CancellationToken ct, long? inspectionSequence = null)
    {
        if (operation is not (>= PlatformOperationAuditCodes.WorkCreated and <= 178 or >= 210 and <= 212 or >= 230 and <= 232))
            throw new ArgumentException("Invalid work attribution.");
        if ((operation is PlatformOperationAuditCodes.WorkSelfInspectionApproved or PlatformOperationAuditCodes.WorkSelfInspectionRejected) != inspectionSequence.HasValue)
            throw new ArgumentException("Invalid inspection attribution.");
        return RecordCoreAsync(actorId, sessionId, workId, correlationId, operation, true, clock, ct, inspectionSequence);
    }

    internal Task RecordStockAsync(Guid actorId, Guid sessionId, Guid targetId, Guid correlationId, int operation, TimeProvider clock, CancellationToken ct)
    {
        if (operation is < PlatformOperationAuditCodes.StockPartCreated or > 196)
            throw new ArgumentException("Invalid stock attribution.");
        return RecordCoreAsync(actorId, sessionId, targetId, correlationId, operation, true, clock, ct);
    }

    internal Task RecordBillingAsync(Guid actorId, Guid sessionId, Guid invoiceId, Guid correlationId, int operation, TimeProvider clock, CancellationToken ct)
    {
        if (operation is < PlatformOperationAuditCodes.BillingCreated or > 265)
            throw new ArgumentException("Invalid billing attribution.");
        return RecordCoreAsync(actorId, sessionId, invoiceId, correlationId, operation, true, clock, ct);
    }

    internal Task RecordDeliveryAsync(Guid actorId, Guid sessionId, Guid deliveryId, Guid correlationId, int operation, TimeProvider clock, CancellationToken ct)
    {
        if (operation is < PlatformOperationAuditCodes.DeliveryPrepared or > 292)
            throw new ArgumentException("Invalid delivery attribution.");
        return RecordCoreAsync(actorId, sessionId, deliveryId, correlationId, operation, true, clock, ct);
    }

    internal Task RecordRequestMutationAsync(Guid actorId, Guid sessionId, Guid requestId, Guid correlationId, int operation, TimeProvider clock, CancellationToken ct)
    {
        if (operation is < PlatformOperationAuditCodes.ServiceRequestUpdated or > PlatformOperationAuditCodes.ServiceRequestCancelled)
            throw new ArgumentException("Invalid request attribution.");
        return RecordCoreAsync(actorId, sessionId, requestId, correlationId, operation, true, clock, ct);
    }

    internal Task RecordReadAsync(Guid actorId, Guid sessionId, Guid targetId, Guid correlationId, int operation, TimeProvider clock, CancellationToken ct)
    {
        if (operation is < 400 or > 499) throw new ArgumentException("Invalid platform read attribution.");
        return RecordCoreAsync(actorId, sessionId, targetId, correlationId, operation, true, clock, ct);
    }

    internal Task RecordCustomerVehicleAsync(Guid actorId, Guid sessionId, Guid targetId, Guid correlationId, int operation, TimeProvider clock, CancellationToken ct)
    {
        if (operation is < PlatformOperationAuditCodes.CustomerCreated or > PlatformOperationAuditCodes.VehicleDeleted)
            throw new ArgumentException("Invalid customer or vehicle attribution.");
        return RecordCoreAsync(actorId, sessionId, targetId, correlationId, operation, true, clock, ct);
    }

    private async Task RecordCoreAsync(Guid actorId, Guid? sessionId, Guid? targetId, Guid correlationId, int operation, bool succeeded, TimeProvider clock, CancellationToken ct, long? relatedWorkSequence = null)
    {
        var tenantId = RequireTransactionAndTenant();
        if (actorId == Guid.Empty || correlationId == Guid.Empty || operation <= 0 ||
            operation == PlatformOperationAuditCodes.GarageSelected && (sessionId is null || sessionId == Guid.Empty) ||
            operation is PlatformOperationAuditCodes.ServiceRequestCreated or PlatformOperationAuditCodes.ServiceRequestCreateReplayed or
                PlatformOperationAuditCodes.RepairOrderConverted or PlatformOperationAuditCodes.RepairOrderConversionReplayed or
                PlatformOperationAuditCodes.ServiceRequestCheckedIn or >= PlatformOperationAuditCodes.EstimateCreated and <= PlatformOperationAuditCodes.EstimateRevisionReplayed or
                >= PlatformOperationAuditCodes.ClaimCreated and <= PlatformOperationAuditCodes.ClaimClosed or
                >= PlatformOperationAuditCodes.WorkCreated and <= 178 or >= PlatformOperationAuditCodes.StockPartCreated and <= 196 or
                >= 210 and <= 212 or >= 230 and <= 232 or >= PlatformOperationAuditCodes.BillingCreated and <= 265 or
                >= PlatformOperationAuditCodes.DeliveryPrepared and <= 292 or
                >= PlatformOperationAuditCodes.ServiceRequestUpdated and <= PlatformOperationAuditCodes.ServiceRequestCancelled or
                >= PlatformOperationAuditCodes.CustomerCreated and <= PlatformOperationAuditCodes.VehicleDeleted or >= 400 and <= 499 &&
                (sessionId is null || sessionId == Guid.Empty || targetId is null || targetId == Guid.Empty))
            throw new ArgumentException("Invalid platform attribution.");
        var actor = await db.Set<GarageActorRecord>().SingleOrDefaultAsync(x => x.TenantId == tenantId && x.Id == actorId, ct);
        if (actor is null || actor.Kind != 2 || actor.EmployeeId is not null || actor.PlatformAssignmentId is not { } assignmentId)
            throw new InvalidOperationException("Platform attribution is unavailable.");
        await LockActiveAssignmentAsync(assignmentId, ct);
        await LockActiveTenantAsync(tenantId, ct);
        db.Add(new PlatformOperationAuditRecord { Id = Guid.NewGuid(), TenantId = tenantId, ActorId = actorId,
            SessionId = sessionId, TargetId = targetId, RelatedWorkSequence = relatedWorkSequence, CorrelationId = correlationId, Operation = operation, Outcome = succeeded ? 1 : 2, OccurredAt = clock.GetUtcNow() });
        await db.SaveChangesAsync(ct);
    }

    private Guid RequireTransactionAndTenant()
    {
        if (db.Database.CurrentTransaction is null) throw new InvalidOperationException("A protected transaction is required.");
        var tenant = currentTenant.TenantId;
        return tenant == Guid.Empty ? throw new TenantContextUnavailableException() : tenant;
    }

    private async Task LockActiveAssignmentAsync(Guid assignmentId, CancellationToken ct)
    {
        if (assignmentId == Guid.Empty) throw new ArgumentException("Invalid platform attribution.");
        var assignment = await db.Set<PlatformAssignmentRecord>()
            .FromSqlInterpolated($"SELECT * FROM [PlatformAccessAssignments] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {assignmentId}")
            .AsNoTracking()
            .SingleOrDefaultAsync(ct);
        if (assignment is null || !assignment.IsActive || assignment.Permission != (int)PlatformPermission.SuperAdministrator)
            throw new InvalidOperationException("Platform attribution is unavailable.");
    }

    private async Task LockActiveTenantAsync(Guid tenantId, CancellationToken ct)
    {
        var tenant = await db.Set<Tenant>()
            .FromSqlInterpolated($"SELECT * FROM [Tenants] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {tenantId}")
            .AsNoTracking().SingleOrDefaultAsync(ct);
        if (tenant is null || !tenant.IsActive) throw new InvalidOperationException("Platform attribution is unavailable.");
    }
}
