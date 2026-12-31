using AutoCare360.Application.Users;
using AutoCare360.Domain.Users;
using AutoCare360.Infrastructure.Persistence;
using AutoCare360.Infrastructure.Persistence.Repositories;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.PlatformDemoValidation;

// Fresh synthetic SQL catalog only. No real account or platform assignment.
internal static class EmployeeActorChecks
{
    internal static async Task RunAsync(DbContextOptions<AutoCare360DbContext> options, Factory factory, SyntheticFixtures fixtures)
    {
        var store = new AccountStore(factory);
        Program.Stage("synthetic first administrator actor");
        var management = new AccountManagement(store, new Passwords(), new Blocklist(), new Secrets(), TimeProvider.System);
        var bootstrap = new FirstAdministratorProvisioning(store, management);
        var created = await bootstrap.ProvisionAsync("SYNTH-BOOTSTRAP", "Synthetic Bootstrap", "SYNTH-WORKSHOP",
            "Synthetic Workshop", "synthetic-first-admin", "Synthetic First Admin", Guid.NewGuid(), default);
        await CheckActor(options, created.TenantId, created.AccountId);

        // Activate only the synthetic fixture so the actual employee management
        // service can exercise its authorization and account-creation path.
        await using (var db = factory.CreateDbContext())
        {
            var admin = await db.Users.SingleAsync(x => x.Id == created.AccountId && x.TenantId == created.TenantId);
            admin.Activate("synthetic-placeholder-hash");
            await db.SaveChangesAsync();
        }
        var employee = await management.CreateAsync(created.TenantId, created.AccountId, "synthetic-managed-user",
            "Synthetic Managed User", [], default);
        await CheckActor(options, created.TenantId, employee.Account.Id);
        Program.Check((await management.GetAsync(created.TenantId, created.AccountId, employee.Account.Id, default)).Id == employee.Account.Id,
            "employee management remains usable");

        Program.Stage("synthetic employee actor rollback");
        var rolledBack = new UserAccount(fixtures.North.Id, "synthetic-rollback-user", "Synthetic Rollback User");
        await using (var db = factory.CreateDbContext())
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            db.Add(rolledBack);
            await db.SaveChangesAsync();
            await transaction.RollbackAsync();
        }
        await using (var db = factory.CreateDbContext())
            Program.Check(!await db.Users.AnyAsync(x => x.Id == rolledBack.Id), "employee insertion rolled back");
        await using (var db = Scoped(options, fixtures.North.Id))
            Program.Check(!await db.Set<GarageActorRecord>().AnyAsync(x => x.Id == rolledBack.Id), "employee actor rolled back");

        // This is the same exclusive lock used during reconciliation. An
        // independent employee insert must wait instead of slipping past it.
        Program.Stage("synthetic employee reconciliation lock");
        await using (var blocker = factory.CreateDbContext())
        await using (var transaction = await blocker.Database.BeginTransactionAsync())
        {
            await blocker.Database.ExecuteSqlRawAsync("DECLARE @n bigint; SELECT @n = COUNT_BIG(*) FROM [dbo].[EmployeeAccounts] WITH (TABLOCKX, HOLDLOCK)");
            var blocked = false;
            await using (var competitor = factory.CreateDbContext())
            {
                await competitor.Database.OpenConnectionAsync();
                await competitor.Database.ExecuteSqlRawAsync("SET LOCK_TIMEOUT 500");
                competitor.Users.Add(new UserAccount(fixtures.South.Id, "synthetic-lock-user", "Synthetic Lock User"));
                try { await competitor.SaveChangesAsync(); }
                catch (Exception ex) when (IsLockTimeout(ex)) { blocked = true; }
                finally { await competitor.Database.ExecuteSqlRawAsync("SET LOCK_TIMEOUT -1"); }
            }
            Program.Check(blocked, "reconciliation lock blocks concurrent employee creation");
            await transaction.RollbackAsync();
        }
    }

    private static async Task CheckActor(DbContextOptions<AutoCare360DbContext> options, Guid tenant, Guid employee)
    {
        await using var db = Scoped(options, tenant);
        var actor = await db.Set<GarageActorRecord>().AsNoTracking().SingleAsync(x => x.Id == employee);
        Program.Check(actor.Kind == 1 && actor.EmployeeId == employee && actor.PlatformAssignmentId is null,
            "employee actor atomic attribution");
    }

    private static AutoCare360DbContext Scoped(DbContextOptions<AutoCare360DbContext> options, Guid tenant) => new(options, new TenantScope(tenant));
    private static bool IsLockTimeout(Exception error)
    {
        for (Exception? current = error; current is not null; current = current.InnerException)
            if (current is SqlException { Number: 1222 }) return true;
        return false;
    }
    private sealed class Passwords : IAccountPasswords
    {
        public string Hash(UserAccount account, string password) => throw new NotSupportedException();
        public PasswordCheck Verify(UserAccount account, string hash, string password) => throw new NotSupportedException();
        public void VerifyDummy(string password) => throw new NotSupportedException();
    }
    private sealed class Blocklist : IPasswordBlocklist
    {
        public Task<bool> ContainsAsync(string password, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
    private sealed class Secrets : IChallengeSecrets
    {
        public ChallengeSecret Create() => new("synthetic-not-a-credential", new byte[32]);
        public bool Matches(string secret, byte[] verifier) => throw new NotSupportedException();
    }
}
