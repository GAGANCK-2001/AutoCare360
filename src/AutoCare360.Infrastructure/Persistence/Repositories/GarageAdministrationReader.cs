using AutoCare360.Application.Tenancy;
using AutoCare360.Application.Users;
using AutoCare360.Domain.Users;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.Infrastructure.Persistence.Repositories;

public sealed class GarageAdministrationReader(
    IDbContextFactory<AutoCare360DbContext> factory, ICurrentTenant currentTenant) : IGarageAdministrationReader
{
    private Guid TenantId => currentTenant.TenantId is var id && id != Guid.Empty
        ? id : throw new TenantContextUnavailableException();

    public async Task<GarageOverview?> ReadGarageAsync(WorkshopDirectoryQuery query, CancellationToken ct)
    {
        if (!query.IsValid) throw new ArgumentException("Invalid workshop directory query.", nameof(query));
        var tenantId = TenantId;
        await using var db = await factory.CreateDbContextAsync(ct);
        var tenant = await db.Set<Tenant>().AsNoTracking()
            .Where(t => t.Id == tenantId && t.IsActive)
            .Select(t => new { t.Id, t.Code, t.Name, t.IsActive, t.CreatedAtUtc, t.UpdatedAtUtc })
            .SingleOrDefaultAsync(ct);
        if (tenant is null) return null;
        var workshops = ScopedWorkshops(db.Set<Workshop>().AsNoTracking(), tenantId);
        var total = await workshops.CountAsync(ct);
        var items = await WorkshopPage(workshops, query)
            .Select(w => new WorkshopOverview(w.Id, w.Code, w.Name, w.TimeZoneId))
            .ToListAsync(ct);
        return new(tenant.Id, tenant.Code, tenant.Name, tenant.IsActive,
            tenant.CreatedAtUtc, tenant.UpdatedAtUtc, new(items, query.PageNumber, query.PageSize, total));
    }

    internal static IQueryable<Workshop> ScopedWorkshops(IQueryable<Workshop> source, Guid tenantId) =>
        source.Where(w => w.TenantId == tenantId);

    internal static IQueryable<Workshop> WorkshopPage(IQueryable<Workshop> source, WorkshopDirectoryQuery query) =>
        source.OrderBy(w => w.Code).ThenBy(w => w.Id)
            .Skip((query.PageNumber - 1) * query.PageSize).Take(query.PageSize);

    public async Task<EmployeeDirectoryPage> ListEmployeesAsync(EmployeeDirectoryQuery query, CancellationToken ct)
    {
        if (!query.IsValid) throw new ArgumentException("Invalid employee directory query.", nameof(query));
        var tenantId = TenantId;
        await using var db = await factory.CreateDbContextAsync(ct);
        var employees = db.Users.AsNoTracking()
            .Where(u => u.TenantId == tenantId && db.Set<Tenant>().Any(t => t.Id == tenantId && t.IsActive));
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim();
            var normalized = search.ToUpperInvariant();
            employees = employees.Where(u => u.NormalizedLogin.Contains(normalized) || u.DisplayName.Contains(search));
        }
        if (query.State is { } state) employees = employees.Where(u => u.State == state);
        var total = await employees.CountAsync(ct);
        var ordered = (query.SortBy, query.Descending) switch
        {
            ("name", true) => employees.OrderByDescending(u => u.DisplayName).ThenBy(u => u.NormalizedLogin),
            ("name", false) => employees.OrderBy(u => u.DisplayName).ThenBy(u => u.NormalizedLogin),
            (_, true) => employees.OrderByDescending(u => u.NormalizedLogin),
            _ => employees.OrderBy(u => u.NormalizedLogin)
        };
        // Project only directory fields; password hashes, security versions and session data never enter this result.
        var rows = await ordered.Skip((query.PageNumber - 1) * query.PageSize).Take(query.PageSize)
            .Select(u => new { u.Id, u.UserLogin, u.DisplayName, u.State, u.CreatedAtUtc, u.UpdatedAtUtc })
            .ToListAsync(ct);
        var ids = rows.Select(r => r.Id).ToArray();
        List<RoleProjection> assignments = ids.Length == 0 ? [] : await db.Set<UserRole>().AsNoTracking()
            .Where(r => r.TenantId == tenantId && ids.Contains(r.UserId))
            .OrderBy(r => r.RoleCode)
            .Select(r => new RoleProjection(r.UserId, r.RoleCode))
            .ToListAsync(ct);
        var roles = assignments.ToLookup(r => r.UserId, r => r.RoleCode);
        var result = rows.Select(r => new EmployeeDirectoryEntry(r.Id, r.UserLogin, r.DisplayName,
            r.State.ToString(), roles[r.Id].ToArray(), r.CreatedAtUtc, r.UpdatedAtUtc)).ToArray();
        return new(result, query.PageNumber, query.PageSize, total);
    }

    private sealed record RoleProjection(Guid UserId, string RoleCode);
}
