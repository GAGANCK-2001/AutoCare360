using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AutoCare360.Application.Billing;
using AutoCare360.Application.Tenancy;
using AutoCare360.Application.Users;
using AutoCare360.Domain.Billing;
using AutoCare360.Domain.Estimates;
using AutoCare360.Domain.Inventory;
using AutoCare360.Domain.Service;
using AutoCare360.Domain.WorkExecution;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.Infrastructure.Persistence.Repositories;

public sealed class BillingRepository(AutoCare360DbContext db, ICurrentTenant tenant, TimeProvider clock,
    IEstimatePricingPolicies policies) : IBillingRepository
{
    private Guid T => tenant.TenantId;
    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private static string Version(Invoice i) => Convert.ToBase64String(i.RowVersion);
    private async Task<InvoiceSnapshot> Sources(Guid order, CancellationToken ct)
    {
        if (!await db.Set<RepairOrder>().AnyAsync(x => x.TenantId == T && x.Id == order && x.Status == RepairOrderStatus.Open, ct))
            throw new BillingNotFoundException();
        var w = await db.Set<WorkExecution>().SingleOrDefaultAsync(x => x.TenantId == T && x.OrderId == order, ct)
            ?? throw new BillingConflictException("Closed inspected work is required.");
        if (w.State != ExecutionState.Closed || w.AuthorizationId is null)
            throw new BillingConflictException("Close the independently inspected execution first.");
        var inspection = await db.Set<WorkEvent>().Where(x => x.TenantId == T && x.ExecutionId == w.Id && x.Action == "inspect-approve")
            .OrderByDescending(x => x.Sequence).FirstOrDefaultAsync(ct) ?? throw new BillingConflictException("Inspection evidence is required.");
        var lastAction = await db.Set<WorkEvent>().Where(x => x.TenantId == T && x.ExecutionId == w.Id)
            .OrderByDescending(x => x.Sequence).Select(x => x.Action).FirstAsync(ct);
        var lastApproval = await db.Set<WorkEvent>().Where(x => x.TenantId == T && x.ExecutionId == w.Id && x.Action == "authorize")
            .OrderByDescending(x => x.Sequence).Select(x => (long?)x.Sequence).FirstOrDefaultAsync(ct);
        if (lastAction != "close" || lastApproval is null || lastApproval >= inspection.Sequence ||
            await db.Set<WorkEvent>().AnyAsync(x => x.TenantId == T && x.ExecutionId == w.Id && x.Sequence > inspection.Sequence && x.Action != "close", ct))
            throw new BillingConflictException("Inspection must cover the current authorization and final work.");
        var auth = await db.Set<WorkAuthorization>().SingleAsync(x => x.TenantId == T && x.ExecutionId == w.Id && x.Id == w.AuthorizationId, ct);
        var estimate = await db.Set<Estimate>().SingleOrDefaultAsync(x => x.TenantId == T && x.RepairOrderId == order, ct)
            ?? throw new BillingConflictException("An approved estimate is required.");
        if (estimate.Status != EstimateStatus.Approved || auth.EstimateId != estimate.Id)
            throw new BillingConflictException("The current estimate is not authorized.");
        var revision = await db.Set<EstimateRevision>().SingleAsync(x => x.TenantId == T && x.EstimateId == estimate.Id && x.Sequence == estimate.CurrentSequence, ct);
        if (revision.Id != auth.RevisionId || !await db.Set<EstimateEvent>().AnyAsync(x => x.TenantId == T &&
            x.EstimateId == estimate.Id && x.RevisionId == revision.Id && x.Action == "approve" && x.VerifiedAtUtc != null, ct))
            throw new BillingConflictException("The authorized revision changed.");
        var pricing = revision.Snapshot();
        if (pricing.Policy != policies.Get(T))
            throw new BillingConflictException("The approved pricing policy changed. Review the estimate before billing.");
        var tasks = await db.Set<WorkTask>().Where(x => x.TenantId == T && x.ExecutionId == w.Id).OrderBy(x => x.Id).ToListAsync(ct);
        var records = await db.Set<WorkRecord>().Where(x => x.TenantId == T && x.ExecutionId == w.Id).OrderBy(x => x.Id).ToListAsync(ct);
        var stock = await db.Set<WorkStockEntry>().Where(x => x.TenantId == T && x.ExecutionId == w.Id).OrderBy(x => x.Id).ToListAsync(ct);
        // A changed revision or correction needs explicit reconciliation before billing.
        if (tasks.Any(x => x.AuthorizationId != auth.Id) || records.Any(x => x.Kind is "correct" or "request-correction") ||
            stock.Any(x => x.AuthorizationId != auth.Id))
            throw new BillingConflictException("Prior scope or corrections require reviewed reconciliation.");
        var lines = new List<BillSource>();
        for (int index = 0; index < pricing.Lines.Count; index++)
        {
            var p = pricing.Lines[index];
            var matches = tasks.Where(x => x.EstimateLineIndex == index && x.Completed).ToArray();
            if (matches.Length != 1) throw new BillingConflictException("Each approved line needs one completed task.");
            var task = matches[0];
            if (p.Type == EstimateLineType.Labor)
            {
                // Existing labor records lack a task link. Only a single labor line and a single
                // matching duration can be mapped without inventing a cross-line association.
                var labor = records.Where(x => x.Kind == "labor" && x.AuthorizationId == auth.Id).ToArray();
                if (pricing.Lines.Count(x => x.Type == EstimateLineType.Labor) != 1 || labor.Length != 1 || labor[0].Quantity != p.Quantity)
                    throw new BillingConflictException("Labor requires an unambiguous recorded quantity.");
                lines.Add(new(index, task.Id, labor[0].Id, [], [], p.Quantity, p));
            }
            else if (p.Type == EstimateLineType.Part)
            {
                var entries = stock.Where(x => x.TaskId == task.Id).ToArray();
                var issues = entries.Where(x => x.Kind == "issue").ToArray();
                var returns = entries.Where(x => x.Kind == "return").ToArray();
                if (task.PartId is null || issues.Length == 0 || returns.Any(r => !issues.Any(i => i.Id == r.IssueId)) ||
                    issues.Any(i => returns.Where(r => r.IssueId == i.Id).Sum(r => r.Quantity) > i.Quantity) ||
                    issues.Sum(x => x.Quantity) - returns.Sum(x => x.Quantity) != p.Quantity)
                    throw new BillingConflictException("Part issues and returns must reconcile to the approved quantity.");
                lines.Add(new(index, task.Id, null, issues.Select(x => x.Id).ToArray(), returns.Select(x => x.Id).ToArray(), p.Quantity, p));
            }
            else throw new BillingConflictException("Fee completion requires a reviewed source mapping.");
        }
        return BillingRules.Snapshot(order, w.Id, auth.Id, estimate.Id, revision.Id, inspection.Sequence, pricing, lines);
    }
    public async Task<InvoiceDto> ExecuteAsync(BillingCommand c, Guid actor, CancellationToken ct) =>
        (await ExecuteWithReplayAsync(c, actor, ct)).Result;

    // platformActor is used only by a protected unregistered boundary after
    // authenticating and locking the platform session and assignment.
    internal async Task<(InvoiceDto Result, bool Replayed, bool SelfReversal)> ExecuteWithReplayAsync(
        BillingCommand c, Guid actor, CancellationToken ct, bool platformActor = false)
    {
        if (db.Database.CurrentTransaction is null) throw new InvalidOperationException("Protected transaction required.");
        foreach (var prefix in new[] { "estimates:", "work:", "stock:", "billing:" })
        {
            var resource = prefix + T.ToString("N");
            await db.Database.ExecuteSqlInterpolatedAsync($"DECLARE @r int; EXEC @r = sp_getapplock @Resource={resource}, @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=10000; IF @r < 0 THROW 51010, 'Billing lock unavailable.', 1;", ct);
        }
        var fp = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(c with { Key = null }))));
        var replay = await db.Set<BillingReplay>().SingleOrDefaultAsync(x => x.TenantId == T && x.ActorId == actor && x.Key == c.Key, ct);
        if (replay is not null)
        {
            if (replay.Fingerprint != fp) throw new BillingConflictException("The key was used for another command.");
            return (JsonSerializer.Deserialize<InvoiceDto>(replay.Response)!, true, false);
        }
        var now = Now;
        Invoice invoice;
        var selfReversal = false;
        if (c.Action == "create")
        {
            var snapshot = await Sources(c.Id, ct);
            var execution = await db.Set<WorkExecution>().SingleAsync(x => x.TenantId == T && x.Id == snapshot.ExecutionId, ct);
            if (snapshot.RevisionId != c.RevisionId || Convert.ToBase64String(execution.RowVersion) != c.ExecutionVersion)
                throw new BillingConflictException("The approved revision or execution changed. Reload before drafting.");
            if (await db.Set<Invoice>().AnyAsync(x => x.TenantId == T && x.OrderId == c.Id, ct))
                throw new BillingConflictException("An invoice already exists for this order.");
            invoice = new(T, snapshot, actor, now); db.Add(invoice);
        }
        else
        {
            invoice = await db.Set<Invoice>().SingleOrDefaultAsync(x => x.TenantId == T && x.Id == c.Id, ct) ?? throw new BillingNotFoundException();
            if (Version(invoice) != c.Version) throw new BillingConflictException("Invoice changed. Reload before retrying.");
            switch (c.Action)
            {
                case "draft":
                case "issue":
                    var current = await Sources(invoice.OrderId, ct);
                    if (c.Action == "draft") invoice.RefreshDraft(current);
                    else
                    {
                        if (JsonSerializer.Serialize(current) != invoice.SnapshotJson)
                            throw new BillingConflictException("Refresh the draft before issuing.");
                        var counter = await db.Set<InvoiceCounter>().SingleOrDefaultAsync(x => x.TenantId == T, ct);
                        long n;
                        if (counter is null) { db.Add(new InvoiceCounter(T)); n = 1; } else n = counter.Allocate();
                        invoice.Issue(n, now);
                        foreach (var line in current.Lines)
                        {
                            db.Add(new InvoiceSourceLink(T, invoice.Id, line.LineIndex, line.TaskId, null, null));
                            if (line.LaborRecordId.HasValue) db.Add(new InvoiceSourceLink(T, invoice.Id, line.LineIndex, null, line.LaborRecordId, null));
                            foreach (var stockId in line.IssueIds.Concat(line.ReturnIds))
                                db.Add(new InvoiceSourceLink(T, invoice.Id, line.LineIndex, null, null, stockId));
                        }
                    }
                    break;
                case "payment":
                    var amount = BillingRules.Amount(c.Amount ?? 0, invoice.Snapshot().Policy);
                    if (c.Currency != invoice.Currency || c.ReceivedAtUtc > now)
                        throw new BillingValidationException("payment", "Use the invoice currency and a non-future received time.");
                    if (await db.Set<Payment>().AnyAsync(x => x.TenantId == T && x.Reference == c.Reference, ct))
                        throw new BillingConflictException("Payment reference already recorded.");
                    invoice.Allocate(amount);
                    var payment = new Payment(T, invoice.Id, amount, invoice.Currency, c.Reference!, c.Method!, c.ReceivedAtUtc!.Value, actor, now);
                    db.Add(payment); db.Add(new BillingEvent(T, invoice.Id, actor, "payment", now, payment.Id));
                    break;
                case "reverse":
                    if (await db.Set<AutoCare360.Domain.Delivery.VehicleDelivery>().AnyAsync(x => x.TenantId == T && x.InvoiceId == invoice.Id && x.State == AutoCare360.Domain.Delivery.DeliveryState.Completed, ct))
                        throw new BillingConflictException("A completed handover requires a reviewed financial correction workflow.");
                    var original = await db.Set<Payment>().SingleOrDefaultAsync(x => x.TenantId == T && x.InvoiceId == invoice.Id && x.Id == c.PaymentId, ct)
                        ?? throw new BillingNotFoundException();
                    selfReversal = original.ActorId == actor;
                    if (selfReversal)
                    {
                        if (!platformActor) throw new BillingConflictException("A different employee must reverse the payment.");
                        var platform = await db.Set<GarageActorRecord>().SingleOrDefaultAsync(x => x.TenantId == T && x.Id == actor &&
                            x.Kind == 2 && x.EmployeeId == null && x.PlatformAssignmentId != null, ct);
                        if (platform?.PlatformAssignmentId is not { } assignmentId ||
                            !await db.Set<PlatformAssignmentRecord>().AnyAsync(x => x.Id == assignmentId && x.IsActive &&
                                x.Permission == (int)PlatformPermission.SuperAdministrator, ct))
                            throw new BillingConflictException("Platform reversal attribution is unavailable.");
                    }
                    if (await db.Set<PaymentReversal>().AnyAsync(x => x.TenantId == T && x.PaymentId == original.Id, ct))
                        throw new BillingConflictException("Payment already reversed.");
                    invoice.Reverse(original.Amount);
                    db.Add(new PaymentReversal(T, invoice.Id, original.Id, actor, c.Reason!, now));
                    break;
                default: throw new BillingValidationException("action", "Unsupported operation.");
            }
        }
        if (c.Action != "payment") db.Add(new BillingEvent(T, invoice.Id, actor, c.Action, now, c.PaymentId));
        try
        {
            await db.SaveChangesAsync(ct);
            var result = await Detail(invoice, ct);
            db.Add(new BillingReplay(T, actor, c.Key!, fp, JsonSerializer.Serialize(result)));
            await db.SaveChangesAsync(ct);
            return (result, false, selfReversal);
        }
        catch (DbUpdateConcurrencyException) { throw new BillingConflictException("Invoice changed. Reload before retrying."); }
    }
    private async Task<InvoiceDto> Detail(Invoice i, CancellationToken ct)
    {
        var events = await db.Set<BillingEvent>().Where(x => x.TenantId == T && x.InvoiceId == i.Id)
            .OrderBy(x => x.AtUtc).ThenBy(x => x.Id).Select(x => new BillingEventDto(x.Action, x.ActorId, x.AtUtc)).ToListAsync(ct);
        return new(i.Id, i.InvoiceNumber, i.State, i.Currency, i.Total, i.Allocated, i.Outstanding, Version(i), i.Snapshot(), events);
    }
    public async Task<IReadOnlyList<PaymentDto>> PaymentsAsync(Guid id, CancellationToken ct)
    {
        if (!await db.Set<Invoice>().AnyAsync(x => x.TenantId == T && x.Id == id, ct)) throw new BillingNotFoundException();
        var reversed = await db.Set<PaymentReversal>().Where(x => x.TenantId == T && x.InvoiceId == id).Select(x => x.PaymentId).ToListAsync(ct);
        var payments = await db.Set<Payment>().Where(x => x.TenantId == T && x.InvoiceId == id)
            .OrderBy(x => x.RecordedAtUtc).Select(x => new PaymentDto(x.Id, x.Amount, x.Currency, x.Method, x.ReceivedAtUtc, reversed.Contains(x.Id))).ToListAsync(ct);
        return payments;
    }
    public async Task<InvoiceDto?> GetAsync(Guid id, CancellationToken ct)
    {
        var i = await db.Set<Invoice>().AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == T && x.Id == id, ct);
        return i is null ? null : await Detail(i, ct);
    }
    public async Task<InvoicePage> ListAsync(int page, int size, CancellationToken ct)
    {
        BillingService.Page(page, size);
        var q = db.Set<Invoice>().AsNoTracking().Where(x => x.TenantId == T);
        var count = await q.CountAsync(ct); long offset = ((long)page - 1) * size;
        var rows = offset >= count ? [] : await q.OrderByDescending(x => x.CreatedAtUtc).ThenBy(x => x.Id).Skip((int)offset).Take(size).ToListAsync(ct);
        var result = new List<InvoiceDto>();
        foreach (var i in rows) result.Add(await Detail(i, ct));
        return new(result, page, size, count);
    }
    public async Task<EligiblePage> EligibleAsync(int page, int size, CancellationToken ct)
    {
        BillingService.Page(page, size);
        var q = db.Set<WorkExecution>().AsNoTracking().Where(x => x.TenantId == T && x.State == ExecutionState.Closed &&
            x.AuthorizationId != null && !db.Set<Invoice>().Any(i => i.TenantId == T && i.OrderId == x.OrderId));
        var rows = await q.OrderBy(x => x.Id).Select(x => new { x.OrderId, x.RowVersion }).ToListAsync(ct);
        var result = new List<EligibleOrder>();
        foreach (var row in rows)
        {
            try { var s = await Sources(row.OrderId, ct); result.Add(new(s.OrderId, s.ExecutionId, s.EstimateId, s.RevisionId, Convert.ToBase64String(row.RowVersion))); }
            catch (BillingConflictException) { }
            catch (BillingNotFoundException) { }
        }
        long offset = ((long)page - 1) * size;
        return new(offset >= result.Count ? [] : result.Skip((int)offset).Take(size).ToArray(), page, size, result.Count);
    }
}
