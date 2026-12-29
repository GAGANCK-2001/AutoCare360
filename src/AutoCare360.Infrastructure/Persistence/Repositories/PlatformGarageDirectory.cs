using AutoCare360.Application.Users;
using AutoCare360.Domain.Users;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.Infrastructure.Persistence.Repositories;

public sealed class PlatformGarageDirectory(IDbContextFactory<AutoCare360DbContext> factory) : IPlatformGarageDirectory
{
    public async Task<PlatformGaragePage> ListAsync(int pageNumber, int pageSize, CancellationToken ct)
    {
        if (pageNumber is < 1 or > 1000000 || pageSize is < 1 or > 100)
            throw new ArgumentOutOfRangeException(nameof(pageNumber));
        await using var db = await factory.CreateDbContextAsync(ct);
        var garages = db.Set<Tenant>().AsNoTracking();
        var total = await garages.CountAsync(ct);
        var items = await garages.OrderBy(t => t.Code).ThenBy(t => t.Id)
            .Skip((pageNumber - 1) * pageSize).Take(pageSize)
            .Select(t => new PlatformGarageSummary(t.Id, t.Code, t.Name, t.IsActive)).ToListAsync(ct);
        return new(items, pageNumber, pageSize, total);
    }

    public async Task<PlatformGarageDetail?> FindAsync(Guid garageId, int pageNumber, int pageSize, CancellationToken ct)
    {
        if (pageNumber is < 1 or > 1000000 || pageSize is < 1 or > 100)
            throw new ArgumentOutOfRangeException(nameof(pageNumber));
        await using var db = await factory.CreateDbContextAsync(ct);
        var garage = await db.Set<Tenant>().AsNoTracking().Where(t => t.Id == garageId)
            .Select(t => new PlatformGarageSummary(t.Id, t.Code, t.Name, t.IsActive)).SingleOrDefaultAsync(ct);
        if (garage is null) return null;
        var workshops = db.Set<Workshop>().AsNoTracking().Where(w => w.TenantId == garageId);
        var total = await workshops.CountAsync(ct);
        var items = await workshops.OrderBy(w => w.Code).ThenBy(w => w.Id)
            .Skip((pageNumber - 1) * pageSize).Take(pageSize)
            .Select(w => new PlatformWorkshopSummary(w.Id, w.Code, w.Name)).ToListAsync(ct);
        return new(garage.Id, garage.Code, garage.Name, garage.IsActive, new(items, pageNumber, pageSize, total));
    }
}
