using AutoCare360.Domain.Common;

namespace AutoCare360.Domain.Users;

public sealed class UserAccount : Entity
{
    private UserAccount() { }

    public UserAccount(
        string userLogin,
        string passwordHash,
        string tenantId,
        string displayName,
        string role)
    {
        InitializeLoginDetails(userLogin, passwordHash, tenantId, displayName, role);
    }

    public string UserLogin { get; private set; } = string.Empty;
    public string PasswordHash { get; private set; } = string.Empty;
    public string TenantId { get; private set; } = string.Empty;
    public string DisplayName { get; private set; } = string.Empty;
    public string Role { get; private set; } = string.Empty;
    public bool IsActive { get; private set; } = true;

    private void InitializeLoginDetails(
        string userLogin,
        string passwordHash,
        string tenantId,
        string displayName,
        string role)
    {
        if (string.IsNullOrWhiteSpace(userLogin))
            throw new ArgumentException("User login is required.", nameof(userLogin));

        if (string.IsNullOrWhiteSpace(passwordHash))
            throw new ArgumentException("A password hash is required.", nameof(passwordHash));

        if (string.IsNullOrWhiteSpace(tenantId))
            throw new ArgumentException("Tenant ID is required.", nameof(tenantId));

        if (string.IsNullOrWhiteSpace(displayName))
            throw new ArgumentException("Display name is required.", nameof(displayName));

        if (string.IsNullOrWhiteSpace(role))
            throw new ArgumentException("Role is required.", nameof(role));

        UserLogin = userLogin.Trim();
        PasswordHash = passwordHash;
        TenantId = tenantId.Trim();
        DisplayName = displayName.Trim();
        Role = role.Trim();
    }

    public void SetPasswordHash(string passwordHash)
    {
        if (string.IsNullOrWhiteSpace(passwordHash))
            throw new ArgumentException("A password hash is required.", nameof(passwordHash));

        PasswordHash = passwordHash;
        Touch();
    }

    public void Deactivate()
    {
        if (IsActive)
        {
            IsActive = false;
            Touch();
        }
    }
}
