
namespace AutoCare360.Domain.Users;

public sealed class EmployeeSession
{
    private EmployeeSession() { }

    public EmployeeSession(string id, Guid tenantId, Guid employeeId, long securityVersion,
        byte[] protectedTicket, DateTime now, TimeSpan idleTimeout, TimeSpan absoluteTimeout)
    {
        if (idleTimeout <= TimeSpan.Zero || absoluteTimeout < idleTimeout)
            throw new ArgumentOutOfRangeException(nameof(idleTimeout));

        Id = id;
        TenantId = tenantId;
        EmployeeId = employeeId;
        SecurityVersion = securityVersion;
        ProtectedTicket = protectedTicket;
        CreatedAtUtc = now;
        AbsoluteExpiresAtUtc = now.Add(absoluteTimeout);
        IdleExpiresAtUtc = now.Add(idleTimeout);
        LastActivityAtUtc = now;
    }

    public string Id { get; private set; } = string.Empty;
    public Guid TenantId { get; private set; }
    public Guid EmployeeId { get; private set; }
    public long SecurityVersion { get; private set; }
    public byte[] ProtectedTicket { get; private set; } = [];
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime LastActivityAtUtc { get; private set; }
    public DateTime IdleExpiresAtUtc { get; private set; }
    public DateTime AbsoluteExpiresAtUtc { get; private set; }
    public DateTime? RevokedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    public bool IsLive(DateTime now) =>
        RevokedAtUtc is null && now < IdleExpiresAtUtc && now < AbsoluteExpiresAtUtc;

    public bool IsFor(UserAccount? employee, Tenant? tenant) =>
        tenant?.Id == TenantId && tenant.IsActive &&
        employee?.Id == EmployeeId && employee.TenantId == TenantId &&
        employee.State == AccountState.Active && employee.SecurityVersion == SecurityVersion;

    public bool TryRenew(DateTime now, TimeSpan idleTimeout)
    {
        if (!IsLive(now) || idleTimeout <= TimeSpan.Zero) return false;
        if (now <= LastActivityAtUtc) return true;
        LastActivityAtUtc = now;
        var remaining = AbsoluteExpiresAtUtc - now;
        IdleExpiresAtUtc = idleTimeout >= remaining ? AbsoluteExpiresAtUtc : now.Add(idleTimeout);
        return true;
    }

    public void Revoke(DateTime now) => RevokedAtUtc ??= now;
}
