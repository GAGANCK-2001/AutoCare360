using System.Text;
using AutoCare360.Domain.Users;

namespace AutoCare360.Application.Users;

// Internal use cases. Future adapters must obtain actor and tenant IDs from a validated identity.
public sealed class AccountManagement(
    IAccountStore store, IAccountPasswords passwords, IPasswordBlocklist blocklist,
    IChallengeSecrets secrets, TimeProvider time)
{
    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public Task<EmployeeAccount> GetAsync(Guid tenant, Guid actor, Guid target, CancellationToken ct) =>
        ForEmployee(tenant, actor, target, "users.read", false, (account, _) => Task.FromResult(Summary(account)), ct);

    public Task<(EmployeeAccount Account, AccountChallengeReceipt Activation)> CreateAsync(
        Guid tenant, Guid actor, string login, string name, IReadOnlyCollection<string> roles, CancellationToken ct) =>
        store.ExecuteAsync(async token =>
        {
            await store.LockTenantAsync(tenant, token);
            var admin = await RequireActor(tenant, actor, "users.manage", token);
            if (roles.Count > 0) RequirePermission(admin, "users.assign_role");
            var employee = new UserAccount(tenant, login, name);
            foreach (var role in roles) employee.AssignRole(tenant, role);
            store.Add(employee);
            var receipt = Issue(employee, ChallengePurpose.Activation, actor);
            Audit(employee, actor, "employee.created");
            return (Summary(employee), receipt);
        }, ct);

    public Task<EmployeeAccount> UpdateProfileAsync(Guid tenant, Guid actor, Guid target, string name, CancellationToken ct) =>
        ForEmployee(tenant, actor, target, "users.manage", true, (account, _) =>
        {
            account.UpdateDisplayName(name);
            Audit(account, actor, "employee.profile.updated");
            return Task.FromResult(Summary(account));
        }, ct);

    public Task<EmployeeAccount> SetRoleAsync(Guid tenant, Guid actor, Guid target, string role, bool assigned, CancellationToken ct) =>
        ForEmployee(tenant, actor, target, "users.assign_role", true, async (account, token) =>
        {
            if (assigned) account.AssignRole(tenant, role);
            else
            {
                if (role == RoleCatalog.Administrator) await ProtectLastAdmin(account, token);
                account.RemoveRole(role);
            }
            Audit(account, actor, assigned ? "employee.role.assigned" : "employee.role.removed");
            return Summary(account);
        }, ct);

    public Task<EmployeeAccount> SetActiveAsync(Guid tenant, Guid actor, Guid target, bool active, CancellationToken ct) =>
        ForEmployee(tenant, actor, target, "users.manage", true, async (account, token) =>
        {
            if (active) account.Reactivate();
            else
            {
                await ProtectLastAdmin(account, token);
                account.Deactivate();
            }
            Audit(account, actor, active ? "employee.reactivated" : "employee.deactivated");
            return Summary(account);
        }, ct);

    public Task<AccountChallengeReceipt> IssueChallengeAsync(
        Guid tenant, Guid actor, Guid target, ChallengePurpose purpose, CancellationToken ct) =>
        ForEmployee(tenant, actor, target, "users.recover", true, (account, _) =>
        {
            if (!Enum.IsDefined(purpose) ||
                account.State != (purpose == ChallengePurpose.Activation ? AccountState.PendingActivation : AccountState.Active))
                throw new InvalidOperationException("Account is not eligible for this challenge.");
            if (account.Roles.Any(role => role.RoleCode == RoleCatalog.Administrator))
                throw new InvalidOperationException("Privileged challenge recovery requires independent approval.");
            account.InvalidateSecurityState();
            return Task.FromResult(Issue(account, purpose, actor));
        }, ct);

    public async Task<bool> ConsumeChallengeAsync(Guid id, string secret, ChallengePurpose purpose, string password, CancellationToken ct)
    {
        if (!Enum.IsDefined(purpose)) return false;
        try
        {
            return await store.ExecuteAsync(async token =>
            {
                var challenge = await store.FindChallengeAsync(id, token);
                if (challenge is null || !secrets.Matches(secret, challenge.Verifier)) return false;
                await store.LockTenantAsync(challenge.TenantId, token);
                var tenant = await store.FindTenantAsync(challenge.TenantId, token);
                var account = await store.FindAccountAsync(challenge.TenantId, challenge.UserId, token);
                if (tenant?.IsActive != true || account is null || !challenge.CanConsume(account, purpose, Now)) return false;
                var hash = await NewHash(account, password, token);
                var now = Now;
                if (!challenge.CanConsume(account, purpose, now)) return false;
                challenge.Consume(account, purpose, now);
                if (purpose == ChallengePurpose.Activation) account.Activate(hash);
                else account.ChangeCredential(hash);
                Audit(account, null, purpose == ChallengePurpose.Activation ? "employee.activated" : "employee.password.reset");
                return true;
            }, ct);
        }
        catch (AccountWriteConflictException) { return false; }
    }

    public Task<bool> ChangePasswordAsync(Guid tenantId, Guid employeeId, string current, string replacement, CancellationToken ct, long? expectedVersion = null) =>
        store.ExecuteAsync(async token =>
        {
            var tenant = await store.FindTenantAsync(tenantId, token);
            var account = await store.FindAccountAsync(tenantId, employeeId, token);
            if (tenant?.IsActive != true || account?.State != AccountState.Active ||
                (expectedVersion.HasValue && account.SecurityVersion != expectedVersion.Value) ||
                !CanVerify(current) || account.IsLocked(Now) || account.PasswordHash is not { } hash ||
                passwords.Verify(account, hash, current) == PasswordCheck.Failed) return false;
            account.ChangeCredential(await NewHash(account, replacement, token));
            Audit(account, employeeId, "employee.password.changed");
            return true;
        }, ct);

    public async Task<VerifiedEmployee?> VerifyCredentialsAsync(string tenantCode, string login, string password, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            try { return await store.ExecuteAsync(token => Verify(tenantCode, login, password, token), ct); }
            catch (AccountWriteConflictException) when (attempt < 2) { }
            catch (AccountWriteConflictException) { return null; }
        }
    }

    private async Task<VerifiedEmployee?> Verify(string tenantCode, string login, string password, CancellationToken ct)
    {
        var tenant = await FindTenantForLogin(tenantCode, ct);
        UserAccount? account = null;
        string? normalizedLogin = null;
        try { normalizedLogin = AccountText.Normalize(login, 100); }
        catch (ArgumentException) { }
        if (tenant?.IsActive == true && normalizedLogin is not null)
            account = await store.FindAccountAsync(tenant.Id, normalizedLogin, ct);

        var canVerify = CanVerify(password);
        var active = account?.State == AccountState.Active && !account.IsLocked(Now);
        var result = PasswordCheck.Failed;
        if (active && canVerify && account!.PasswordHash is { } hash)
            result = passwords.Verify(account, hash, password);
        else if (canVerify)
            passwords.VerifyDummy(password);

        if (result == PasswordCheck.Failed)
        {
            if (active && canVerify) account!.RecordFailure(Now);
            store.Add(new SecurityAuditEvent(tenant?.Id, account?.Id, null, "credentials.rejected", Guid.NewGuid()));
            return null;
        }

        account!.ClearFailures();
        if (result == PasswordCheck.UpgradeRequired) account.UpgradeHash(passwords.Hash(account, password));
        Audit(account, account.Id, "credentials.verified");
        return new VerifiedEmployee(account.Id, account.TenantId, account.SecurityVersion);
    }

    private async Task<Tenant?> FindTenantForLogin(string code, CancellationToken ct)
    {
        string normalized;
        try { normalized = AccountText.Normalize(code, 64); }
        catch (ArgumentException) { return null; }
        return await store.FindTenantAsync(normalized, ct);
    }

    private async Task<UserAccount> RequireActor(Guid tenantId, Guid actorId, string permission, CancellationToken ct)
    {
        var tenant = await store.FindTenantAsync(tenantId, ct);
        var actor = await store.FindAccountAsync(tenantId, actorId, ct);
        if (tenant?.IsActive != true || actor?.State != AccountState.Active)
            throw new UnauthorizedAccessException("Employee operation is forbidden.");
        RequirePermission(actor, permission);
        return actor;
    }

    private static void RequirePermission(UserAccount actor, string permission)
    {
        if (!actor.Roles.Any(role => RoleCatalog.Grants(role.RoleCode, permission)))
            throw new UnauthorizedAccessException("Employee operation is forbidden.");
    }

    private Task<T> ForEmployee<T>(Guid tenant, Guid actor, Guid target, string permission, bool serialize,
        Func<UserAccount, CancellationToken, Task<T>> operation, CancellationToken ct) =>
        store.ExecuteAsync(async token =>
        {
            if (serialize) await store.LockTenantAsync(tenant, token);
            await RequireActor(tenant, actor, permission, token);
            var account = await store.FindAccountAsync(tenant, target, token)
                ?? throw new KeyNotFoundException("Employee account was not found.");
            return await operation(account, token);
        }, ct);

    private async Task ProtectLastAdmin(UserAccount account, CancellationToken ct)
    {
        if (account.State == AccountState.Active && account.Roles.Any(role => role.RoleCode == RoleCatalog.Administrator) &&
            await store.CountActiveAdministratorsAsync(account.TenantId, ct) <= 1)
            throw new InvalidOperationException("The tenant must retain an active administrator.");
    }

    internal AccountChallengeReceipt Issue(UserAccount account, ChallengePurpose purpose, Guid? actor)
    {
        var secret = secrets.Create();
        var expiration = Now.AddMinutes(30);
        var challenge = new AccountChallenge(account, purpose, secret.Verifier, expiration);
        store.Add(challenge);
        Audit(account, actor, purpose == ChallengePurpose.Activation ? "activation.issued" : "recovery.issued");
        return new AccountChallengeReceipt(challenge.Id, secret.Value, expiration);
    }

    private async Task<string> NewHash(UserAccount account, string password, CancellationToken ct)
    {
        if (!CanVerify(password) || password.EnumerateRunes().Count() < 15 ||
            await blocklist.ContainsAsync(password, ct))
            throw new PasswordPolicyException();
        return passwords.Hash(account, password);
    }

    private static bool CanVerify(string? password) => password is { Length: > 0 and <= 256 } &&
        password.EnumerateRunes().Count() <= 128;

    private void Audit(UserAccount account, Guid? actor, string code) =>
        store.Add(new SecurityAuditEvent(account.TenantId, account.Id, actor, code, Guid.NewGuid()));

    private static EmployeeAccount Summary(UserAccount account) => new(account.Id, account.TenantId,
        account.UserLogin, account.DisplayName, account.State, account.Roles.Select(role => role.RoleCode).ToArray(),
        account.SecurityVersion);
}
