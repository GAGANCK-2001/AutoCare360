using AutoCare360.Application.Users;
using AutoCare360.Api.Security;
using AutoCare360.Domain.Users;
using AutoCare360.Infrastructure.Security;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class AccountUseCaseTests
{
    private readonly Store store = new();
    private readonly FrameworkAccountPasswords passwords = new();
    private readonly Clock clock = new();
    private readonly Blocklist blocklist = new();
    private AccountManagement Accounts => new(store, passwords, blocklist, new ChallengeSecrets(), clock);
    private static string NewPassword() => Guid.NewGuid().ToString("N");

    [Fact]
    public async Task LocalOperatorRepeatDoesNotCreateOrChangeAccounts()
    {
        var password = NewPassword();
        Assert.True(await LocalAdministratorCommand.ProvisionAsync(store, Accounts, "garage", "Garage", "main", "Main", "owner", "Owner", password));
        var user = Assert.Single(store.Users);
        var hash = user.PasswordHash;
        var auditCount = store.Audits.Count;
        Assert.False(await LocalAdministratorCommand.ProvisionAsync(store, Accounts, " GARAGE ", "Different", "other", "Other", "other", "Other", NewPassword()));
        Assert.Single(store.Users);
        Assert.Single(store.Workshops);
        Assert.Equal(hash, user.PasswordHash);
        Assert.Equal(auditCount, store.Audits.Count);
        Assert.Equal(AccountState.Active, user.State);
    }

    [Fact]
    public async Task ProvisioningRequiresApprovalAndDoesNotReplay()
    {
        var provisioning = new FirstAdministratorProvisioning(store, Accounts);
        await Assert.ThrowsAsync<ArgumentException>(async () =>
            await provisioning.ProvisionAsync("garage", "Garage", "west", "West", "operator", "Operator", Guid.Empty, default));
        var approval = Guid.NewGuid();
        var provisioned = await Provision("garage", approval);
        Assert.Single(store.Workshops);
        Assert.Equal(AccountState.PendingActivation, store.Users.Single().State);
        Assert.Contains(store.Audits, audit => audit.CorrelationId == approval && audit.EventCode == "tenant.bootstrap.approved");
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await Provision(" GARAGE ", approval));
        Assert.NotEqual(Guid.Empty, provisioned.AccountId);
    }

    [Fact]
    public async Task ActivationIsSingleUseAcrossConcurrentCallers()
    {
        var provisioned = await Provision();
        var receipt = provisioned.Activation;
        var secret = NewPassword();
        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() =>
            Accounts.ConsumeChallengeAsync(receipt.Id, receipt.Secret, ChallengePurpose.Activation, secret, default))));
        Assert.Equal(1, results.Count(result => result));
        Assert.Equal(AccountState.Active, store.Users.Single().State);
        Assert.Single(store.Audits, audit => audit.EventCode == "employee.activated");
    }

    [Fact]
    public async Task ActivationRejectsWrongSecretExpiryAndBlockedPassword()
    {
        var provisioned = await Provision();
        var receipt = provisioned.Activation;
        Assert.False(await Accounts.ConsumeChallengeAsync(receipt.Id, NewPassword(), ChallengePurpose.Activation, NewPassword(), default));
        blocklist.Blocked = true;
        await Assert.ThrowsAsync<PasswordPolicyException>(() =>
            Accounts.ConsumeChallengeAsync(receipt.Id, receipt.Secret, ChallengePurpose.Activation, NewPassword(), default));
        clock.Now = clock.Now.AddMinutes(30);
        Assert.False(await Accounts.ConsumeChallengeAsync(receipt.Id, receipt.Secret, ChallengePurpose.Activation, NewPassword(), default));
        Assert.Equal(AccountState.PendingActivation, store.Users.Single().State);
    }

    [Fact]
    public async Task RejectingPendingEmployeeDeactivationLeavesOriginalActivationUsable()
    {
        var owner = await Provision();
        await Activate(owner.Activation);
        var employee = await Accounts.CreateAsync(owner.TenantId, owner.AccountId, "worker", "Employee",
            [RoleCatalog.ServiceAdvisor], default);
        var account = store.Users.Single(user => user.Id == employee.Account.Id);
        var foreignOwner = await Provision("other-garage");
        await Activate(foreignOwner.Activation);

        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            Accounts.SetActiveAsync(foreignOwner.TenantId, foreignOwner.AccountId, account.Id, false, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Accounts.SetActiveAsync(owner.TenantId, owner.AccountId, account.Id, false, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Accounts.SetActiveAsync(owner.TenantId, owner.AccountId, account.Id, true, default));
        Assert.Equal(AccountState.PendingActivation, account.State);
        Assert.Equal(employee.Account.SecurityVersion, account.SecurityVersion);
        Assert.Null(account.PasswordHash);
        Assert.DoesNotContain(store.Audits, audit => audit.EventCode is "employee.deactivated" or "employee.reactivated");

        var password = NewPassword();
        await Activate(employee.Activation, password);
        Assert.Equal(AccountState.Active, account.State);
        Assert.Equal(employee.Account.SecurityVersion + 1, account.SecurityVersion);
        Assert.NotNull(await Accounts.VerifyCredentialsAsync("garage", "worker", password, default));
    }

    [Fact]
    public async Task LastActiveAdministratorSurvivesRoleRemovalAndDeactivation()
    {
        var (tenant, _, admin, activation) = await Provision();
        await Activate(activation);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Accounts.SetActiveAsync(tenant, admin, admin, false, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Accounts.SetRoleAsync(tenant, admin, admin, RoleCatalog.Administrator, false, default));
        var other = await Accounts.CreateAsync(tenant, admin, "second", "Second", [RoleCatalog.Administrator], default);
        await Activate(other.Activation);
        await Accounts.SetActiveAsync(tenant, admin, admin, false, default);
        var inactiveAdmin = store.Users.Single(account => account.Id == admin);
        Assert.Equal(AccountState.Inactive, inactiveAdmin.State);
        var inactiveVersion = inactiveAdmin.SecurityVersion;
        await Accounts.SetActiveAsync(tenant, other.Account.Id, admin, true, default);
        Assert.Equal(AccountState.Active, inactiveAdmin.State);
        Assert.Equal(inactiveVersion + 1, inactiveAdmin.SecurityVersion);
    }

    [Fact]
    public async Task TenantScopedLookupAndNormalizedUniqueness()
    {
        var a = await Provision("first");
        var b = await Provision("second");
        await Activate(a.Activation);
        await Activate(b.Activation);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => Accounts.GetAsync(a.TenantId, a.AccountId, b.AccountId, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Accounts.GetAsync(a.TenantId, b.AccountId, a.AccountId, default));
        await Accounts.CreateAsync(a.TenantId, a.AccountId, "worker", "Employee", [], default);
        await Accounts.CreateAsync(b.TenantId, b.AccountId, "WORKER", "Employee", [], default);
        await Assert.ThrowsAsync<AccountWriteConflictException>(() =>
            Accounts.CreateAsync(a.TenantId, a.AccountId, " WORKER ", "Duplicate", [], default));
    }

    [Fact]
    public async Task CredentialFailuresAreGenericAndThresholdIsEnforced()
    {
        var provisioned = await Provision();
        var password = NewPassword();
        Assert.Null(await Accounts.VerifyCredentialsAsync("garage", "operator", password, default));
        Assert.Null(await Accounts.VerifyCredentialsAsync("unknown", "operator", password, default));
        await Activate(provisioned.Activation, password);
        for (var i = 0; i < 5; i++)
            Assert.Null(await Accounts.VerifyCredentialsAsync("garage", "operator", NewPassword(), default));
        Assert.Null(await Accounts.VerifyCredentialsAsync("garage", "operator", password, default));
        Assert.Equal(5, store.Users.Single().FailedAttempts);
        clock.Now = clock.Now.AddMinutes(15);
        Assert.NotNull(await Accounts.VerifyCredentialsAsync(" garage ", " OPERATOR ", password, default));
        Assert.Equal(0, store.Users.Single().FailedAttempts);
        Assert.Equal(8, store.Audits.Count(audit => audit.EventCode == "credentials.rejected"));
    }

    [Fact]
    public async Task RecoveryInvalidatesOldCredentialAndEarlierChallenges()
    {
        var owner = await Provision();
        await Activate(owner.Activation);
        var employee = await Accounts.CreateAsync(owner.TenantId, owner.AccountId, "worker", "Employee", [], default);
        var previous = NewPassword();
        await Activate(employee.Activation, previous);
        var first = await Accounts.IssueChallengeAsync(owner.TenantId, owner.AccountId, employee.Account.Id, ChallengePurpose.Recovery, default);
        var second = await Accounts.IssueChallengeAsync(owner.TenantId, owner.AccountId, employee.Account.Id, ChallengePurpose.Recovery, default);
        var account = store.Users.Single(user => user.Id == employee.Account.Id);
        var version = account.SecurityVersion;
        var replacement = NewPassword();
        Assert.True(await Accounts.ConsumeChallengeAsync(second.Id, second.Secret, ChallengePurpose.Recovery, replacement, default));
        Assert.False(await Accounts.ConsumeChallengeAsync(first.Id, first.Secret, ChallengePurpose.Recovery, NewPassword(), default));
        Assert.Null(await Accounts.VerifyCredentialsAsync("garage", "worker", previous, default));
        Assert.Equal(version + 1, (await Accounts.VerifyCredentialsAsync("garage", "worker", replacement, default))?.SecurityVersion);
    }

    [Fact]
    public async Task ApprovedAdministratorReissueInvalidatesOriginalActivation()
    {
        var original = await Provision();
        var provisioning = new FirstAdministratorProvisioning(store, Accounts);
        var replacement = await provisioning.ReissueAdministratorChallengeAsync(
            original.TenantId, original.AccountId, Guid.NewGuid(), default);
        Assert.False(await Accounts.ConsumeChallengeAsync(original.Activation.Id, original.Activation.Secret,
            ChallengePurpose.Activation, NewPassword(), default));
        await Activate(replacement);
        Assert.Equal(AccountState.Active, store.Users.Single().State);
    }

    [Fact]
    public async Task StaleCredentialStageIdentityCannotChangePassword()
    {
        var (tenant, _, admin, activation) = await Provision();
        var password = NewPassword();
        await Activate(activation, password);
        var authentication = new EmployeeAuthentication(Accounts);
        var verified = await authentication.VerifyAsync("garage", "operator", password, default);
        Assert.NotNull(verified);
        await Accounts.SetRoleAsync(tenant, admin, admin, RoleCatalog.ServiceAdvisor, true, default);

        Assert.False(await authentication.ChangePasswordAsync(verified.Employee, password, NewPassword(), default));
        Assert.NotNull(await authentication.VerifyAsync("garage", "operator", password, default));
        Assert.DoesNotContain(store.Audits, audit => audit.EventCode == "employee.password.changed");
    }

    private Task<(Guid TenantId, Guid WorkshopId, Guid AccountId, AccountChallengeReceipt Activation)> Provision(
        string code = "garage", Guid? approval = null) =>
        new FirstAdministratorProvisioning(store, Accounts).ProvisionAsync(
            code, "Garage", "workshop", "Workshop", "operator", "Operator", approval ?? Guid.NewGuid(), default);

    private async Task Activate(AccountChallengeReceipt receipt, string? password = null) =>
        Assert.True(await Accounts.ConsumeChallengeAsync(receipt.Id, receipt.Secret, ChallengePurpose.Activation, password ?? NewPassword(), default));

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Blocklist : IPasswordBlocklist
    {
        public bool Blocked { get; set; }
        public Task<bool> ContainsAsync(string password, CancellationToken cancellationToken) => Task.FromResult(Blocked);
    }

    private sealed class Store : IAccountStore
    {
        private readonly SemaphoreSlim transaction = new(1);
        private readonly List<Tenant> tenants = [];
        private readonly List<AccountChallenge> challenges = [];
        public List<UserAccount> Users { get; } = [];
        public List<Workshop> Workshops { get; } = [];
        public List<SecurityAuditEvent> Audits { get; } = [];

        public async Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken ct)
        {
            await transaction.WaitAsync(ct);
            try { return await work(ct); }
            finally { transaction.Release(); }
        }

        public Task<Tenant?> FindTenantAsync(string code, CancellationToken ct) =>
            Task.FromResult(tenants.SingleOrDefault(tenant => tenant.Code == code));
        public Task<Tenant?> FindTenantAsync(Guid id, CancellationToken ct) =>
            Task.FromResult(tenants.SingleOrDefault(tenant => tenant.Id == id));
        public Task<UserAccount?> FindAccountAsync(Guid tenant, Guid id, CancellationToken ct) =>
            Task.FromResult(Users.SingleOrDefault(user => user.TenantId == tenant && user.Id == id));
        public Task<UserAccount?> FindAccountAsync(Guid tenant, string login, CancellationToken ct) =>
            Task.FromResult(Users.SingleOrDefault(user => user.TenantId == tenant && user.NormalizedLogin == login));
        public Task<int> CountActiveAdministratorsAsync(Guid tenant, CancellationToken ct) =>
            Task.FromResult(Users.Count(user => user.TenantId == tenant && user.State == AccountState.Active &&
                user.Roles.Any(role => role.RoleCode == RoleCatalog.Administrator)));
        public Task<AccountChallenge?> FindChallengeAsync(Guid id, CancellationToken ct) =>
            Task.FromResult(challenges.SingleOrDefault(challenge => challenge.Id == id));
        public Task LockTenantAsync(Guid tenantId, CancellationToken ct) => Task.CompletedTask;
        public void Add(Tenant tenant, Workshop workshop) { tenants.Add(tenant); Workshops.Add(workshop); }
        public void Add(UserAccount user)
        {
            if (Users.Any(existing => existing.TenantId == user.TenantId && existing.NormalizedLogin == user.NormalizedLogin))
                throw new AccountWriteConflictException();
            Users.Add(user);
        }
        public void Add(AccountChallenge challenge) => challenges.Add(challenge);
        public void Add(SecurityAuditEvent audit) => Audits.Add(audit);
    }
}
