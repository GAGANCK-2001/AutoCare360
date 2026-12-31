using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AutoCare360.Application.Claims;
using AutoCare360.Application.Tenancy;
using AutoCare360.Application.Users;
using AutoCare360.Domain.Claims;
using AutoCare360.Domain.Estimates;
using AutoCare360.Domain.Service;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.Infrastructure.Persistence.Repositories;

public sealed class ClaimRepository(AutoCare360DbContext db, ICurrentTenant tenant, TimeProvider clock) : IClaimRepository
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private static string Version(InsuranceClaim c) => Convert.ToBase64String(c.RowVersion);
    private async Task<(Guid Estimate, Guid Revision, decimal Amount, string Currency, DateTime ApprovedAfter)> ApprovedAsync(
        Guid orderId, Guid revisionId, Guid tid, CancellationToken ct)
    {
        var match = await (from o in db.Set<RepairOrder>().AsNoTracking()
            join e in db.Set<Estimate>().AsNoTracking() on new { o.TenantId, Order = o.Id } equals new { e.TenantId, Order = e.RepairOrderId }
            join r in db.Set<EstimateRevision>().AsNoTracking() on new { Tenant = e.TenantId, Estimate = e.Id, Sequence = e.CurrentSequence }
                equals new { Tenant = (Guid?)r.TenantId, Estimate = r.EstimateId, Sequence = r.Sequence }
            where o.TenantId == tid && o.Id == orderId && o.Status == RepairOrderStatus.Open &&
                e.Status == EstimateStatus.Approved && r.Id == revisionId
            select new { Estimate = e.Id, Revision = r.Id, r.SnapshotJson, r.SubmittedAtUtc }).SingleOrDefaultAsync(ct);
        if (match is null)
        {
            if (!await db.Set<RepairOrder>().AsNoTracking().AnyAsync(x => x.TenantId == tid && x.Id == orderId, ct) ||
                !await db.Set<EstimateRevision>().AsNoTracking().AnyAsync(x => x.TenantId == tid && x.Id == revisionId, ct))
                throw new ClaimNotFoundException();
            throw new ClaimConflictException("The order or approved revision is no longer eligible.");
        }
        var snapshot = JsonSerializer.Deserialize<PriceSnapshot>(match.SnapshotJson)!;
        var approvedAt = await db.Set<EstimateEvent>().AsNoTracking().Where(x => x.TenantId == tid && x.EstimateId == match.Estimate && x.RevisionId == match.Revision && x.Action == "approve").Select(x => (DateTime?)x.CreatedAtUtc).SingleOrDefaultAsync(ct) ?? throw new ClaimConflictException("The approved revision has no decision history.");
        return (match.Estimate, match.Revision, snapshot.Total, snapshot.Policy.Currency, approvedAt);
    }

    public async Task<ClaimDto> ExecuteAsync(ClaimCommand c, Guid actor, CancellationToken ct) =>
        (await ExecuteWithReplayAsync(c, actor, ct)).Result;

    // platformSelfReview is only for the unregistered platform boundary, which
    // authenticates the cookie and locks/revalidates session and assignment.
    // Actor identity alone is never proof of a platform login.
    internal async Task<(ClaimDto Result, bool Replayed)> ExecuteWithReplayAsync(ClaimCommand c, Guid actor, CancellationToken ct,
        bool preserveExpiredReplays = false, bool platformSelfReview = false)
    {
        if (db.Database.CurrentTransaction is null) throw new InvalidOperationException("A protected write transaction is required.");
        var tid = tenant.TenantId;
        var estimateResource = "estimates:" + tid.ToString("N");
        await db.Database.ExecuteSqlInterpolatedAsync($"DECLARE @r int; EXEC @r = sp_getapplock @Resource={estimateResource}, @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=10000; IF @r < 0 THROW 51003, 'Estimate lock unavailable.', 1;", ct);
        var resource = "claims:" + tid.ToString("N");
        await db.Database.ExecuteSqlInterpolatedAsync($"DECLARE @r int; EXEC @r = sp_getapplock @Resource={resource}, @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=10000; IF @r < 0 THROW 51004, 'Claim lock unavailable.', 1;", ct);
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(c with { Key = null }, Json))));
        if (c.Action is "create" or "amend")
        {
            var replay = await db.Set<ClaimReplay>().SingleOrDefaultAsync(x => x.TenantId == tid && x.ActorId == actor && x.Key == c.Key, ct);
            if (replay is not null && replay.ExpiresAtUtc > Now)
            {
                if (replay.Fingerprint != fingerprint) throw new ClaimConflictException("The key was used for a different request.");
                return (JsonSerializer.Deserialize<ClaimDto>(replay.Response, Json)!, true);
            }
            if (replay is not null)
            {
                if (preserveExpiredReplays) throw new ClaimConflictException("The expired idempotency key cannot be reused.");
                db.Remove(replay); await db.SaveChangesAsync(ct);
            }
        }
        var orderForDelivery = c.Action == "create" ? c.Id : await db.Set<InsuranceClaim>().Where(x => x.TenantId == tid && x.Id == c.Id).Select(x => (Guid?)x.RepairOrderId).SingleOrDefaultAsync(ct);
        if (orderForDelivery.HasValue && await db.Set<AutoCare360.Domain.Delivery.VehicleDelivery>().AnyAsync(x => x.TenantId == tid && x.OrderId == orderForDelivery && x.State == AutoCare360.Domain.Delivery.DeliveryState.Completed, ct))
            throw new ClaimConflictException("A completed handover requires a reviewed correction workflow.");
        var now = Now;
        InsuranceClaim claim;
        if (c.Action == "create")
        {
            var intake = c.Intake!;
            var approved = await ApprovedAsync(c.Id, intake.RevisionId, tid, ct);
            if (await db.Set<InsuranceClaim>().AnyAsync(x => x.TenantId == tid && x.RepairOrderId == c.Id, ct))
                throw new ClaimConflictException("This order already has a claim.");
            var counter = await db.Set<ClaimCounter>().SingleOrDefaultAsync(x => x.TenantId == tid, ct);
            long number;
            if (counter is null) { db.Add(new ClaimCounter(tid)); number = 1; } else number = counter.Allocate();
            claim = new(tid, c.Id, number, intake.Summary!, intake.IncidentDate, intake.Insurer!, now);
            claim.Bind(approved.Estimate, approved.Revision);
            db.Add(claim);
        }
        else
        {
            claim = await db.Set<InsuranceClaim>().SingleOrDefaultAsync(x => x.TenantId == tid && x.Id == c.Id, ct)
                ?? throw new ClaimNotFoundException();
            if (Version(claim) != c.Version) throw new ClaimConflictException("The claim changed. Reload before retrying.");
            switch (c.Action)
            {
                case "draft":
                    var draftApproved = await ApprovedAsync(claim.RepairOrderId, c.Intake!.RevisionId, tid, ct);
                    claim.Edit(c.Intake.Summary!, c.Intake.IncidentDate, c.Intake.Insurer!, now);
                    claim.Bind(draftApproved.Estimate, draftApproved.Revision); break;
                case "submit":
                case "amend":
                    if (c.Action == "submit" && claim.RevisionId != c.RevisionId)
                        throw new ClaimConflictException("The draft revision changed.");
                    var approved = await ApprovedAsync(claim.RepairOrderId, c.RevisionId!.Value, tid, ct);
                    var earliest = approved.ApprovedAfter;
                    if (c.Action == "amend")
                    {
                        var previous = await db.Set<ClaimSubmission>().Where(x => x.TenantId == tid && x.ClaimId == claim.Id)
                            .OrderByDescending(x => x.Sequence).Select(x => (DateTime?)x.SubmittedAtUtc).FirstOrDefaultAsync(ct);
                        if (previous is not null && previous > earliest) earliest = previous.Value;
                    }
                    c.Consent!.Validate(approved.Revision, claim.Insurer, earliest, now);
                    claim.Bind(approved.Estimate, approved.Revision);
                    claim.Submit(actor, c.Action == "amend", now);
                    db.Add(new ClaimSubmission(tid, claim.Id, claim.RepairOrderId, approved.Estimate, approved.Revision,
                        claim.CurrentSequence, approved.Amount, approved.Currency, c.Consent, actor, now));
                    break;
                case "review":
                    if (platformSelfReview && claim.SubmittedById == actor)
                    {
                        var platformActor = await db.Set<GarageActorRecord>().SingleOrDefaultAsync(x =>
                            x.TenantId == tid && x.Id == actor && x.Kind == 2 && x.EmployeeId == null && x.PlatformAssignmentId != null, ct);
                        if (platformActor?.PlatformAssignmentId is not { } assignmentId ||
                            !await db.Set<PlatformAssignmentRecord>().AnyAsync(x => x.Id == assignmentId && x.IsActive &&
                                x.Permission == (int)PlatformPermission.SuperAdministrator, ct))
                            throw new ClaimConflictException("Platform review attribution is unavailable.");
                        claim.ReviewBySamePlatformActor(actor, now);
                    }
                    else claim.Review(actor, now);
                    break;
                case "decide":
                    var submission = await db.Set<ClaimSubmission>().SingleOrDefaultAsync(x => x.TenantId == tid &&
                        x.ClaimId == claim.Id && x.Sequence == claim.CurrentSequence && x.Id == c.SubmissionId, ct)
                        ?? throw new ClaimConflictException("The submission changed. Reload before retrying.");
                    var outcome = c.Outcome == "Approved" ? ClaimOutcome.Approved : ClaimOutcome.Rejected;
                    claim.Decide(outcome, c.Reason, now);
                    db.Add(new ClaimDecision(tid, submission.Id, outcome, outcome == ClaimOutcome.Approved ? submission.Amount : 0m,
                        submission.Currency, c.EvidenceReference!, outcome == ClaimOutcome.Rejected ? c.Reason : null, actor, now));
                    break;
                case "close": claim.Close(c.Reason, now); break;
                default: throw new ClaimValidationException("action", "Invalid operation.");
            }
        }
        // The serialized claim write lock makes the per-claim event sequence deterministic.
        var eventSequence = c.Action == "create" ? 1 : 1 + await db.Set<InsuranceClaimEvent>()
            .CountAsync(x => x.TenantId == tid && x.ClaimId == claim.Id, ct);
        db.Add(new InsuranceClaimEvent(tid, claim.Id, eventSequence, c.Action, actor, now, c.Action == "close" ? c.Reason : null));
        try
        {
            await db.SaveChangesAsync(ct);
            var dto = await MapAsync(claim, ct);
            if (c.Action is "create" or "amend")
            {
                db.Add(new ClaimReplay(tid, actor, c.Key!, fingerprint, JsonSerializer.Serialize(dto, Json), now.AddHours(24)));
                await db.SaveChangesAsync(ct);
            }
            return (dto, false);
        }
        catch (DbUpdateConcurrencyException) { throw new ClaimConflictException("The claim changed. Reload before retrying."); }
    }

    private async Task<ClaimDto> MapAsync(InsuranceClaim c, CancellationToken ct)
    {
        var tid = tenant.TenantId;
        var submissions = await db.Set<ClaimSubmission>().AsNoTracking().Where(x => x.TenantId == tid && x.ClaimId == c.Id)
            .OrderBy(x => x.Sequence).Select(x => new ClaimSubmissionDto(x.Id, x.Sequence, x.EstimateId, x.RevisionId,
                x.Amount, x.Currency, x.Recipient, x.Scope, x.Method, x.VerifiedAtUtc, x.SubmittedById, x.SubmittedAtUtc)).ToListAsync(ct);
        var decisions = await (from d in db.Set<ClaimDecision>().AsNoTracking()
            join s in db.Set<ClaimSubmission>().AsNoTracking() on new { d.TenantId, Id = d.SubmissionId } equals new { s.TenantId, s.Id }
            where d.TenantId == tid && s.ClaimId == c.Id orderby s.Sequence
            select new ClaimDecisionDto(d.SubmissionId, d.Outcome, d.Amount, d.Currency, d.Reason, d.ActorId, d.DecidedAtUtc)).ToListAsync(ct);
        var events = await db.Set<InsuranceClaimEvent>().AsNoTracking().Where(x => x.TenantId == tid && x.ClaimId == c.Id)
            .OrderBy(x => x.Sequence).Select(x => new ClaimEventDto(x.Sequence, x.Action, x.ActorId, x.AtUtc, x.Reason)).ToListAsync(ct);
        return new(c.Id, c.RepairOrderId, c.EstimateId, c.RevisionId, c.Number, c.ClaimNumber, c.Status, c.Summary, c.IncidentDate, c.Insurer,
            c.SubmittedById, c.ReviewedById, Version(c), submissions, decisions, events);
    }
    public async Task<ClaimDto?> GetAsync(Guid id, CancellationToken ct)
    {
        var c = await db.Set<InsuranceClaim>().AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenant.TenantId && x.Id == id, ct);
        return c is null ? null : await MapAsync(c, ct);
    }
    public async Task<ClaimPage> ListAsync(int page, int size, CancellationToken ct)
    {
        var q = db.Set<InsuranceClaim>().AsNoTracking().Where(x => x.TenantId == tenant.TenantId);
        var count = await q.CountAsync(ct); var offset = ((long)page - 1) * size;
        if (offset >= count) return new([], page, size, count);
        var rows = await q.OrderByDescending(x => x.Number).ThenBy(x => x.Id).Skip((int)offset).Take(size).ToListAsync(ct);
        var result = new List<ClaimDto>();
        foreach (var row in rows) result.Add(await MapAsync(row, ct));
        return new(result, page, size, count);
    }
    public async Task<EligibleClaimOrder?> ApprovedRevisionAsync(Guid claimId, CancellationToken ct)
    {
        var tid = tenant.TenantId;
        var row = await (from c in db.Set<InsuranceClaim>().AsNoTracking()
            join o in db.Set<RepairOrder>().AsNoTracking() on new { c.TenantId, Id = c.RepairOrderId } equals new { o.TenantId, o.Id }
            join e in db.Set<Estimate>().AsNoTracking() on new { o.TenantId, Order = o.Id } equals new { e.TenantId, Order = e.RepairOrderId }
            join r in db.Set<EstimateRevision>().AsNoTracking() on new { Tenant = e.TenantId, Estimate = e.Id, Sequence = e.CurrentSequence }
                equals new { Tenant = (Guid?)r.TenantId, Estimate = r.EstimateId, Sequence = r.Sequence }
            where c.TenantId == tid && c.Id == claimId && o.Status == RepairOrderStatus.Open && e.Status == EstimateStatus.Approved &&
                db.Set<EstimateEvent>().Any(h => h.TenantId == tid && h.EstimateId == e.Id && h.RevisionId == r.Id && h.Action == "approve")
            select new { Order = o.Id, o.Number, Estimate = e.Id, Revision = r.Id, r.Total, r.SnapshotJson }).SingleOrDefaultAsync(ct);
        return row is null ? null : new(row.Order, "RO-" + row.Number.ToString("D8", System.Globalization.CultureInfo.InvariantCulture),
            row.Estimate, row.Revision, row.Total, JsonSerializer.Deserialize<PriceSnapshot>(row.SnapshotJson)!.Policy.Currency);
    }
    public async Task<IReadOnlyList<EligibleClaimOrder>> EligibleAsync(int page, int size, CancellationToken ct)
    {
        var offset = ((long)page - 1) * size;
        if (offset > int.MaxValue) return [];
        var tid = tenant.TenantId;
        var rows = await (from o in db.Set<RepairOrder>().AsNoTracking()
            join e in db.Set<Estimate>().AsNoTracking() on new { o.TenantId, Order = o.Id } equals new { e.TenantId, Order = e.RepairOrderId }
            join r in db.Set<EstimateRevision>().AsNoTracking() on new { Tenant = e.TenantId, Estimate = e.Id, Sequence = e.CurrentSequence }
                equals new { Tenant = (Guid?)r.TenantId, Estimate = r.EstimateId, Sequence = r.Sequence }
            where o.TenantId == tid && o.Status == RepairOrderStatus.Open && e.Status == EstimateStatus.Approved &&
                !db.Set<InsuranceClaim>().Any(c => c.TenantId == tid && c.RepairOrderId == o.Id)
            orderby o.Number descending, o.Id
            select new { Order = o.Id, o.Number, Estimate = e.Id, Revision = r.Id, r.Total, r.SnapshotJson })
            .Skip((int)offset).Take(size).ToListAsync(ct);
        return rows.Select(x => new EligibleClaimOrder(x.Order, "RO-" + x.Number.ToString("D8", System.Globalization.CultureInfo.InvariantCulture),
            x.Estimate, x.Revision, x.Total, JsonSerializer.Deserialize<PriceSnapshot>(x.SnapshotJson)!.Policy.Currency)).ToArray();
    }
}
