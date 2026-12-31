using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AutoCare360.Application.Tenancy;
using AutoCare360.Application.Users;
using AutoCare360.Application.WorkExecution;
using AutoCare360.Domain.WorkExecution;
using AutoCare360.Domain.Estimates;
using AutoCare360.Domain.Inventory;
using AutoCare360.Domain.Service;
using AutoCare360.Domain.Users;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.Infrastructure.Persistence.Repositories;

public sealed class WorkRepository(AutoCare360DbContext db, ICurrentTenant tenant, TimeProvider clock) : IWorkRepository
{
    private Guid T => tenant.TenantId;
    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private static string Version(WorkExecution w) => Convert.ToBase64String(w.RowVersion);
    private async Task<WorkExecution> Find(Guid id, Guid actor, bool manager, CancellationToken ct) =>
        await db.Set<WorkExecution>().SingleOrDefaultAsync(x => x.TenantId == T && x.Id == id &&
            (manager || x.TechnicianId == actor), ct) ?? throw new WorkNotFoundException();

    private async Task<(Estimate Estimate, EstimateRevision Revision)> Approved(Guid order, CancellationToken ct)
    {
        var e = await db.Set<Estimate>().SingleOrDefaultAsync(x => x.TenantId == T && x.RepairOrderId == order, ct)
            ?? throw new WorkConflictException("An approved estimate is required.");
        if (e.Status != EstimateStatus.Approved) throw new WorkConflictException("The current estimate is not approved.");
        var r = await db.Set<EstimateRevision>().SingleAsync(x => x.TenantId == T && x.EstimateId == e.Id && x.Sequence == e.CurrentSequence, ct);
        if (!await db.Set<EstimateEvent>().AnyAsync(x => x.TenantId == T && x.EstimateId == e.Id &&
            x.RevisionId == r.Id && x.Action == "approve" && x.VerifiedAtUtc != null && x.EvidenceReference != null, ct))
            throw new WorkConflictException("Recorded customer acceptance is required.");
        return (e, r);
    }
    private async Task Current(WorkExecution w, CancellationToken ct)
    {
        var (_, r) = await Approved(w.OrderId, ct);
        if (!w.AuthorizationId.HasValue || !await db.Set<WorkAuthorization>().AnyAsync(a =>
            a.TenantId == T && a.ExecutionId == w.Id && a.Id == w.AuthorizationId && a.RevisionId == r.Id, ct))
            throw new WorkConflictException("Fresh work authorization is required.");
    }
    private static void CheckVersion(WorkExecution w, string? version)
    {
        if (Version(w) != version) throw new WorkConflictException("Execution changed. Reload before retrying.");
    }
    private async Task<WorkRow> Row(WorkExecution w, CancellationToken ct)
    {
        var n = await db.Set<RepairOrder>().Where(o => o.TenantId == T && o.Id == w.OrderId).Select(o => o.Number).SingleAsync(ct);
        return new(w.Id,w.OrderId,"RO-" + n.ToString("D8",System.Globalization.CultureInfo.InvariantCulture),w.State,w.TechnicianId,w.AuthorizationId,Version(w));
    }
    private async Task<WorkDetail> Detail(WorkExecution w, bool manager, CancellationToken ct)
    {
        var tasks = await db.Set<WorkTask>().AsNoTracking().Where(x => x.TenantId == T && x.ExecutionId == w.Id)
            .OrderBy(x => x.AtUtc).Select(x => new WorkTaskDto(x.Id,x.AuthorizationId,x.Description,x.Completed,x.EstimateLineIndex,x.PartId)).ToListAsync(ct);
        var records = await db.Set<WorkRecord>().AsNoTracking().Where(x => x.TenantId == T && x.ExecutionId == w.Id)
            .OrderBy(x => x.AtUtc).ThenBy(x => x.Id).Select(x => new WorkRecordDto(x.Id,x.ActorId,x.Kind,x.Text,x.Quantity,x.OriginalId,x.AtUtc)).ToListAsync(ct);
        var history = await db.Set<WorkEvent>().AsNoTracking().Where(x => x.TenantId == T && x.ExecutionId == w.Id)
            .OrderBy(x => x.Sequence).Select(x => new WorkEventDto(x.Sequence,x.ActorId,x.Action,manager ? x.Reason : null,x.AtUtc)).ToListAsync(ct);
        var stock = manager ? await db.Set<WorkStockEntry>().AsNoTracking().Where(x => x.TenantId == T && x.ExecutionId == w.Id)
            .OrderBy(x => x.AtUtc).Select(x => new WorkStockDto(x.Id,x.ReservationId,x.Kind,x.Quantity,x.IssueId)).ToListAsync(ct) : [];
        return new(await Row(w,ct),tasks,records,history,stock);
    }
    public async Task<TechnicianPage> TechniciansAsync(string? search, int page, int size, CancellationToken ct)
    {
        var q = db.Users.AsNoTracking().Where(x => x.TenantId == T && x.State == AccountState.Active &&
            x.Roles.Any(r => r.RoleCode == "technician"));
        if (!string.IsNullOrEmpty(search)) q = q.Where(x => x.DisplayName.Contains(search));
        var count = await q.CountAsync(ct);
        long offset = ((long)page - 1) * size;
        var items = offset >= count ? [] : await q.OrderBy(x => x.DisplayName).ThenBy(x => x.Id)
            .Skip((int)offset).Take(size).Select(x => new TechnicianOption(x.Id, x.DisplayName)).ToListAsync(ct);
        return new(items, page, size, count);
    }
    public async Task<IReadOnlyList<WorkAuthorizationHistory>?> AuthorizationHistoryAsync(Guid id, Guid actor, bool manager, CancellationToken ct)
    {
        if (!await db.Set<WorkExecution>().AsNoTracking().AnyAsync(x => x.TenantId == T && x.Id == id &&
            (manager || x.TechnicianId == actor), ct)) return null;
        return await db.Set<WorkAuthorization>().AsNoTracking().Where(x => x.TenantId == T && x.ExecutionId == id)
            .OrderByDescending(x => x.RecordedAtUtc).ThenByDescending(x => x.Id)
            .Select(x => new WorkAuthorizationHistory(x.Id, x.EstimateId, x.RevisionId, x.ActorId, x.Method, x.VerifiedAtUtc, x.RecordedAtUtc)).ToListAsync(ct);
    }
    public async Task<WorkDetail?> GetAsync(Guid id, Guid actor, bool manager, CancellationToken ct)
    {
        var w = await db.Set<WorkExecution>().AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == T && x.Id == id &&
            (manager || x.TechnicianId == actor),ct);
        return w is null ? null : await Detail(w,manager,ct);
    }
    public async Task<WorkPage> ListAsync(int page,int size,Guid actor,bool manager,CancellationToken ct)
    {
        var q = db.Set<WorkExecution>().AsNoTracking().Where(x => x.TenantId == T && (manager || x.TechnicianId == actor));
        var count = await q.CountAsync(ct); long offset = ((long)page-1)*size;
        var rows = offset >= count ? [] : await q.OrderByDescending(x => x.CreatedAtUtc).ThenBy(x => x.Id).Skip((int)offset).Take(size).ToListAsync(ct);
        var result = new List<WorkRow>();
        foreach (var w in rows) result.Add(await Row(w,ct));
        return new(result,page,size,count);
    }

    public async Task<WorkDetail> ExecuteAsync(WorkCommand c, Guid actor, CancellationToken ct) =>
        (await ExecuteWithReplayAsync(c, actor, ct)).Result;

    // platformActor is used only by the unregistered boundary after it has
    // authenticated the cookie and locked/revalidated the session and assignment.
    internal async Task<(WorkDetail Result, bool Replayed, bool SelfInspection)> ExecuteWithReplayAsync(
        WorkCommand c, Guid actor, CancellationToken ct, bool platformActor = false)
    {
        if (db.Database.CurrentTransaction is null) throw new InvalidOperationException("Protected transaction required.");
        var tid = T;
        var estimateResource = "estimates:" + tid.ToString("N");
        await db.Database.ExecuteSqlInterpolatedAsync($"DECLARE @r int; EXEC @r = sp_getapplock @Resource={estimateResource}, @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=10000; IF @r < 0 THROW 51003, 'Estimate lock unavailable.', 1;",ct);
        var resource = "work:" + tid.ToString("N");
        await db.Database.ExecuteSqlInterpolatedAsync($"DECLARE @r int; EXEC @r = sp_getapplock @Resource={resource}, @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=10000; IF @r < 0 THROW 51007, 'Work lock unavailable.', 1;",ct);
        var fp = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(c with { Key = null }))));
        bool manager = platformActor || c.Action is not ("start" or "pause" or "resume" or "task" or "record" or "complete-task" or "request-completion" or "request-correction");
        var replay = await db.Set<WorkReplay>().SingleOrDefaultAsync(x => x.TenantId == tid && x.ActorId == actor && x.Key == c.Key,ct);
        if (replay is not null)
        {
            if (replay.Fingerprint != fp) throw new WorkConflictException("The key was used for a different command.");
            var current = await Find(replay.ExecutionId,actor,manager,ct);
            return (JsonSerializer.Deserialize<WorkDetail>(replay.Response)!, true, false);
        }

        WorkExecution w;
        var selfInspection = false;
        var now = Now;
        if (c.Action == "create")
        {
            var order = await db.Set<RepairOrder>().SingleOrDefaultAsync(x => x.TenantId == tid && x.Id == c.Id && x.Status == RepairOrderStatus.Open,ct)
                ?? throw new WorkNotFoundException();
            if (await db.Set<WorkExecution>().AnyAsync(x => x.TenantId == tid && x.OrderId == order.Id,ct))
                throw new WorkConflictException("This order already has an execution.");
            var workshops = await db.Set<Workshop>().Where(x => x.TenantId == tid).Select(x => x.Id).Take(2).ToListAsync(ct);
            if (workshops.Count != 1) throw new WorkConflictException("One configured workshop is required.");
            w = new(tid,order.Id,workshops[0]); db.Add(w);
        }
        else
        {
            w = await Find(c.Id,actor,manager,ct);
            CheckVersion(w,c.Version);
            switch (c.Action)
            {
                case "assign":
                    if (c.TechnicianId is null || !await db.Users.AnyAsync(x => x.TenantId == tid && x.Id == c.TechnicianId &&
                        x.State == AccountState.Active && x.Roles.Any(r => r.RoleCode == "technician"),ct))
                        throw new WorkNotFoundException();
                    w.Assign(c.TechnicianId.Value);
                    db.Add(new WorkAssignment(tid,w.Id,c.TechnicianId.Value,actor,now,c.Reason!)); break;
                case "authorize":
                    var (e,r) = await Approved(w.OrderId,ct);
                    if (r.Id != c.RevisionId) throw new WorkConflictException("The approved revision changed.");
                    var acceptedAt = await db.Set<EstimateEvent>().Where(x => x.TenantId == tid && x.RevisionId == r.Id && x.Action == "approve").Select(x => x.VerifiedAtUtc).SingleAsync(ct);
                    if (c.VerifiedAtUtc < acceptedAt) throw new WorkValidationException("verifiedAtUtc","Verify authorization after customer acceptance.");
                    var lastAuthorization = await db.Set<WorkAuthorization>().Where(x => x.TenantId == tid && x.ExecutionId == w.Id)
                        .Select(x => (DateTime?)x.RecordedAtUtc).MaxAsync(ct);
                    if (lastAuthorization.HasValue && c.VerifiedAtUtc < lastAuthorization.Value)
                        throw new WorkValidationException("verifiedAtUtc", "Fresh authorization verification is required.");
                    var auth = new WorkAuthorization(tid,w.Id,e.Id,r.Id,actor,c.Reference!,c.Method!,c.VerifiedAtUtc ?? default,now);
                    w.Authorize(auth.Id); db.Add(auth); break;
                case "revoke":
                    if (w.State is not (ExecutionState.Ready or ExecutionState.Paused)) w.Transition("pause");
                    w.Revoke(); break;
                case "start":
                case "resume":
                    await Current(w,ct);
                    if (w.TechnicianId is not Guid technician || !await db.Users.AnyAsync(x => x.TenantId == tid && x.Id == technician && x.State == AccountState.Active && x.Roles.Any(r => r.RoleCode == "technician"),ct)) throw new WorkConflictException("An active technician is required.");
                    w.Transition(c.Action); break;
                case "pause":
                case "request-completion":
                    if (c.Action == "request-completion")
                    {
                        await Current(w,ct);
                        if (!await db.Set<WorkTask>().AnyAsync(x => x.TenantId == tid && x.ExecutionId == w.Id && x.AuthorizationId == w.AuthorizationId,ct) || await db.Set<WorkTask>().AnyAsync(x => x.TenantId == tid && x.ExecutionId == w.Id && x.AuthorizationId == w.AuthorizationId && !x.Completed,ct))
                            throw new WorkConflictException("Complete all tasks before requesting inspection.");
                    }
                    w.Transition(c.Action); break;
                case "task":
                    await Current(w,ct); w.Record();
                    var (_, approvedRevision) = await Approved(w.OrderId,ct);
                    var lines = approvedRevision.Snapshot().Lines;
                    if (c.EstimateLineIndex is not int index || index >= lines.Count || index < 0) throw new WorkValidationException("estimateLineIndex","Select an approved estimate line.");
                    if (lines[index].Type == EstimateLineType.Part ? c.PartId is null || !await db.Set<StockPart>().AnyAsync(p => p.TenantId == tid && p.Id == c.PartId,ct) : c.PartId is not null) throw new WorkValidationException("partId","Select a same-tenant part only for a parts line.");
                    db.Add(new WorkTask(tid,w.Id,w.AuthorizationId!.Value,c.Text!,actor,now,index,c.PartId)); break;
                case "complete-task":
                    await Current(w,ct); w.Record();
                    var task = await TaskFor(w,c.TaskId,ct); task.Complete(); break;
                case "record":
                case "request-correction":
                case "correct":
                    if (c.Action == "record") { await Current(w,ct); w.Record(); }
                    else if (w.State is ExecutionState.Closed or ExecutionState.Cancelled) throw new WorkConflictException("Execution is terminal.");
                    if (c.Action != "record" && !await db.Set<WorkRecord>().AnyAsync(x => x.TenantId == tid && x.ExecutionId == w.Id && x.Id == c.OriginalId && x.Kind != "request-correction",ct))
                        throw new WorkNotFoundException();
                    if (c.Action == "record" && c.Kind is not ("labor" or "inspection-note" or "odometer" or "note"))
                        throw new WorkValidationException("kind","Unsupported work record kind.");
                    if (c.Action != "record") w.RecordCorrection();
                    var recordAuthorization = c.Action == "record" ? w.AuthorizationId : await db.Set<WorkRecord>().Where(x => x.TenantId == tid && x.ExecutionId == w.Id && x.Id == c.OriginalId).Select(x => (Guid?)x.AuthorizationId).SingleAsync(ct);
                    db.Add(new WorkRecord(tid,w.Id,recordAuthorization ?? throw new WorkConflictException("Authorization required."),
                        actor,c.Action == "record" ? c.Kind! : c.Action,c.Action == "record" ? c.Text! : c.Reason!,now,c.OriginalId,c.Quantity)); break;
                case "inspect-approve":
                case "inspect-reject":
                    await Current(w,ct);
                    selfInspection = w.TechnicianId == actor || await db.Set<WorkTask>().AnyAsync(x => x.TenantId == tid && x.ExecutionId == w.Id && x.CreatedBy == actor,ct) || await db.Set<WorkRecord>().AnyAsync(x => x.TenantId == tid && x.ExecutionId == w.Id && x.ActorId == actor,ct);
                    if (selfInspection)
                    {
                        if (!platformActor) throw new WorkConflictException("Inspection requires an independent manager.");
                        var platform = await db.Set<GarageActorRecord>().SingleOrDefaultAsync(x => x.TenantId == tid && x.Id == actor &&
                            x.Kind == 2 && x.EmployeeId == null && x.PlatformAssignmentId != null, ct);
                        if (platform?.PlatformAssignmentId is not { } assignmentId ||
                            !await db.Set<PlatformAssignmentRecord>().AnyAsync(x => x.Id == assignmentId && x.IsActive &&
                                x.Permission == (int)PlatformPermission.SuperAdministrator, ct))
                            throw new WorkConflictException("Platform inspection attribution is unavailable.");
                    }
                    w.Transition(c.Action == "inspect-approve" ? "inspection-approved" : "inspection-rejected"); break;
                case "close":
                case "cancel":
                    if (c.Action == "close") await Current(w,ct);
                    if (await db.Set<StockReservation>().AnyAsync(x => x.TenantId == tid && x.OrderId == w.OrderId && !x.Released,ct))
                        throw new WorkConflictException("Release unused reservations before closing or cancelling.");
                    if (c.Action == "cancel") await CheckReconciled(w,ct);
                    w.Transition(c.Action); break;
                case "issue":
                case "return":
                case "release":
                    await Stock(w,c,actor,now,ct); break;
                default: throw new WorkValidationException("action","Unsupported work operation.");
            }
        }
        db.Add(new WorkEvent(tid,w.Id,w.ChangeNumber,actor,c.Action,c.Reason,now));
        try
        {
            await db.SaveChangesAsync(ct);
            var result = await Detail(w,manager,ct);
            db.Add(new WorkReplay(tid,actor,c.Key!,fp,w.Id,JsonSerializer.Serialize(result)));
            await db.SaveChangesAsync(ct);
            return (result, false, selfInspection);
        }
        catch (DbUpdateConcurrencyException) { throw new WorkConflictException("Execution changed. Reload before retrying."); }
    }
    private async Task<WorkTask> TaskFor(WorkExecution w, Guid? id, CancellationToken ct) =>
        await db.Set<WorkTask>().SingleOrDefaultAsync(x => x.TenantId == T && x.ExecutionId == w.Id && x.Id == id &&
            x.AuthorizationId == w.AuthorizationId,ct) ?? throw new WorkNotFoundException();
    private async Task CheckReconciled(WorkExecution w,CancellationToken ct)
    {
        var rows = await db.Set<WorkStockEntry>().Where(x => x.TenantId == T && x.ExecutionId == w.Id).ToListAsync(ct);
        if (rows.Where(x => x.Kind == "issue").Any(i => rows.Where(r => r.Kind == "return" && r.IssueId == i.Id).Sum(r => r.Quantity) != i.Quantity))
            throw new WorkConflictException("Issued stock must be reconciled before closure or cancellation.");
    }
    private async Task Stock(WorkExecution w,WorkCommand c,Guid actor,DateTime now,CancellationToken ct)
    {
        var resource = "stock:" + T.ToString("N");
        await db.Database.ExecuteSqlInterpolatedAsync($"DECLARE @r int; EXEC @r = sp_getapplock @Resource={resource}, @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=10000; IF @r < 0 THROW 51005, 'Stock lock unavailable.', 1;",ct);
        if (w.State is ExecutionState.Closed or ExecutionState.Cancelled) throw new WorkConflictException("Execution is terminal.");
        var q = WorkRules.Quantity(c.Quantity ?? 0);
        var reservation = await db.Set<StockReservation>().SingleOrDefaultAsync(x => x.TenantId == T && x.Id == c.ReservationId && x.OrderId == w.OrderId,ct)
            ?? throw new WorkNotFoundException();
        var balance = await db.Set<StockBalance>().SingleAsync(x => x.TenantId == T && x.Id == reservation.BalanceId,ct);
        var location = await db.Set<StockLocation>().SingleOrDefaultAsync(x => x.TenantId == T && x.Id == balance.LocationId && x.WorkshopId == w.WorkshopId,ct);
        if (location is null) throw new WorkNotFoundException();
        var entries = await db.Set<WorkStockEntry>().Where(x => x.TenantId == T && x.ReservationId == reservation.Id).ToListAsync(ct);
        if (c.Action == "issue")
        {
            if (w.State != ExecutionState.InProgress || reservation.Released || w.TechnicianId is null) throw new WorkConflictException("Work and reservation must be active.");
            await Current(w,ct);
            var task = await TaskFor(w,c.TaskId,ct);
            if (!await db.Users.AnyAsync(x => x.TenantId == T && x.Id == w.TechnicianId && x.State == AccountState.Active && x.Roles.Any(r => r.RoleCode == "technician"),ct)) throw new WorkConflictException("An active technician is required.");
            var (_, revision) = await Approved(w.OrderId,ct);
            var lines = revision.Snapshot().Lines;
            var lineTasks = await db.Set<WorkTask>().Where(x => x.TenantId == T && x.ExecutionId == w.Id && x.AuthorizationId == w.AuthorizationId && x.EstimateLineIndex == task.EstimateLineIndex).Select(x => x.Id).ToListAsync(ct);
            var lineEntries = await db.Set<WorkStockEntry>().Where(x => x.TenantId == T && x.ExecutionId == w.Id && x.TaskId != null && lineTasks.Contains(x.TaskId.Value)).ToListAsync(ct);
            var net = lineEntries.Where(x => x.Kind == "issue").Sum(x => x.Quantity) - lineEntries.Where(x => x.Kind == "return").Sum(x => x.Quantity);
            if (task.EstimateLineIndex >= lines.Count || net + q > lines[task.EstimateLineIndex].Quantity)
                throw new WorkConflictException("Issue exceeds the authorized estimate line quantity.");
            if (task.PartId != balance.PartId || task.Completed || entries.Where(x => x.Kind == "issue").Sum(x => x.Quantity) + q > reservation.Quantity)
                throw new WorkConflictException("Task or reservation cannot accept this issue.");
            balance.Apply(-q,-q,0);
            if (entries.Where(x => x.Kind == "issue").Sum(x => x.Quantity) + q == reservation.Quantity) reservation.Release();
        }
        else if (c.Action == "return")
        {
            var issue = entries.SingleOrDefault(x => x.Id == c.IssueId && x.Kind == "issue" && x.ExecutionId == w.Id)
                ?? throw new WorkNotFoundException();
            if (entries.Where(x => x.Kind == "return" && x.IssueId == issue.Id).Sum(x => x.Quantity) + q > issue.Quantity)
                throw new WorkConflictException("Return exceeds the net issued quantity.");
            balance.Apply(q,0,0);
        }
        else
        {
            var issued = entries.Where(x => x.Kind == "issue").Sum(x => x.Quantity);
            if (reservation.Released || q != reservation.Quantity - issued) throw new WorkConflictException("Release the exact unused reservation.");
            reservation.Release(); balance.Apply(0,-q,0);
        }
        w.StockChanged();
        var movement = new StockMovement(T,balance.Id,c.Action,q,actor,now,null,reservation.Id);
        db.Add(movement);
        var authorization = (c.Action == "return" ? entries.Single(x => x.Id == c.IssueId).AuthorizationId : (Guid?)w.AuthorizationId) ?? await db.Set<WorkAuthorization>()
            .Where(x => x.TenantId == T && x.ExecutionId == w.Id).OrderByDescending(x => x.RecordedAtUtc).ThenByDescending(x => x.Id)
            .Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct) ?? throw new WorkConflictException("Authorization required.");
        db.Add(new WorkStockEntry(T,w.Id,authorization,
            reservation.Id,movement.Id,actor,c.Action,q,now,c.IssueId,c.Action == "return" ? entries.Single(x => x.Id == c.IssueId).TaskId : c.TaskId));
    }
}
