using AutoCare360.Domain.Common;

namespace AutoCare360.Domain.Users;

public enum AccountState { PendingActivation, Active, Inactive }

public sealed class UserAccount : Entity
{
    private readonly List<UserRole> _roles = [];
    private UserAccount() { }

    public UserAccount(Guid tenantId, string userLogin, string displayName)
    {
        TenantId = tenantId != Guid.Empty ? tenantId : throw new ArgumentException("Tenant is required.");
        UserLogin = AccountText.Required(userLogin, 100);
        NormalizedLogin = AccountText.Normalize(UserLogin, 100);
        DisplayName = AccountText.Required(displayName, 150);
    }

    public Guid TenantId { get; private set; }
    public string UserLogin { get; private set; } = string.Empty;
    public string NormalizedLogin { get; private set; } = string.Empty;
    public string DisplayName { get; private set; } = string.Empty;
    public AccountState State { get; private set; }
    public string? PasswordHash { get; private set; }
    public long SecurityVersion { get; private set; }
    public int FailedAttempts { get; private set; }
    public DateTime? LockedUntilUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
    public IReadOnlyCollection<UserRole> Roles => _roles.AsReadOnly();

    public void UpdateDisplayName(string name)
    {
        DisplayName = AccountText.Required(name, 150);
        Touch();
    }

    public void AssignRole(Guid tenantId, string roleCode)
    {
        if (tenantId != TenantId) throw new InvalidOperationException("Role assignment must stay within the tenant.");
        RoleCatalog.RequireKnown(roleCode);
        if (_roles.Any(role => role.RoleCode == roleCode)) return;
        _roles.Add(new UserRole(TenantId, Id, roleCode));
        AdvanceSecurityVersion();
    }

    public void RemoveRole(string roleCode)
    {
        RoleCatalog.RequireKnown(roleCode);
        if (_roles.RemoveAll(role => role.RoleCode == roleCode) > 0) AdvanceSecurityVersion();
    }

    public void Deactivate()
    {
        if (State == AccountState.PendingActivation)
            throw new InvalidOperationException("A pending account cannot be deactivated.");
        if (State == AccountState.Inactive) return;
        State = AccountState.Inactive;
        AdvanceSecurityVersion();
    }

    public void Reactivate()
    {
        if (State != AccountState.Inactive || PasswordHash is null)
            throw new InvalidOperationException("Account cannot be reactivated.");
        State = AccountState.Active;
        ClearFailures();
        AdvanceSecurityVersion();
    }

    public void Activate(string hash)
    {
        if (State != AccountState.PendingActivation) throw new InvalidOperationException("Account is not pending activation.");
        SetCredential(hash);
        State = AccountState.Active;
    }

    public void ChangeCredential(string hash)
    {
        if (State != AccountState.Active) throw new InvalidOperationException("Account is not active.");
        SetCredential(hash);
    }

    public void UpgradeHash(string hash)
    {
        if (State != AccountState.Active || PasswordHash is null)
            throw new InvalidOperationException("Account has no active credential.");
        PasswordHash = AccountText.Required(hash, 512);
        Touch();
    }

    public void InvalidateSecurityState() => AdvanceSecurityVersion();

    public bool IsLocked(DateTime now) => LockedUntilUtc > now;

    public void RecordFailure(DateTime now)
    {
        if (IsLocked(now)) return;
        if (LockedUntilUtc is not null) ClearFailures();
        FailedAttempts = Math.Min(FailedAttempts + 1, 5);
        if (FailedAttempts == 5) LockedUntilUtc = now.AddMinutes(15);
        Touch();
    }

    public void ClearFailures()
    {
        if (FailedAttempts == 0 && LockedUntilUtc is null) return;
        FailedAttempts = 0;
        LockedUntilUtc = null;
        Touch();
    }

    private void SetCredential(string hash)
    {
        PasswordHash = AccountText.Required(hash, 512);
        ClearFailures();
        AdvanceSecurityVersion();
    }

    private void AdvanceSecurityVersion()
    {
        SecurityVersion++;
        Touch();
    }
}
