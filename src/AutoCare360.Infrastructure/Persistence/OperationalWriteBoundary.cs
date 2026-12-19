using System.Data;
using AutoCare360.Application.Tenancy;
using AutoCare360.Application.Users;
using AutoCare360.Domain.Users;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.Infrastructure.Persistence;

public sealed class OperationalWriteBoundary(AutoCare360DbContext db, TimeProvider clock) : IOperationalWriteBoundary
{
    public async Task ExecuteAsync(VerifiedEmployee identity, string sessionId, string permission,
        Func<Task<bool>> operation, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var session = await EmployeeSessionLock.ReadAsync(db, sessionId, ct);
        var tenant = await db.Set<Tenant>().AsNoTracking().SingleOrDefaultAsync(t => t.Id == identity.TenantId, ct);
        var employee = await db.Users.AsNoTracking().Include(e => e.Roles)
            .SingleOrDefaultAsync(e => e.TenantId == identity.TenantId && e.Id == identity.Id, ct);

        if (session is null || session.SecurityVersion != identity.SecurityVersion ||
            session.TenantId != identity.TenantId || session.EmployeeId != identity.Id ||
            !session.IsFor(employee, tenant) || !session.IsLive(clock.GetUtcNow().UtcDateTime))
            throw new AuthenticationRejectedException();

        if (!employee!.Roles.Any(role => RoleCatalog.Grants(role.RoleCode, permission)))
            throw new OperationalPermissionDeniedException();

        if (await operation()) await transaction.CommitAsync(ct);
    }
}
