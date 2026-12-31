using AutoCare360.Domain.WorkExecution;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AutoCare360.Application.Estimates;
using AutoCare360.Application.Tenancy;
using AutoCare360.Domain.Estimates;
using AutoCare360.Domain.Service;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.Infrastructure.Persistence.Repositories;

public interface IEstimatePricingPolicies
{
    PricingPolicy Get(Guid tenant);
}

public sealed class EstimateRepository(AutoCare360DbContext db, ICurrentTenant tenant, TimeProvider clock,
    IEstimatePricingPolicies policies) : IEstimateRepository
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private static string Version(Estimate e) => Convert.ToBase64String(e.RowVersion);
    public async Task<EstimateDto> ExecuteAsync(EstimateCommand c, Guid actor, CancellationToken ct)
        => (await ExecuteWithReplayAsync(c, actor, ct)).Result;

    internal async Task<(EstimateDto Result, bool Replayed)> ExecuteWithReplayAsync(EstimateCommand c, Guid actor, CancellationToken ct,
        bool preserveExpiredReplays = false)
    {
        if (db.Database.CurrentTransaction is null) throw new InvalidOperationException("A protected write transaction is required.");
        var tid = tenant.TenantId;
        // Serialize estimate writes within the tenant, including number allocation and replay.
        var resource = "estimates:" + tid.ToString("N");
        await db.Database.ExecuteSqlInterpolatedAsync($"DECLARE @r int; EXEC @r = sp_getapplock @Resource={resource}, @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=10000; IF @r < 0 THROW 51003, 'Estimate lock unavailable.', 1;", ct);
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(c with { Key = null }, Json))));
        if (c.Action is "create" or "revise")
        {
            var replay = await db.Set<EstimateReplay>().SingleOrDefaultAsync(x => x.TenantId == tid && x.ActorId == actor && x.Key == c.Key, ct);
            if (replay is not null && replay.ExpiresAtUtc > Now)
            {
                if (replay.Fingerprint != fingerprint) throw new EstimateConflictException("The key was used for a different request.");
                return (JsonSerializer.Deserialize<EstimateDto>(replay.Response, Json)!, true);
            }
            if (replay is not null)
            {
                if (preserveExpiredReplays) throw new EstimateConflictException("The expired idempotency key cannot be reused.");
                db.Remove(replay); await db.SaveChangesAsync(ct);
            }
        }
        var now = Now;
        Estimate e;
        EstimateRevision revision;
        if (c.Action == "create")
        {
            if (!await db.Set<RepairOrder>().AnyAsync(x => x.TenantId == tid && x.Id == c.Id && x.Status == RepairOrderStatus.Open, ct))
                throw new EstimateNotFoundException();
            if (await db.Set<Estimate>().AnyAsync(x => x.TenantId == tid && x.RepairOrderId == c.Id, ct))
                throw new EstimateConflictException("This order already has an estimate.");
            var snapshot = EstimatePricing.Calculate(c.Draft?.Lines, policies.Get(tid));
            var counter = await db.Set<EstimateCounter>().SingleOrDefaultAsync(x => x.TenantId == tid, ct);
            long number;
            if (counter is null) { db.Add(new EstimateCounter(tid)); number = 1; }
            else number = counter.Allocate();
            e = new Estimate(tid, c.Id, number, actor, now); db.Add(e);
            revision = new(tid, e.Id, 1, snapshot, actor, now); db.Add(revision);
        }
        else
        {
            e = await db.Set<Estimate>().SingleOrDefaultAsync(x => x.TenantId == tid && x.Id == c.Id, ct)
                ?? throw new EstimateNotFoundException();
            if (Version(e) != c.Version) throw new EstimateConflictException("The estimate changed. Reload before retrying.");
            revision = await db.Set<EstimateRevision>().SingleAsync(x => x.TenantId == tid && x.EstimateId == e.Id && x.Sequence == e.CurrentSequence, ct);
            switch (c.Action)
            {
                case "draft":
                    var draft = EstimatePricing.Calculate(c.Draft?.Lines, policies.Get(tid));
                    e.DraftChanged(now); revision.Replace(draft); break;
                case "submit":
                    // Require the reviewed draft to match the current configured policy.
                    var current = revision.Snapshot();
                    if (current.Policy != policies.Get(tid)) throw new EstimateConflictException("Pricing policy changed. Update the draft before submitting.");
                    e.Submit(now); revision.Submit(now); break;
                case "revise":
                    var next = EstimatePricing.Calculate(c.Draft?.Lines, policies.Get(tid));
                    e.Revise(now); revision = new(tid, e.Id, e.CurrentSequence, next, actor, now); db.Add(revision); break;
                case "approve":
                case "decline":
                    if (revision.Id != c.RevisionId) throw new EstimateConflictException("The revision changed. Reload before retrying.");
                    c.Evidence!.Validate(now);
                    if (revision.SubmittedAtUtc is null || c.Evidence.VerifiedAtUtc < revision.SubmittedAtUtc.Value)
                        throw new EstimateValidationException("evidence", "Consent must be verified after this revision was submitted.");
                    e.Decide(c.Action == "approve", revision.ExpiresAtUtc, now); break;
                case "cancel": e.Cancel(now); break;
                default: throw new EstimateValidationException("action", "Invalid operation.");
            }
        }
        if (c.Action == "revise")
        {
            var work = await db.Set<WorkExecution>().SingleOrDefaultAsync(x => x.TenantId == tid && x.OrderId == e.RepairOrderId, ct);
            if (work is not null && work.State is ExecutionState.InProgress or ExecutionState.AwaitingInspection or ExecutionState.Completed)
            {
                work.Transition("pause"); work.Revoke();
                db.Add(new WorkEvent(tid, work.Id, work.ChangeNumber, actor, "scope-changed", "Estimate revision changed.", now));
            }
            else if (work is not null && work.State is ExecutionState.Ready or ExecutionState.Paused) { work.Revoke(); db.Add(new WorkEvent(tid,work.Id,work.ChangeNumber,actor,"scope-changed","Estimate revision changed.",now)); }
        }
        if (await db.Set<AutoCare360.Domain.Delivery.VehicleDelivery>().AnyAsync(x => x.TenantId == tid && x.OrderId == e.RepairOrderId && x.State == AutoCare360.Domain.Delivery.DeliveryState.Completed, ct))
            throw new EstimateConflictException("A completed handover requires a reviewed correction workflow.");
        db.Add(new EstimateEvent(tid, e.Id, revision.Id, actor, c.Action, now, c.Reason?.Trim(), c.Evidence));
        try
        {
            await db.SaveChangesAsync(ct);
            var dto = await MapAsync(e, ct);
            if (c.Action is "create" or "revise")
            {
                db.Add(new EstimateReplay(tid, actor, c.Key!, fingerprint, JsonSerializer.Serialize(dto, Json), now.AddHours(24)));
                await db.SaveChangesAsync(ct);
            }
            return (dto, false);
        }
        catch (DbUpdateConcurrencyException) { throw new EstimateConflictException("The estimate changed. Reload before retrying."); }
    }

    private async Task<EstimateDto> MapAsync(Estimate e, CancellationToken ct)
    {
        var revisions = await db.Set<EstimateRevision>().AsNoTracking().Where(x => x.TenantId == e.TenantId && x.EstimateId == e.Id)
            .OrderBy(x => x.Sequence).ToListAsync(ct);
        var rows = revisions.Select(x => new EstimateRevisionDto(x.Id, x.Sequence, x.Snapshot(), x.SubmittedAtUtc, x.ExpiresAtUtc)).ToArray();
        var history = await db.Set<EstimateEvent>().AsNoTracking().Where(x => x.TenantId == e.TenantId && x.EstimateId == e.Id)
            .OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id).Select(x => new EstimateHistoryDto(x.Action, x.RevisionId, x.ActorId, x.CreatedAtUtc, x.Reason, x.EvidenceMethod, x.VerifiedAtUtc)).ToListAsync(ct);
        var current = rows.Single(x => x.Sequence == e.CurrentSequence);
        var status = e.Status == EstimateStatus.Submitted && current.ExpiresAtUtc <= Now ? EstimateStatus.Expired : e.Status;
        return new(e.Id, e.RepairOrderId, e.EstimateNumber, status, Version(e), current, rows, history);
    }
    public async Task<EstimateDto?> GetAsync(Guid id, CancellationToken ct)
    {
        var e = await db.Set<Estimate>().AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenant.TenantId && x.Id == id, ct);
        return e is null ? null : await MapAsync(e, ct);
    }
    public async Task<EstimatePage> ListAsync(int page, int size, CancellationToken ct)
    {
        var query = db.Set<Estimate>().AsNoTracking().Where(x => x.TenantId == tenant.TenantId);
        var count = await query.CountAsync(ct); var offset = ((long)page - 1) * size;
        if (offset >= count) return new([], page, size, count);
        var rows = await query.OrderByDescending(x => x.Number).ThenBy(x => x.Id).Skip((int)offset).Take(size).ToListAsync(ct);
        var result = new List<EstimateDto>();
        foreach (var row in rows) result.Add(await MapAsync(row, ct));
        return new(result, page, size, count);
    }
}
