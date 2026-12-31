using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AutoCare360.Application.RepairOrders;
using AutoCare360.Application.ServiceRequests;
using AutoCare360.Application.Tenancy;
using AutoCare360.Domain.Service;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.Infrastructure.Persistence.Repositories;

public sealed class RepairOrderRepository(AutoCare360DbContext db, ICurrentTenant tenant, TimeProvider clock) : IRepairOrderRepository
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private static ServiceRequestConflictException Conflict() => new("The request has changed or was already converted. Reload before retrying.");

    public async Task<RepairOrderDto> ConvertAsync(Guid sourceId, string version, string key, Guid actor, CancellationToken ct)
        => (await ConvertWithReplayAsync(sourceId, version, key, actor, ct)).Result;

    internal async Task<(RepairOrderDto Result, bool Replayed)> ConvertWithReplayAsync(Guid sourceId, string version, string key, Guid actor,
        CancellationToken ct, bool preserveExpiredReplays = false)
    {
        if (db.Database.CurrentTransaction is null) throw new InvalidOperationException("A protected write transaction is required.");
        var tid = tenant.TenantId;
        try
        {
            var resource = "repair-orders:" + tid.ToString("N");
            await db.Database.ExecuteSqlInterpolatedAsync($"DECLARE @result int; EXEC @result = sp_getapplock @Resource={resource}, @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=10000; IF @result < 0 THROW 51002, 'Order allocation lock unavailable.', 1;", ct);
            if (!await db.ServiceRequests.AnyAsync(x => x.Id == sourceId && x.TenantId == tid, ct))
                throw new ServiceRequestNotFoundException();
            var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sourceId.ToString("D") + ":" + version)));
            var replay = await db.Set<ConversionReplay>().SingleOrDefaultAsync(x => x.TenantId == tid && x.ActorId == actor && x.Key == key, ct);
            if (replay is not null && replay.ExpiresAtUtc > Now)
            {
                if (replay.Fingerprint != fingerprint) throw new ServiceRequestConflictException("The idempotency key was used for a different conversion.");
                return (JsonSerializer.Deserialize<RepairOrderDto>(replay.Response, Json)!, true);
            }
            if (replay is not null)
            {
                if (preserveExpiredReplays) throw new ServiceRequestConflictException("The expired idempotency key cannot be reused.");
                db.Remove(replay); await db.SaveChangesAsync(ct);
            }
            var request = await db.ServiceRequests.Include(x => x.Items).Include(x => x.History).AsSplitQuery()
                .SingleOrDefaultAsync(x => x.Id == sourceId && x.TenantId == tid, ct) ?? throw new ServiceRequestNotFoundException();
            if (Convert.ToBase64String(request.RowVersion) != version || request.Status != ServiceRequestStatus.CheckedIn)
                throw Conflict();
            if (!await db.Vehicles.AnyAsync(v => v.TenantId == tid && v.Id == request.VehicleId && v.CustomerId == request.CustomerId, ct)
                || !await db.Customers.AnyAsync(c => c.TenantId == tid && c.Id == request.CustomerId, ct))
                throw new ServiceRequestNotFoundException();
            var counter = await db.Set<RepairOrderCounter>().SingleOrDefaultAsync(x => x.TenantId == tid, ct);
            long number;
            if (counter is null) { counter = new(tid); db.Add(counter); number = 1; }
            else number = counter.Allocate();
            var order = new RepairOrder(request, number, actor, Now);
            var historyIds = request.History.Select(x => x.Id).ToHashSet();
            request.MarkConverted(actor, Now);
            db.Add(order);
            db.AddRange(request.History.Where(x => !historyIds.Contains(x.Id)));
            db.Entry(request).Property(x => x.UpdatedAtUtc).IsModified = true;
            await db.SaveChangesAsync(ct);
            var result = Map(order);
            db.Add(new ConversionReplay(tid, actor, key, fingerprint, order.Id, JsonSerializer.Serialize(result, Json), Now.AddHours(24)));
            await db.SaveChangesAsync(ct);
            return (result, false);
        }
        catch (DbUpdateConcurrencyException) { throw Conflict(); }
        catch (Exception e) when (IsConversionRace(e)) { throw Conflict(); }
    }

    private static bool IsConversionRace(Exception e)
    {
        var sql = e as SqlException ?? (e as DbUpdateException)?.InnerException as SqlException;
        return sql is not null && sql.Errors.Cast<SqlError>().Any(error =>
            error.Number == 1205 || (error.Number is 2601 or 2627 &&
            (error.Message.Contains("IX_RepairOrders_TenantId_SourceRequestId", StringComparison.Ordinal) ||
             error.Message.Contains("PK_RepairOrderConversionReplays", StringComparison.Ordinal))));
    }

    private IQueryable<RepairOrder> Read() => db.Set<RepairOrder>().AsNoTracking().Include(x => x.Items).AsSplitQuery();
    public async Task<RepairOrderDto?> GetAsync(Guid id, CancellationToken ct)
    {
        var order = await Read().SingleOrDefaultAsync(x => x.Id == id && x.TenantId == tenant.TenantId, ct);
        return order is null ? null : Map(order);
    }
    public async Task<RepairOrderPage> ListAsync(int pageNumber, int pageSize, CancellationToken ct)
    {
        var rows = db.Set<RepairOrder>().AsNoTracking().Where(x => x.TenantId == tenant.TenantId);
        var count = await rows.CountAsync(ct);
        var offset = ((long)pageNumber - 1) * pageSize;
        if (offset >= count) return new([], pageNumber, pageSize, count);
        var page = await Read().Where(x => x.TenantId == tenant.TenantId).OrderByDescending(x => x.Number)
            .ThenBy(x => x.Id).Skip((int)offset).Take(pageSize).ToListAsync(ct);
        return new(page.Select(Map).ToArray(), pageNumber, pageSize, count);
    }
    private static RepairOrderDto Map(RepairOrder x) => new(x.Id, x.OrderNumber, x.SourceRequestId, x.SourceRequestNumberText,
        x.CustomerId, x.VehicleId, x.Status, new IntakeDetails(x.Type, x.Source, x.Priority, x.ReportedConcerns,
        x.Items.OrderBy(i => i.Position).Select(i => i.Description).ToArray(), x.Notes, x.Odometer, x.OdometerUnit),
        x.CreatedById, x.CreatedAtUtc, Convert.ToBase64String(x.RowVersion));
}
