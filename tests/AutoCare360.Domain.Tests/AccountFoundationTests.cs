using AutoCare360.Application.Users;
using AutoCare360.Domain.Users;
using AutoCare360.Infrastructure.Security;
using AutoCare360.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class AccountFoundationTests
{
    [Fact]
    public void EfTracksRemovedRoleAsDeletedWithoutOpeningSqlConnection()
    {
        var options = new DbContextOptionsBuilder<AutoCare360DbContext>()
            .UseSqlServer().Options;
        using var db = new AutoCare360DbContext(options);
        var account = new UserAccount(Guid.NewGuid(), "employee", "Employee");
        account.AssignRole(account.TenantId, RoleCatalog.ServiceAdvisor);
        var assignment = Assert.Single(account.Roles);
        db.Attach(account);
        account.RemoveRole(RoleCatalog.ServiceAdvisor);
        db.ChangeTracker.DetectChanges();
        Assert.Equal(EntityState.Deleted, db.Entry(assignment).State);
    }

    private static string Password() => Guid.NewGuid().ToString("N") + " with spaces ";

    [Fact]
    public void TenantAndWorkshopValidateAndNormalize()
    {
        var tenant = new Tenant(" gar-01 ", " Garage ");
        var workshop = new Workshop(tenant.Id, " bay-a ", " Main ");
        Assert.Equal("GAR-01", tenant.Code);
        Assert.Equal("BAY-A", workshop.Code);
        Assert.Equal(tenant.Id, workshop.TenantId);
        Assert.Throws<ArgumentException>(() => new Tenant(" ", "Garage"));
        Assert.Throws<ArgumentException>(() => new Workshop(Guid.Empty, "code", "name"));
        Assert.Throws<ArgumentException>(() => new Workshop(tenant.Id, new string('x', 65), "name"));
    }

    [Fact]
    public void RolesAreTenantScopedAndChangeSecurityVersion()
    {
        var tenant = Guid.NewGuid();
        var account = new UserAccount(tenant, " employee ", "Employee");
        Assert.Equal("EMPLOYEE", account.NormalizedLogin);
        account.AssignRole(tenant, RoleCatalog.Administrator);
        account.AssignRole(tenant, RoleCatalog.ServiceAdvisor);
        account.AssignRole(tenant, RoleCatalog.ServiceAdvisor);
        Assert.Equal(2, account.Roles.Count);
        Assert.Equal(2, account.SecurityVersion);
        Assert.Throws<InvalidOperationException>(() => account.AssignRole(Guid.NewGuid(), RoleCatalog.Administrator));
        Assert.Throws<ArgumentException>(() => account.AssignRole(tenant, "unknown"));
        account.RemoveRole(RoleCatalog.ServiceAdvisor);
        Assert.Single(account.Roles);
        Assert.Equal(3, account.SecurityVersion);
        Assert.True(RoleCatalog.Grants(RoleCatalog.ServiceAdvisor, "vehicles.write"));
        Assert.False(RoleCatalog.Grants(RoleCatalog.ServiceAdvisor, "vehicles.delete"));
        Assert.False(RoleCatalog.Grants("technician", "customers.read"));
        Assert.Equal(7, RoleCatalog.All.Count);
    }

    [Fact]
    public void FrameworkVerifiesPasswordsAndUpgradesSupportedHashes()
    {
        var account = new UserAccount(Guid.NewGuid(), "employee", "Employee");
        var password = Password();
        var adapter = new FrameworkAccountPasswords();
        var current = adapter.Hash(account, password);
        Assert.True(current != adapter.Hash(account, password), "Each hash must use a fresh salt.");
        Assert.Equal(PasswordCheck.Verified, adapter.Verify(account, current, password));
        Assert.Equal(PasswordCheck.Failed, adapter.Verify(account, current, password.Trim()));
        Assert.Equal(PasswordCheck.Failed, adapter.Verify(account, Convert.ToBase64String(new byte[] { 2 }), password));
        Assert.Equal(PasswordCheck.Failed, adapter.Verify(account, "invalid-format", password));
        var old = new PasswordHasher<UserAccount>(Microsoft.Extensions.Options.Options.Create(new PasswordHasherOptions
        {
            IterationCount = 10_000
        })).HashPassword(account, password);
        Assert.Equal(PasswordCheck.UpgradeRequired, adapter.Verify(account, old, password));
        account.Activate(old);
        var version = account.SecurityVersion;
        account.UpgradeHash(current);
        Assert.Equal(version, account.SecurityVersion);
        account.ChangeCredential(adapter.Hash(account, Password()));
        Assert.Equal(version + 1, account.SecurityVersion);
    }

    [Fact]
    public void ChallengeVerifierRejectsMalformedAndWrongValues()
    {
        var secrets = new ChallengeSecrets();
        var challenge = secrets.Create();
        Assert.True(secrets.Matches(challenge.Value, challenge.Verifier));
        Assert.False(secrets.Matches(secrets.Create().Value, challenge.Verifier));
        Assert.False(secrets.Matches(new string('!', 43), challenge.Verifier));
    }

    [Fact]
    public void ChallengeChecksScopePurposeExpiryAndReplay()
    {
        var account = new UserAccount(Guid.NewGuid(), "employee", "Employee");
        var now = DateTime.UtcNow;
        var challenge = new AccountChallenge(account, ChallengePurpose.Activation, new byte[32], now.AddMinutes(1));
        Assert.False(challenge.CanConsume(account, ChallengePurpose.Recovery, now));
        Assert.False(challenge.CanConsume(account, ChallengePurpose.Activation, now.AddMinutes(1)));
        Assert.False(challenge.CanConsume(new UserAccount(account.TenantId, "other", "Other"), ChallengePurpose.Activation, now));
        challenge.Consume(account, ChallengePurpose.Activation, now);
        Assert.False(challenge.CanConsume(account, ChallengePurpose.Activation, now));
    }

    [Fact]
    public void PendingAccountDeactivationPreservesActivation()
    {
        var account = new UserAccount(Guid.NewGuid(), "employee", "Employee");
        account.AssignRole(account.TenantId, RoleCatalog.ServiceAdvisor);
        var version = account.SecurityVersion;
        var now = DateTime.UtcNow;
        var challenge = new AccountChallenge(account, ChallengePurpose.Activation, new byte[32], now.AddMinutes(1));

        Assert.Throws<InvalidOperationException>(account.Deactivate);
        Assert.Equal(AccountState.PendingActivation, account.State);
        Assert.Equal(version, account.SecurityVersion);
        Assert.Null(account.PasswordHash);
        Assert.Throws<InvalidOperationException>(account.Reactivate);
        Assert.True(challenge.CanConsume(account, ChallengePurpose.Activation, now));
    }

    [Fact]
    public void FailureCounterIsBoundedAndExpires()
    {
        var account = new UserAccount(Guid.NewGuid(), "employee", "Employee");
        var now = DateTime.UtcNow;
        for (var i = 0; i < 8; i++) account.RecordFailure(now);
        Assert.Equal(5, account.FailedAttempts);
        Assert.True(account.IsLocked(now));
        account.RecordFailure(now.AddMinutes(15));
        Assert.Equal(1, account.FailedAttempts);
        Assert.False(account.IsLocked(now.AddMinutes(15)));
    }
}
