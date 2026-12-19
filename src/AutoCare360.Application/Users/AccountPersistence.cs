using AutoCare360.Domain.Users;

namespace AutoCare360.Application.Users;

public interface IAccountStore
{
    Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken);
    Task<Tenant?> FindTenantAsync(string code, CancellationToken cancellationToken);
    Task<Tenant?> FindTenantAsync(Guid id, CancellationToken cancellationToken);
    Task<UserAccount?> FindAccountAsync(Guid tenantId, Guid id, CancellationToken cancellationToken);
    Task<UserAccount?> FindAccountAsync(Guid tenantId, string login, CancellationToken cancellationToken);
    Task<int> CountActiveAdministratorsAsync(Guid tenantId, CancellationToken cancellationToken);
    Task<AccountChallenge?> FindChallengeAsync(Guid id, CancellationToken cancellationToken);
    Task LockTenantAsync(Guid tenantId, CancellationToken cancellationToken);
    void Add(Tenant tenant, Workshop workshop);
    void Add(UserAccount account);
    void Add(AccountChallenge challenge);
    void Add(SecurityAuditEvent audit);
}

public enum PasswordCheck { Failed, Verified, UpgradeRequired }

public interface IAccountPasswords
{
    string Hash(UserAccount account, string password);
    PasswordCheck Verify(UserAccount account, string hash, string password);
    void VerifyDummy(string password);
}

public interface IPasswordBlocklist
{
    Task<bool> ContainsAsync(string password, CancellationToken cancellationToken);
}

public interface IChallengeSecrets
{
    ChallengeSecret Create();
    bool Matches(string secret, byte[] verifier);
}

// The secret is handed to trusted in-process callers for verified out-of-band delivery.
public sealed class ChallengeSecret(string value, byte[] verifier)
{
    public string Value { get; } = value;
    public byte[] Verifier { get; } = verifier;
}

public sealed class AccountWriteConflictException() : Exception("Account data changed concurrently. Retry the operation.");

public sealed class AccountChallengeReceipt(Guid id, string secret, DateTime expiresAtUtc)
{
    public Guid Id { get; } = id;
    public string Secret { get; } = secret;
    public DateTime ExpiresAtUtc { get; } = expiresAtUtc;
}

public sealed record EmployeeAccount(Guid Id, Guid TenantId, string UserLogin, string DisplayName,
    AccountState State, IReadOnlyList<string> Roles, long SecurityVersion);

public sealed record VerifiedEmployee(Guid Id, Guid TenantId, long SecurityVersion);
