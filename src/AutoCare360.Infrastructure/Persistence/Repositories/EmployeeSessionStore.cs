
using System.Data;
using AutoCare360.Application.Users;
using AutoCare360.Domain.Users;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.Infrastructure.Persistence.Repositories;

public sealed class EmployeeSessionStore(IDbContextFactory<AutoCare360DbContext> factory, TimeProvider clock)
    : IEmployeeSessionStore
{
    public async Task<CurrentEmployee?> CreateAsync(EmployeeSession session, string? replaces, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (replaces is not null && replaces != session.Id)
            await RevokeAsync(db, replaces, ct);

        var (employee, tenant) = await ReadIdentityAsync(db, session, ct);
        if (!session.IsFor(employee, tenant) || !session.IsLive(Now)) return null;

        db.Add(session);
        db.Add(new SecurityAuditEvent(session.TenantId, session.EmployeeId, session.EmployeeId,
            "session.created", Guid.NewGuid()));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Summary(employee!, tenant!);
    }

    public async Task<ActiveEmployeeSession?> RetrieveAsync(string id, TimeSpan idleTimeout, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        // Take the update lock before reading so two renewals cannot both promote a shared lock.
        var session = await LockSessionAsync(db, id, ct);
        if (session is null || !session.IsLive(Now)) return null;

        var (employee, tenant) = await ReadIdentityAsync(db, session, ct);
        if (!session.IsFor(employee, tenant) || !session.TryRenew(Now, idleTimeout)) return null;

        var summary = Summary(employee!, tenant!);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new ActiveEmployeeSession(session.ProtectedTicket, session.SecurityVersion, summary);
    }

    public async Task RevokeAsync(string id, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await RevokeAsync(db, id, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task RevokeAsync(AutoCare360DbContext db, string id, CancellationToken ct)
    {
        var session = await LockSessionAsync(db, id, ct);
        if (session is null || session.RevokedAtUtc is not null) return;
        session.Revoke(Now);
        db.Add(new SecurityAuditEvent(session.TenantId, session.EmployeeId, session.EmployeeId,
            "session.revoked", Guid.NewGuid()));
    }

    private static Task<EmployeeSession?> LockSessionAsync(AutoCare360DbContext db, string id, CancellationToken ct)
    {
        var key = new SqlParameter("@id", SqlDbType.VarChar, 64) { Value = id };
        return db.Set<EmployeeSession>()
            .FromSqlRaw("SELECT * FROM [EmployeeSessions] WITH (UPDLOCK) WHERE [Id] = @id", key)
            .SingleOrDefaultAsync(ct);
    }

    private static async Task<(UserAccount?, Tenant?)> ReadIdentityAsync(
        AutoCare360DbContext db, EmployeeSession session, CancellationToken ct)
    {
        var tenant = await db.Set<Tenant>().AsNoTracking().SingleOrDefaultAsync(t => t.Id == session.TenantId, ct);
        var employee = await db.Users.AsNoTracking().Include(e => e.Roles)
            .SingleOrDefaultAsync(e => e.TenantId == session.TenantId && e.Id == session.EmployeeId, ct);
        return (employee, tenant);
    }

    private static CurrentEmployee Summary(UserAccount employee, Tenant tenant)
    {
        var roles = employee.Roles.Select(role => role.RoleCode).Order(StringComparer.Ordinal).ToArray();
        return new CurrentEmployee(employee.Id, employee.DisplayName, tenant.Id, tenant.Code, roles,
            RoleCatalog.PermissionsFor(roles));
    }

    private DateTime Now => clock.GetUtcNow().UtcDateTime;
}
