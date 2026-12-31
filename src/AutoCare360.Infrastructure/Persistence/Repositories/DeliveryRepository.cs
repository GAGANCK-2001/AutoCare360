using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AutoCare360.Application.Delivery;
using AutoCare360.Application.Tenancy;
using AutoCare360.Domain.Billing;
using AutoCare360.Domain.Claims;
using AutoCare360.Domain.Delivery;
using AutoCare360.Domain.Estimates;
using AutoCare360.Domain.Service;
using AutoCare360.Domain.WorkExecution;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.Infrastructure.Persistence.Repositories;

public sealed class DeliveryRepository(AutoCare360DbContext db, ICurrentTenant tenant, TimeProvider clock) : IDeliveryRepository
{
    private Guid T => tenant.TenantId;
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private static string Version(VehicleDelivery d) => Convert.ToBase64String(d.RowVersion);

    // All writers use the same tenant lock order as BillingRepository. The protected
    // boundary also rechecks the live session and permission in this transaction.
    private async Task LockSources(CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null) throw new InvalidOperationException("Protected transaction required.");
        foreach (var prefix in new[] { "estimates:", "work:", "stock:", "billing:", "claims:", "delivery:" })
        {
            var resource = prefix + T.ToString("N");
            await db.Database.ExecuteSqlInterpolatedAsync($"DECLARE @r int; EXEC @r = sp_getapplock @Resource={resource}, @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=10000; IF @r < 0 THROW 51011, 'Delivery lock unavailable.', 1;", ct);
        }
    }

    private sealed record ReadySource(DeliverySource Dto, Guid Estimate, Guid Authorization, long Inspection, int? Odometer, OdometerUnit? Unit);
    private async Task<ReadySource> Source(Guid orderId, CancellationToken ct)
    {
        var order = await db.Set<RepairOrder>().AsNoTracking().Where(x => x.TenantId == T && x.Id == orderId)
            .Select(x => new { x.Status, x.RowVersion, x.Odometer, x.OdometerUnit }).SingleOrDefaultAsync(ct)
            ?? throw new DeliveryNotFoundException();
        if (order.Status != RepairOrderStatus.Open) throw NotReady();
        var work = await db.Set<WorkExecution>().AsNoTracking().Where(x => x.TenantId == T && x.OrderId == orderId)
            .Select(x => new { x.Id, x.State, x.AuthorizationId, x.RowVersion }).SingleOrDefaultAsync(ct) ?? throw NotReady();
        if (work.State != ExecutionState.Closed || work.AuthorizationId is null) throw NotReady();
        var auth = await db.Set<WorkAuthorization>().AsNoTracking().Where(x => x.TenantId == T && x.ExecutionId == work.Id && x.Id == work.AuthorizationId)
            .Select(x => new { x.Id, x.EstimateId, x.RevisionId }).SingleOrDefaultAsync(ct) ?? throw NotReady();
        var current = await db.Set<Estimate>().AsNoTracking().Where(x => x.TenantId == T && x.RepairOrderId == orderId && x.Id == auth.EstimateId && x.Status == EstimateStatus.Approved)
            .Select(x => new { x.Id, x.CurrentSequence, x.RowVersion }).SingleOrDefaultAsync(ct) ?? throw NotReady();
        var revision = await db.Set<EstimateRevision>().AsNoTracking().Where(x => x.TenantId == T && x.EstimateId == current.Id &&
            x.Id == auth.RevisionId && x.Sequence == current.CurrentSequence).Select(x => x.Id).SingleOrDefaultAsync(ct);
        if (revision == Guid.Empty || !await db.Set<EstimateEvent>().AnyAsync(x => x.TenantId == T && x.EstimateId == current.Id &&
            x.RevisionId == revision && x.Action == "approve" && x.VerifiedAtUtc != null && x.EvidenceReference != null, ct)) throw NotReady();
        var events = await db.Set<WorkEvent>().AsNoTracking().Where(x => x.TenantId == T && x.ExecutionId == work.Id)
            .OrderByDescending(x => x.Sequence).Select(x => new { x.Sequence, x.Action }).ToListAsync(ct);
        var inspection = events.FirstOrDefault(x => x.Action == "inspect-approve");
        var authorization = events.FirstOrDefault(x => x.Action == "authorize");
        if (inspection is null || authorization is null || authorization.Sequence >= inspection.Sequence ||
            events.FirstOrDefault()?.Action != "close" || events.Any(x => x.Sequence > inspection.Sequence && x.Action != "close")) throw NotReady();
        if (await db.Set<InsuranceClaim>().AnyAsync(x => x.TenantId == T && x.RepairOrderId == orderId &&
            (x.Status == InsuranceClaimStatus.Draft || x.Status == InsuranceClaimStatus.Submitted || x.Status == InsuranceClaimStatus.UnderReview), ct))
            throw new DeliveryConflictException("Resolve the pending claim before handover.");
        var invoice = await db.Set<Invoice>().AsNoTracking().Where(x => x.TenantId == T && x.OrderId == orderId)
            .Select(x => new { x.Id, x.State, x.ExecutionId, x.AuthorizationId, x.EstimateId, x.RevisionId, x.Total, x.Allocated, x.RowVersion, x.SnapshotJson })
            .SingleOrDefaultAsync(ct) ?? throw NotReady();
        if (invoice.State != InvoiceState.Issued || invoice.ExecutionId != work.Id || invoice.AuthorizationId != auth.Id ||
            invoice.EstimateId != current.Id || invoice.RevisionId != revision || invoice.Total != invoice.Allocated ||
            JsonSerializer.Deserialize<InvoiceSnapshot>(invoice.SnapshotJson)?.InspectionSequence != inspection.Sequence) throw NotReady();
        var version = Hash(JsonSerializer.Serialize(new { order = Convert.ToBase64String(order.RowVersion),
            work = Convert.ToBase64String(work.RowVersion), estimate = Convert.ToBase64String(current.RowVersion),
            invoice = Convert.ToBase64String(invoice.RowVersion), revision, auth.Id, inspection.Sequence }));
        return new(new(orderId, work.Id, invoice.Id, current.Id, revision, version), current.Id, auth.Id, inspection.Sequence, order.Odometer, order.OdometerUnit);
    }
    private static DeliveryConflictException NotReady() => new("Closed independently inspected work, current authorization and a matching fully paid issued invoice are required.");

    private async Task<DeliveryDto> Detail(VehicleDelivery d, CancellationToken ct)
    {
        var history = await db.Set<DeliveryEvent>().AsNoTracking().Where(x => x.TenantId == T && x.DeliveryId == d.Id)
            .OrderBy(x => x.AtUtc).ThenBy(x => x.Id).Select(x => new DeliveryEventDto(x.Action, x.ActorId, x.AtUtc, x.Reason)).ToListAsync(ct);
        return new(d.Id, d.OrderId, d.ExecutionId, d.InvoiceId, d.EstimateId, d.RevisionId, d.State, Version(d), d.SourceVersion,
            d.PlannedPickupUtc, d.Handover(), d.CompletedBy, d.CompletedAtUtc, history);
    }
    public async Task<DeliveryDto?> GetAsync(Guid id, CancellationToken ct)
    {
        var d = await db.Set<VehicleDelivery>().AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == T && x.Id == id, ct);
        return d is null ? null : await Detail(d, ct);
    }
    public async Task<DeliveryPage> ListAsync(int page, int size, CancellationToken ct)
    {
        DeliveryService.Page(page, size);
        var q = db.Set<VehicleDelivery>().AsNoTracking().Where(x => x.TenantId == T);
        var count = await q.CountAsync(ct); long offset = ((long)page - 1) * size;
        if (offset >= count) return new([], page, size, count);
        var rows = await q.OrderByDescending(x => x.PreparedAtUtc).ThenBy(x => x.Id).Skip((int)offset).Take(size).ToListAsync(ct);
        var result = new List<DeliveryDto>();
        foreach (var row in rows) result.Add(await Detail(row, ct));
        return new(result, page, size, count);
    }
    public async Task<DeliverySourcePage> EligibleAsync(int page, int size, CancellationToken ct)
    {
        DeliveryService.Page(page, size);
        // Page the candidate IDs in SQL, then check readiness without exposing financial data.
        var q = from w in db.Set<WorkExecution>().AsNoTracking()
            join o in db.Set<RepairOrder>().AsNoTracking() on new { w.TenantId, Id = w.OrderId } equals new { o.TenantId, o.Id }
            join i in db.Set<Invoice>().AsNoTracking() on new { w.TenantId, Id = w.OrderId } equals new { i.TenantId, Id = i.OrderId }
            join e in db.Set<Estimate>().AsNoTracking() on new { w.TenantId, Id = w.OrderId } equals new { e.TenantId, Id = e.RepairOrderId }
            join r in db.Set<EstimateRevision>().AsNoTracking() on new { Tenant = w.TenantId, Estimate = e.Id, Sequence = e.CurrentSequence }
                equals new { Tenant = (Guid?)r.TenantId, Estimate = r.EstimateId, Sequence = r.Sequence }
            where w.TenantId == T && o.Status == RepairOrderStatus.Open && w.State == ExecutionState.Closed &&
                w.AuthorizationId != null && e.Status == EstimateStatus.Approved && i.State == InvoiceState.Issued &&
                i.Total == i.Allocated && i.ExecutionId == w.Id && i.AuthorizationId == w.AuthorizationId &&
                i.EstimateId == e.Id && i.RevisionId == r.Id &&
                db.Set<WorkAuthorization>().Any(a => a.TenantId == T && a.ExecutionId == w.Id && a.Id == w.AuthorizationId && a.EstimateId == e.Id && a.RevisionId == r.Id) &&
                db.Set<EstimateEvent>().Any(a => a.TenantId == T && a.EstimateId == e.Id && a.RevisionId == r.Id && a.Action == "approve" && a.VerifiedAtUtc != null && a.EvidenceReference != null) &&
                db.Set<WorkEvent>().Any(i => i.TenantId == T && i.ExecutionId == w.Id && i.Action == "inspect-approve" &&
                    db.Set<WorkEvent>().Any(a => a.TenantId == T && a.ExecutionId == w.Id && a.Action == "authorize" && a.Sequence < i.Sequence) &&
                    !db.Set<WorkEvent>().Any(a => a.TenantId == T && a.ExecutionId == w.Id && a.Sequence > i.Sequence && a.Action != "close") &&
                    db.Set<WorkEvent>().Any(a => a.TenantId == T && a.ExecutionId == w.Id && a.Action == "close" && a.Sequence > i.Sequence)) &&
                !db.Set<VehicleDelivery>().Any(d => d.TenantId == T && d.OrderId == w.OrderId) &&
                !db.Set<InsuranceClaim>().Any(c => c.TenantId == T && c.RepairOrderId == w.OrderId &&
                    (c.Status == InsuranceClaimStatus.Draft || c.Status == InsuranceClaimStatus.Submitted || c.Status == InsuranceClaimStatus.UnderReview))
            orderby w.Id
            select w.OrderId;
        var count = await q.CountAsync(ct);
        long offset = ((long)page - 1) * size;
        if (offset >= count) return new([], page, size, count);
        var ids = await q.Skip((int)offset).Take(size).ToListAsync(ct);
        var ready = new List<DeliverySource>();
        foreach (var id in ids)
        {
            try { ready.Add((await Source(id, ct)).Dto); }
            catch (DeliveryConflictException) { } // Inspection or source changed since candidate selection.
            catch (DeliveryNotFoundException) { }
        }
        return new(ready, page, size, count);
    }
    public async Task<DeliveryDto> ExecuteAsync(DeliveryCommand c, Guid actor, CancellationToken ct) =>
        (await ExecuteWithReplayAsync(c, actor, ct)).Result;

    internal async Task<(DeliveryDto Result, bool Replayed)> ExecuteWithReplayAsync(DeliveryCommand c, Guid actor, CancellationToken ct)
    {
        await LockSources(ct);
        var fingerprint = Hash(JsonSerializer.Serialize(c with { Key = null }));
        var replay = await db.Set<DeliveryReplay>().SingleOrDefaultAsync(x => x.TenantId == T && x.ActorId == actor && x.Key == c.Key, ct);
        if (replay is not null)
        {
            if (replay.Fingerprint != fingerprint) throw new DeliveryConflictException("The key was used for another command.");
            return (JsonSerializer.Deserialize<DeliveryDto>(replay.Response)!, true);
        }
        var now = clock.GetUtcNow().UtcDateTime;
        VehicleDelivery d;
        string? reason = null;
        if (c.Action == "prepare")
        {
            var s = await Source(c.Id, ct);
            if (s.Dto.Version != c.SourceVersion) throw new DeliveryConflictException("Readiness changed. Reload before preparing.");
            if (await db.Set<VehicleDelivery>().AnyAsync(x => x.TenantId == T && x.OrderId == c.Id, ct))
                throw new DeliveryConflictException("A delivery already exists for this order.");
            d = new(T, c.Id, s.Dto.ExecutionId, s.Dto.InvoiceId, s.Estimate, s.Dto.RevisionId, s.Authorization,
                s.Inspection, s.Dto.Version, c.PlannedPickupUtc, actor, now);
            db.Add(d);
        }
        else
        {
            d = await db.Set<VehicleDelivery>().SingleOrDefaultAsync(x => x.TenantId == T && x.Id == c.Id, ct) ?? throw new DeliveryNotFoundException();
            if (Version(d) != c.Version) throw new DeliveryConflictException("Delivery changed. Reload before retrying.");
            if (c.Action == "complete")
            {
                var s = await Source(d.OrderId, ct);
                if (s.Dto.Version != d.SourceVersion) throw new DeliveryConflictException("Readiness changed since preparation. Cancel and review the sources.");
                d.Complete(c.Handover!, s.Odometer, s.Unit, actor, now);
            }
            else if (c.Action == "cancel") { reason = DeliveryRules.Reason(c.Reason); d.Cancel(reason); }
            else throw new DeliveryValidationException("action", "Unsupported action.");
        }
        db.Add(new DeliveryEvent(T, d.Id, actor, c.Action, now, reason));
        try
        {
            await db.SaveChangesAsync(ct);
            var result = await Detail(d, ct);
            db.Add(new DeliveryReplay(T, actor, c.Key!, fingerprint, JsonSerializer.Serialize(result)));
            await db.SaveChangesAsync(ct);
            return (result, false);
        }
        catch (DbUpdateConcurrencyException) { throw new DeliveryConflictException("Delivery changed. Reload before retrying."); }
    }
}
