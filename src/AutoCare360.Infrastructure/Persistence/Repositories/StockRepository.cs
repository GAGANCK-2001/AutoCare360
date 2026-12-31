using AutoCare360.Domain.WorkExecution;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AutoCare360.Application.Inventory;
using AutoCare360.Application.Tenancy;
using AutoCare360.Application.Users;
using AutoCare360.Domain.Inventory;
using AutoCare360.Domain.Service;
using AutoCare360.Domain.Users;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.Infrastructure.Persistence.Repositories;

public sealed class StockRepository(AutoCare360DbContext db, ICurrentTenant tenant, TimeProvider clock) : IStockRepository
{
    private Guid Tenant => tenant.TenantId;
    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private static string Version(byte[] v) => Convert.ToBase64String(v);
    private static StockBalanceDto Map(StockBalance b) => new(b.Id,b.PartId,b.LocationId,b.OnHand,b.Reserved,b.Damaged,b.Available,Version(b.RowVersion));
    private static StockReservationDto Map(StockReservation r) => new(r.Id,r.BalanceId,r.OrderId,r.Quantity,r.Released,Version(r.RowVersion));
    private static StockAdjustmentDto Map(StockAdjustment a) => new(a.Id,a.BalanceId,a.Delta,a.Damaged,a.Reason,a.RequestedBy,a.RequestedAtUtc,a.ApprovedBy,a.ApprovedAtUtc,Version(a.RowVersion));
    private static StockMovementDto Map(StockMovement m) => new(m.Id,m.BalanceId,m.Kind,m.Quantity,m.ActorId,m.AtUtc,m.Reference,m.ReservationId,m.AdjustmentId);
    private async Task<Guid> Workshop(CancellationToken ct)
    {
        var ids = await db.Set<Workshop>().AsNoTracking().Where(x => x.TenantId == Tenant).Select(x => x.Id).Take(2).ToListAsync(ct);
        if (ids.Count != 1) throw new StockConflictException("Inventory requires one configured workshop.");
        return ids[0];
    }
    private async Task<StockLocation?> Location(CancellationToken ct)
    {
        var workshop = await Workshop(ct);
        return await db.Set<StockLocation>().AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == Tenant && x.WorkshopId == workshop, ct);
    }
    public async Task<StockLocationDto?> LocationAsync(CancellationToken ct)
    {
        var l = await Location(ct); return l is null ? null : new(l.Id,l.WorkshopId);
    }
    private async Task<StockBalance> Balance(Guid id, Guid location, CancellationToken ct) =>
        await db.Set<StockBalance>().SingleOrDefaultAsync(x => x.TenantId == Tenant && x.Id == id && x.LocationId == location, ct)
        ?? throw new StockNotFoundException();
    private static void CheckVersion(byte[] version, string? supplied)
    {
        if (Version(version) != supplied) throw new StockConflictException("Stock changed. Reload before retrying.");
    }
    public async Task<StockResult> ExecuteAsync(StockCommand c, Guid actor, CancellationToken ct) =>
        (await ExecuteWithReplayAsync(c, actor, ct)).Result;

    // platformActor is set only by a protected, unregistered boundary that
    // authenticates the cookie and locks/revalidates session and assignment.
    internal async Task<(StockResult Result, bool Replayed, bool SelfApproval)> ExecuteWithReplayAsync(
        StockCommand c, Guid actor, CancellationToken ct, bool platformActor = false)
    {
        if (db.Database.CurrentTransaction is null) throw new InvalidOperationException("Protected transaction required.");
        var tid = Tenant;
        if (platformActor)
        {
            var platform = await db.Set<GarageActorRecord>().SingleOrDefaultAsync(x => x.TenantId == tid && x.Id == actor &&
                x.Kind == 2 && x.EmployeeId == null && x.PlatformAssignmentId != null, ct);
            if (platform?.PlatformAssignmentId is not { } assignmentId ||
                !await db.Set<PlatformAssignmentRecord>().AnyAsync(x => x.Id == assignmentId && x.IsActive &&
                    x.Permission == (int)PlatformPermission.SuperAdministrator, ct))
                throw new StockConflictException("Platform stock attribution is unavailable.");
        }
        var resource = "stock:" + tid.ToString("N");
        await db.Database.ExecuteSqlInterpolatedAsync($"DECLARE @r int; EXEC @r = sp_getapplock @Resource={resource}, @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=10000; IF @r < 0 THROW 51005, 'Stock lock unavailable.', 1;", ct);
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(c with { Key = null }))));
        var workshop = await Workshop(ct);
        var replay = await db.Set<StockReplay>().SingleOrDefaultAsync(x => x.TenantId == tid && x.ActorId == actor && x.Key == c.Key, ct);
        if (replay is not null)
        {
            if (replay.Fingerprint != fingerprint) throw new StockConflictException("The key was used for a different operation.");
            return (JsonSerializer.Deserialize<StockResult>(replay.Response)!, true, false);
        }
        var location = await Location(ct);
        StockResult result;
        var selfApproval = false;
        if (c.Action == "part")
        {
            if (await db.Set<StockPart>().AnyAsync(x => x.TenantId == tid && x.Sku == StockRules.Sku(c.Sku), ct))
                throw new StockConflictException("The SKU already exists.");
            var part = new StockPart(tid, c.Sku!, c.Description!, c.Unit!); db.Add(part);
            if (location is null) { location = new StockLocation(tid, workshop); db.Add(location); }
            result = new(Part: new(part.Id,part.Sku,part.Description,part.Unit), Location: new(location.Id,workshop));
        }
        else
        {
            if (location is null || c.LocationId != location.Id) throw new StockNotFoundException();
            StockBalance b;
            StockReservation? reservation = null; StockAdjustment? adjustment = null; StockMovement? movement = null;
            if (c.Action == "receipt")
            {
                if (!await db.Set<StockPart>().AnyAsync(x => x.TenantId == tid && x.Id == c.PartId, ct)) throw new StockNotFoundException();
                b = await db.Set<StockBalance>().SingleOrDefaultAsync(x => x.TenantId == tid && x.LocationId == location.Id && x.PartId == c.PartId, ct)
                    ?? new StockBalance(tid,c.PartId,location.Id);
                if (db.Entry(b).State == EntityState.Detached) db.Add(b);
                b.Apply(c.Quantity,0,0);
                movement = new(tid,b.Id,"receipt",c.Quantity,actor,Now,StockRules.Text(c.Reference,"reference",100)); db.Add(movement);
            }
            else if (c.Action == "reserve")
            {
                b = await Balance(c.Id,location.Id,ct); CheckVersion(b.RowVersion,c.Version);
                if (!await db.Set<RepairOrder>().AnyAsync(x => x.TenantId == tid && x.Id == c.OrderId && x.Status == RepairOrderStatus.Open, ct))
                    throw new StockNotFoundException();
                b.Apply(0,c.Quantity,0); reservation = new(tid,b.Id,c.OrderId,c.Quantity); db.Add(reservation);
                movement = new(tid,b.Id,"reserve",c.Quantity,actor,Now,null,reservation.Id); db.Add(movement);
            }
            else if (c.Action == "release")
            {
                reservation = await db.Set<StockReservation>().SingleOrDefaultAsync(x => x.TenantId == tid && x.Id == c.Id, ct)
                    ?? throw new StockNotFoundException();
                b = await Balance(reservation.BalanceId,location.Id,ct); CheckVersion(reservation.RowVersion,c.Version);
                if (await db.Set<WorkStockEntry>().AnyAsync(x => x.TenantId == tid && x.ReservationId == reservation.Id, ct))
                    throw new StockConflictException("Use the work execution reconciliation action for this reservation.");
                reservation.Release(); b.Apply(0,-reservation.Quantity,0);
                movement = new(tid,b.Id,"release",reservation.Quantity,actor,Now,null,reservation.Id); db.Add(movement);
            }
            else if (c.Action == "adjust")
            {
                b = await Balance(c.Id,location.Id,ct); CheckVersion(b.RowVersion,c.Version);
                adjustment = new(tid,b.Id,c.Quantity,c.Damaged,StockRules.Text(c.Reason,"reason",500),actor,Now,c.Version!); db.Add(adjustment);
                if (platformActor) adjustment.MarkPlatformRequester();
            }
            else
            {
                adjustment = await db.Set<StockAdjustment>().SingleOrDefaultAsync(x => x.TenantId == tid && x.Id == c.Id, ct)
                    ?? throw new StockNotFoundException();
                b = await Balance(adjustment.BalanceId,location.Id,ct); CheckVersion(adjustment.RowVersion,c.Version);
                CheckVersion(b.RowVersion,adjustment.BalanceVersion);
                selfApproval = platformActor && adjustment.RequestedBy == actor;
                if (platformActor) adjustment.ApproveByPlatform(actor,Now); else adjustment.Approve(actor,Now);
                b.Apply(adjustment.Delta,0,adjustment.Damaged ? adjustment.Delta : 0);
                movement = new(tid,b.Id,"adjustment",adjustment.Delta,actor,Now,adjustment.Reason,null,adjustment.Id); db.Add(movement);
            }
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateConcurrencyException) { throw new StockConflictException("Stock changed. Reload before retrying."); }
            result = new(Balance: Map(b), Reservation: reservation is null ? null : Map(reservation),
                Adjustment: adjustment is null ? null : Map(adjustment), Movement: movement is null ? null : Map(movement));
        }
        if (c.Action == "part") await db.SaveChangesAsync(ct);
        db.Add(new StockReplay(tid,actor,c.Key!,fingerprint,JsonSerializer.Serialize(result)));
        await db.SaveChangesAsync(ct);
        return (result, false, selfApproval);
    }
    public async Task<StockPage<StockPartDto>> PartsAsync(int page, int size, string? search, CancellationToken ct)
    {
        await Workshop(ct);
        var q = db.Set<StockPart>().AsNoTracking().Where(x => x.TenantId == Tenant);
        if (!string.IsNullOrWhiteSpace(search)) { var s = search.Trim(); q = q.Where(x => x.Sku.Contains(s.ToUpper()) || x.Description.Contains(s)); }
        var count = await q.CountAsync(ct); var offset = ((long)page-1)*size;
        var items = offset >= count ? [] : await q.OrderBy(x => x.Sku).ThenBy(x => x.Id).Skip((int)offset).Take(size)
            .Select(x => new StockPartDto(x.Id,x.Sku,x.Description,x.Unit)).ToListAsync(ct);
        return new(items,page,size,count);
    }
    public async Task<StockPage<StockBalanceDto>> BalancesAsync(int page, int size, CancellationToken ct)
    {
        var location = await Location(ct);
        var q = db.Set<StockBalance>().AsNoTracking().Where(x => x.TenantId == Tenant && x.LocationId == (location == null ? Guid.Empty : location.Id));
        var count = await q.CountAsync(ct); var offset = ((long)page-1)*size;
        var rows = offset >= count ? [] : await q.OrderBy(x => x.PartId).ThenBy(x => x.Id).Skip((int)offset).Take(size).ToListAsync(ct);
        return new(rows.Select(Map).ToArray(),page,size,count);
    }
    public async Task<StockPage<StockOrderDto>> OrdersAsync(int page, int size, CancellationToken ct)
    {
        await Workshop(ct);
        var q = db.Set<RepairOrder>().AsNoTracking().Where(x => x.TenantId == Tenant && x.Status == RepairOrderStatus.Open);
        var count = await q.CountAsync(ct); var offset = ((long)page-1)*size;
        var rows = offset >= count ? [] : await q.OrderByDescending(x => x.Number).ThenBy(x => x.Id)
            .Skip((int)offset).Take(size).Select(x => new { x.Id, x.Number }).ToListAsync(ct);
        return new(rows.Select(x => new StockOrderDto(x.Id,"RO-" + x.Number.ToString("D8", System.Globalization.CultureInfo.InvariantCulture))).ToArray(),page,size,count);
    }
    public async Task<StockPage<StockReservationDto>> ReservationsAsync(int page, int size, CancellationToken ct)
    {
        var location = await Location(ct);
        var q = from r in db.Set<StockReservation>().AsNoTracking()
                join b in db.Set<StockBalance>().AsNoTracking() on new { r.TenantId, Id = r.BalanceId } equals new { b.TenantId, b.Id }
                where r.TenantId == Tenant && b.LocationId == (location == null ? Guid.Empty : location.Id) select r;
        var count = await q.CountAsync(ct); var offset = ((long)page-1)*size;
        var rows = offset >= count ? [] : await q.OrderByDescending(x => x.CreatedAtUtc).ThenBy(x => x.Id).Skip((int)offset).Take(size).ToListAsync(ct);
        return new(rows.Select(Map).ToArray(),page,size,count);
    }
    public async Task<StockPage<StockAdjustmentDto>> AdjustmentsAsync(int page, int size, CancellationToken ct)
    {
        var location = await Location(ct);
        var q = from a in db.Set<StockAdjustment>().AsNoTracking()
                join b in db.Set<StockBalance>().AsNoTracking() on new { a.TenantId, Id = a.BalanceId } equals new { b.TenantId, b.Id }
                where a.TenantId == Tenant && b.LocationId == (location == null ? Guid.Empty : location.Id) select a;
        var count = await q.CountAsync(ct); var offset = ((long)page-1)*size;
        var rows = offset >= count ? [] : await q.OrderByDescending(x => x.RequestedAtUtc).ThenBy(x => x.Id).Skip((int)offset).Take(size).ToListAsync(ct);
        return new(rows.Select(Map).ToArray(),page,size,count);
    }
    public async Task<StockPage<StockMovementDto>> HistoryAsync(int page, int size, CancellationToken ct)
    {
        var location = await Location(ct);
        var q = from m in db.Set<StockMovement>().AsNoTracking()
                join b in db.Set<StockBalance>().AsNoTracking() on new { m.TenantId, Id = m.BalanceId } equals new { b.TenantId, b.Id }
                where m.TenantId == Tenant && b.LocationId == (location == null ? Guid.Empty : location.Id) select m;
        var count = await q.CountAsync(ct); var offset = ((long)page-1)*size;
        var rows = offset >= count ? [] : await q.OrderByDescending(x => x.AtUtc).ThenBy(x => x.Id).Skip((int)offset).Take(size).ToListAsync(ct);
        return new(rows.Select(Map).ToArray(),page,size,count);
    }
}
