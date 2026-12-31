using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AutoCare360.Application.ServiceRequests;
using AutoCare360.Application.Tenancy;
using AutoCare360.Domain.Service;
using AutoCare360.Domain.Users;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.Infrastructure.Persistence.Repositories;

public sealed class ServiceRequestRepository(AutoCare360DbContext db, ICurrentTenant tenant, TimeProvider clock) : IServiceRequestRepository
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<ServiceRequestDto> CreateAsync(CreateServiceRequest input, string key, Guid actor, CancellationToken ct)
        => (await CreateWithReplayAsync(input, key, actor, ct)).Result;

    internal async Task<(ServiceRequestDto Result, bool Replayed)> CreateWithReplayAsync(CreateServiceRequest input, string key, Guid actor, CancellationToken ct,
        bool preserveExpiredReplays = false)
    {
        if (db.Database.CurrentTransaction is null) throw new InvalidOperationException("A protected write transaction is required.");
        var tid = tenant.TenantId;
        // Serialize allocations and replay decisions per tenant within the existing transaction.
        var resource = "service-requests:" + tid.ToString("N");
        await db.Database.ExecuteSqlInterpolatedAsync($"DECLARE @result int; EXEC @result = sp_getapplock @Resource={resource}, @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=10000; IF @result < 0 THROW 51001, 'Request allocation lock unavailable.', 1;", ct);
        var cutoff = Now;
        if (!preserveExpiredReplays)
            await db.Set<CreateReplay>().Where(x => x.TenantId == tid && x.ExpiresAtUtc <= cutoff).ExecuteDeleteAsync(ct);
        var fingerprint = Fingerprint(input);
        var replay = await db.Set<CreateReplay>().SingleOrDefaultAsync(x => x.TenantId == tid && x.ActorId == actor && x.Key == key, ct);
        if (replay is not null && replay.ExpiresAtUtc > Now)
        {
            if (replay.Fingerprint != fingerprint) throw new ServiceRequestConflictException("The idempotency key was used for a different request.");
            return (JsonSerializer.Deserialize<ServiceRequestDto>(replay.Response, Json)!, true);
        }
        if (replay is not null)
        {
            if (preserveExpiredReplays) throw new ServiceRequestConflictException("The expired idempotency key cannot be reused.");
            db.Remove(replay); await db.SaveChangesAsync(ct);
        }
        if (!await db.Vehicles.AnyAsync(v => v.Id == input.VehicleId && v.CustomerId == input.CustomerId && v.TenantId == tid, ct)
            || !await db.Customers.AnyAsync(c => c.Id == input.CustomerId && c.TenantId == tid, ct))
            throw new ServiceRequestNotFoundException();
        var counter = await db.Set<RequestCounter>().SingleOrDefaultAsync(x => x.TenantId == tid, ct);
        long number;
        if (counter is null) { counter = new RequestCounter(tid); db.Add(counter); number = 1; }
        else number = counter.Allocate();
        var entity = new ServiceRequest(tid, input.CustomerId, input.VehicleId, actor, number, input.Details, Now);
        db.Add(entity);
        await db.SaveChangesAsync(ct);
        var dto = Map(entity);
        db.Add(new CreateReplay(tid, actor, key, fingerprint, entity.Id, JsonSerializer.Serialize(dto, Json), Now.AddHours(24)));
        await db.SaveChangesAsync(ct);
        return (dto, false);
    }

    public async Task<ServiceRequestDto?> GetAsync(Guid id, CancellationToken ct)
    {
        var row = await Read().SingleOrDefaultAsync(x => x.Id == id, ct);
        return row is null ? null : Map(row);
    }

    private IQueryable<ServiceRequest> Read() => db.ServiceRequests.AsNoTracking().Include(x => x.Items).Include(x => x.History).AsSplitQuery();

    public async Task<ServiceRequestPage> ListAsync(ServiceRequestQuery q, CancellationToken ct)
    {
        var rows = db.ServiceRequests.AsNoTracking();
        if (q.Search is { } s)
        {
            var upper = s.ToUpperInvariant();
            var numberText = upper.StartsWith("SR-", StringComparison.Ordinal) ? upper[3..] : null;
            var hasNumber = long.TryParse(numberText, out var number) && number > 0;
            rows = rows.Where(x => (hasNumber && x.Number == number) || ("SR-" + x.Number.ToString()).Contains(upper) || x.ReportedConcerns.Contains(s) ||
                db.Customers.Any(c => c.Id == x.CustomerId && c.TenantId == x.TenantId && (c.FirstName + " " + c.LastName).Contains(s)) ||
                db.Vehicles.Any(v => v.Id == x.VehicleId && v.TenantId == x.TenantId && v.RegistrationNumber.Contains(upper)));
        }
        if (q.Status is { } status) rows = rows.Where(x => x.Status == status);
        if (q.Type is { } type) rows = rows.Where(x => x.Type == type);
        if (q.Source is { } source) rows = rows.Where(x => x.Source == source);
        if (q.Priority is { } priority) rows = rows.Where(x => x.Priority == priority);
        if (q.CustomerId is { } customer) rows = rows.Where(x => x.CustomerId == customer);
        if (q.VehicleId is { } vehicle) rows = rows.Where(x => x.VehicleId == vehicle);
        if (q.AppointmentFromUtc is { } from) rows = rows.Where(x => x.AppointmentUtc >= from);
        if (q.AppointmentToUtc is { } to) rows = rows.Where(x => x.AppointmentUtc <= to);
        var count = await rows.CountAsync(ct);
        var offset = ((long)q.PageNumber - 1) * q.PageSize;
        if (offset >= count) return new([], q.PageNumber, q.PageSize, count);
        var desc = q.SortDirection == "desc";
        IOrderedQueryable<ServiceRequest> sorted = q.SortBy switch
        {
            "requestnumber" => desc ? rows.OrderByDescending(x => x.Number) : rows.OrderBy(x => x.Number),
            "appointmentutc" => desc ? rows.OrderByDescending(x => x.AppointmentUtc) : rows.OrderBy(x => x.AppointmentUtc),
            "priority" => desc ? rows.OrderByDescending(x => x.Priority) : rows.OrderBy(x => x.Priority),
            "status" => desc ? rows.OrderByDescending(x => x.Status) : rows.OrderBy(x => x.Status),
            _ => desc ? rows.OrderByDescending(x => x.CreatedAtUtc) : rows.OrderBy(x => x.CreatedAtUtc)
        };
        var page = await sorted.ThenBy(x => x.Id).Skip((int)offset).Take(q.PageSize)
            .Include(x => x.Items).Include(x => x.History).AsSplitQuery().ToListAsync(ct);
        return new(page.Select(Map).ToArray(), q.PageNumber, q.PageSize, count);
    }

    public async Task<ServiceRequestDto> MutateAsync(Guid id, string version, Guid actor,
        Func<ServiceRequest, DateTime, Task> mutation, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null) throw new InvalidOperationException("A protected write transaction is required.");
        byte[] token;
        try { token = Convert.FromBase64String(version ?? ""); }
        catch (FormatException) { throw InvalidVersion(); }
        if (token.Length != 8) throw InvalidVersion();
        var row = await db.ServiceRequests.Include(x => x.Items).Include(x => x.History).AsSplitQuery()
            .SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new ServiceRequestNotFoundException();
        if (!row.RowVersion.SequenceEqual(token)) throw new ServiceRequestConflictException("The request has changed. Reload before retrying.");
        var existingHistory = row.History.Select(h => h.Id).ToHashSet();
        var existingItems = row.Items.Select(i => i.Id).ToHashSet();
        await mutation(row, Now);
        // Domain-created children already have GUIDs; explicitly mark them as inserts.
        db.AddRange(row.History.Where(h => !existingHistory.Contains(h.Id)));
        db.AddRange(row.Items.Where(i => !existingItems.Contains(i.Id)));
        db.Entry(row).Property(x => x.UpdatedAtUtc).IsModified = true;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new ServiceRequestConflictException("The request has changed. Reload before retrying."); }
        return Map(row);
    }

    public Task<string?> GetWorkshopZoneAsync(CancellationToken ct) =>
        db.Set<Workshop>().AsNoTracking().Where(x => x.TenantId == tenant.TenantId)
            .Select(x => x.TimeZoneId).SingleOrDefaultAsync(ct);

    private static Exception InvalidVersion() => new ServiceRequestValidationException(
        new Dictionary<string, string[]> { ["version"] = ["A valid version is required."] });

    private static string Fingerprint(CreateServiceRequest r)
    {
        var d = r.Details;
        var canonical = r with { Details = d with { ReportedConcerns = d.ReportedConcerns?.Trim(),
            Notes = d.Notes?.Trim(), Items = (d.Items ?? []).Select(x => x?.Trim() ?? "").ToArray() } };
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(canonical, Json))));
    }

    private static ServiceRequestDto Map(ServiceRequest x) => new(x.Id, x.RequestNumber, x.CustomerId, x.VehicleId,
        new IntakeDetails(x.Type, x.Source, x.Priority, x.ReportedConcerns, x.Items.OrderBy(i => i.Position).Select(i => i.Description).ToArray(),
            x.Notes, x.Odometer, x.OdometerUnit), x.Status, x.AppointmentUtc, x.AppointmentTimeZone, x.CheckedInAtUtc,
        x.CancellationReason, x.CreatedById, x.UpdatedById, x.CreatedAtUtc, x.UpdatedAtUtc, Convert.ToBase64String(x.RowVersion),
        x.History.OrderBy(h => h.CreatedAtUtc).ThenBy(h => h.Id).Select(h => new RequestHistoryDto(h.Previous, h.Current, h.ActorId, h.CreatedAtUtc, h.Action)).ToArray());
}
