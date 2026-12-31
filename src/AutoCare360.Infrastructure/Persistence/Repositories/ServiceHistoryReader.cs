using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore.Storage;
using AutoCare360.Application.ServiceHistory;
using AutoCare360.Domain.Service;
using AutoCare360.Domain.WorkExecution;
using AutoCare360.Domain.Estimates;
using AutoCare360.Domain.Claims;
using AutoCare360.Application.Tenancy;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.Infrastructure.Persistence.Repositories;

public sealed class ServiceHistoryReader(AutoCare360DbContext db, ICurrentTenant tenant) : IServiceHistoryReader
{
    // One statement gives count and page the same READ COMMITTED SNAPSHOT view.
    // The sentinel row preserves the count for empty and out-of-range pages.
    private const string Query = """
        WITH eligible AS (
            SELECT d.Id AS DeliveryId, d.CompletedAtUtc, d.OrderId, d.ExecutionId,
                   d.EstimateId, d.RevisionId, d.InvoiceId
            FROM VehicleDeliveries d
            JOIN RepairOrders o ON o.TenantId = d.TenantId AND o.Id = d.OrderId
            JOIN Vehicles v ON v.TenantId = o.TenantId AND v.Id = o.VehicleId AND v.CustomerId = o.CustomerId
            JOIN WorkExecutions w ON w.TenantId = d.TenantId AND w.Id = d.ExecutionId AND w.OrderId = o.Id
            JOIN WorkAuthorizations a ON a.TenantId = d.TenantId AND a.ExecutionId = w.Id
                AND a.Id = d.AuthorizationId AND a.Id = w.AuthorizationId
                AND a.EstimateId = d.EstimateId AND a.RevisionId = d.RevisionId
            JOIN Estimates e ON e.TenantId = d.TenantId AND e.Id = d.EstimateId AND e.RepairOrderId = o.Id
            JOIN EstimateRevisions r ON r.TenantId = d.TenantId AND r.EstimateId = e.Id
                AND r.Id = d.RevisionId AND r.Sequence = e.CurrentSequence
            JOIN BillingInvoices i ON i.TenantId = d.TenantId AND i.Id = d.InvoiceId AND i.OrderId = o.Id
                AND i.ExecutionId = w.Id AND i.AuthorizationId = a.Id
                AND i.EstimateId = e.Id AND i.RevisionId = r.Id
            JOIN WorkEvents inspection ON inspection.TenantId = d.TenantId AND inspection.ExecutionId = w.Id
                AND inspection.Sequence = d.InspectionSequence AND inspection.Action = 'inspect-approve'
            WHERE d.TenantId = @tenant AND o.VehicleId = @vehicle
              AND d.State = 'Completed' AND d.CompletedAtUtc IS NOT NULL
              AND o.Status = @open AND w.State = @closed AND e.Status = @approved
              AND i.State = 'Issued' AND i.IssuedAtUtc IS NOT NULL AND i.IssuedAtUtc <= d.CompletedAtUtc
              AND i.Total > 0 AND i.Total = i.Allocated
              AND i.Total = COALESCE((SELECT SUM(p.Amount) FROM BillingPayments p WHERE p.TenantId = d.TenantId
                  AND p.InvoiceId = i.Id AND p.RecordedAtUtc <= d.CompletedAtUtc), 0)
                - COALESCE((SELECT SUM(p.Amount) FROM BillingPaymentReversals pr JOIN BillingPayments p
                    ON p.TenantId = pr.TenantId AND p.Id = pr.PaymentId AND p.InvoiceId = pr.InvoiceId
                    WHERE pr.TenantId = d.TenantId AND pr.InvoiceId = i.Id AND pr.AtUtc <= d.CompletedAtUtc), 0)
              AND TRY_CONVERT(uniqueidentifier, JSON_VALUE(CASE WHEN ISJSON(i.SnapshotJson) = 1 THEN i.SnapshotJson ELSE '[]' END, '$.OrderId')) = o.Id
              AND TRY_CONVERT(uniqueidentifier, JSON_VALUE(CASE WHEN ISJSON(i.SnapshotJson) = 1 THEN i.SnapshotJson ELSE '[]' END, '$.ExecutionId')) = w.Id
              AND TRY_CONVERT(uniqueidentifier, JSON_VALUE(CASE WHEN ISJSON(i.SnapshotJson) = 1 THEN i.SnapshotJson ELSE '[]' END, '$.AuthorizationId')) = a.Id
              AND TRY_CONVERT(uniqueidentifier, JSON_VALUE(CASE WHEN ISJSON(i.SnapshotJson) = 1 THEN i.SnapshotJson ELSE '[]' END, '$.EstimateId')) = e.Id
              AND TRY_CONVERT(uniqueidentifier, JSON_VALUE(CASE WHEN ISJSON(i.SnapshotJson) = 1 THEN i.SnapshotJson ELSE '[]' END, '$.RevisionId')) = r.Id
              AND TRY_CONVERT(bigint, JSON_VALUE(CASE WHEN ISJSON(i.SnapshotJson) = 1 THEN i.SnapshotJson ELSE '[]' END, '$.InspectionSequence')) = inspection.Sequence
              AND EXISTS (SELECT 1 FROM EstimateEvents ee WHERE ee.TenantId = d.TenantId AND ee.EstimateId = e.Id
                  AND ee.RevisionId = r.Id AND ee.Action = 'approve' AND ee.VerifiedAtUtc IS NOT NULL
                  AND ee.EvidenceReference IS NOT NULL AND ee.VerifiedAtUtc <= a.VerifiedAtUtc)
              AND EXISTS (SELECT 1 FROM WorkEvents ae WHERE ae.TenantId = d.TenantId AND ae.ExecutionId = w.Id
                  AND ae.Action = 'authorize' AND ae.ActorId = a.ActorId AND ae.AtUtc = a.RecordedAtUtc
                  AND ae.Sequence < inspection.Sequence AND ae.AtUtc <= inspection.AtUtc
                  AND NOT EXISTS (SELECT 1 FROM WorkEvents later WHERE later.TenantId = d.TenantId
                      AND later.ExecutionId = w.Id AND later.Action = 'authorize' AND later.Sequence > ae.Sequence))
              AND a.RecordedAtUtc <= inspection.AtUtc AND a.VerifiedAtUtc <= inspection.AtUtc
              AND inspection.AtUtc <= i.IssuedAtUtc
              AND w.TechnicianId IS NOT NULL AND (
                  (inspection.ActorId <> w.TechnicianId
                   AND NOT EXISTS (SELECT 1 FROM WorkTasks t WHERE t.TenantId = d.TenantId AND t.ExecutionId = w.Id AND t.CreatedBy = inspection.ActorId)
                   AND NOT EXISTS (SELECT 1 FROM WorkRecords r2 WHERE r2.TenantId = d.TenantId AND r2.ExecutionId = w.Id AND r2.ActorId = inspection.ActorId))
                  OR EXISTS (SELECT 1 FROM PlatformOperationAuditEvents pa
                      JOIN GarageActors ga ON ga.TenantId = pa.TenantId AND ga.Id = pa.ActorId AND ga.Kind = 2
                      WHERE pa.TenantId = d.TenantId AND pa.TargetId = w.Id AND pa.ActorId = inspection.ActorId
                          AND pa.RelatedWorkSequence = inspection.Sequence AND pa.Operation = 155 AND pa.Outcome = 1)
              )
              AND NOT EXISTS (SELECT 1 FROM WorkEvents later WHERE later.TenantId = d.TenantId AND later.ExecutionId = w.Id
                  AND later.Sequence > inspection.Sequence AND later.Action <> 'close')
              AND EXISTS (SELECT 1 FROM WorkEvents closed WHERE closed.TenantId = d.TenantId AND closed.ExecutionId = w.Id
                  AND closed.Action = 'close' AND closed.Sequence > inspection.Sequence AND closed.AtUtc <= d.CompletedAtUtc)
              AND NOT EXISTS (SELECT 1 FROM InsuranceClaims c WHERE c.TenantId = d.TenantId AND c.RepairOrderId = o.Id
                  AND c.Status IN (@draftClaim, @submittedClaim, @reviewClaim))
        ), page AS (
            SELECT * FROM eligible ORDER BY CompletedAtUtc DESC, DeliveryId DESC
            OFFSET @offset ROWS FETCH NEXT @size ROWS ONLY
        )
        SELECT totals.TotalCount, p.DeliveryId, p.CompletedAtUtc, p.OrderId, p.ExecutionId,
               p.EstimateId, p.RevisionId, p.InvoiceId
        FROM (SELECT COUNT_BIG(*) AS TotalCount FROM eligible) totals
        OUTER APPLY (SELECT * FROM page) p
        ORDER BY p.CompletedAtUtc DESC, p.DeliveryId DESC
        """;

    public async Task<ServiceHistoryPage> ReadAsync(Guid vehicleId, int page, int size, CancellationToken ct)
    {
        var t = tenant.TenantId;
        // Check the actual database configuration rather than changing it.
        try
        {
            var rcsi = await db.Database.SqlQueryRaw<int>(
                "SELECT CAST(is_read_committed_snapshot_on AS int) AS [Value] FROM sys.databases WHERE database_id = DB_ID()")
                .SingleAsync(ct);
            return await ReadConsistentAsync(t, vehicleId, page, size, rcsi == 1, ct);
        }
        catch (DbException) { throw new HistoryUnavailableException(); }
    }

    // Used only by a caller that already holds the protected serializable
    // transaction; starting a nested transaction would fail and releasing it
    // early would break session/assignment revalidation.
    internal Task<ServiceHistoryPage> ReadWithinSerializableTransactionAsync(Guid vehicleId, int page, int size, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable)
            throw new InvalidOperationException("A serializable read transaction is required.");
        if (page < 1 || size is < 1 or > 100) throw new HistoryPagingException();
        return ReadPageAsync(tenant.TenantId, vehicleId, page, size, ct);
    }

    private async Task<ServiceHistoryPage> ReadConsistentAsync(Guid t, Guid vehicleId, int page, int size, bool rcsi, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                // Serializable uses shared read/range locks only when RCSI is unavailable.
                await using var transaction = await db.Database.BeginTransactionAsync(
                    rcsi ? IsolationLevel.ReadCommitted : IsolationLevel.Serializable, ct);
                var result = await ReadPageAsync(t, vehicleId, page, size, ct);
                await transaction.CommitAsync(ct);
                return result;
            }
            catch (SqlException ex) when (ex.Number == 1205 && attempt == 0) { }
            catch (SqlException ex) when (ex.Number == 1205) { throw new HistoryConflictException(); }
            catch (SqlException) { throw new HistoryUnavailableException(); }
        }
    }

    private async Task<ServiceHistoryPage> ReadPageAsync(Guid t, Guid vehicleId, int page, int size, CancellationToken ct)
    {
        if (!await db.Vehicles.AsNoTracking().AnyAsync(v => v.TenantId == t && v.Id == vehicleId, ct))
            throw new HistoryNotFoundException();
        // ADO executes the CTE directly; EF composes unmapped SQL inside a subquery,
        // which SQL Server does not permit for a leading WITH clause.
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = Query;
        void Parameter(string name, object value) => command.Parameters.Add(new SqlParameter(name, value));
        Parameter("@tenant", t); Parameter("@vehicle", vehicleId);
        Parameter("@open", (int)RepairOrderStatus.Open); Parameter("@closed", (int)ExecutionState.Closed);
        Parameter("@approved", (int)EstimateStatus.Approved);
        Parameter("@draftClaim", (int)InsuranceClaimStatus.Draft);
        Parameter("@submittedClaim", (int)InsuranceClaimStatus.Submitted);
        Parameter("@reviewClaim", (int)InsuranceClaimStatus.UnderReview);
        Parameter("@offset", ((long)page - 1) * size); Parameter("@size", size);
        var items = new List<ServiceHistoryItem>();
        long count = 0;
        await using var rows = await command.ExecuteReaderAsync(ct);
        while (await rows.ReadAsync(ct))
        {
            count = rows.GetInt64(0);
            if (!rows.IsDBNull(1))
                items.Add(new(rows.GetGuid(1), DateTime.SpecifyKind(rows.GetDateTime(2), DateTimeKind.Utc),
                    rows.GetGuid(3), rows.GetGuid(4), rows.GetGuid(5), rows.GetGuid(6), rows.GetGuid(7)));
        }
        return new(items, page, size, count);
    }
}
