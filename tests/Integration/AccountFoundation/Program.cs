using System.Data.Common;
using AutoCare360.Application.Users;
using AutoCare360.Domain.Users;
using AutoCare360.Infrastructure.Persistence;
using AutoCare360.Infrastructure.Persistence.Repositories;
using AutoCare360.Infrastructure.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Options;

const string target = "AutoCare360_AC004B_Integration";
const string baseline = "20261011160852_AddTblUser";
const string foundation = "20261218182442_AddTenantEmployeeFoundation";
var phase = "configuration";
try
{
    Check(args is ["--create-fresh-and-rehearse-downgrade"], "explicit fresh-database and downgrade opt-in required");
    var configured = Environment.GetEnvironmentVariable("AC004B_VALIDATION_CONNECTION") ?? throw new InvalidOperationException();
    var settings = new SqlConnectionStringBuilder(configured);
    Check(settings.InitialCatalog == target && settings.IntegratedSecurity && settings.UserID == "" && settings.Password == "" && settings.AttachDBFilename == "" &&
        new[] { @".\SQLEXPRESS", @"localhost\SQLEXPRESS", Environment.MachineName + @"\SQLEXPRESS" }
            .Contains(settings.DataSource, StringComparer.OrdinalIgnoreCase), "exact local integrated-auth configuration");
    // Rebuild the connection from approved values so extra connection options cannot change its behavior.
    settings = new SqlConnectionStringBuilder
    {
        DataSource = settings.DataSource,
        InitialCatalog = target,
        IntegratedSecurity = true,
        Encrypt = true,
        TrustServerCertificate = settings.TrustServerCertificate
    };
    var guard = new SessionGuard(target);
    var factory = new Factory(settings.ConnectionString, guard);
    var real = new FrameworkAccountPasswords();
    var secrets = new ChallengeSecrets();
    var clock = new Clock();
    const string adminLogin = "synthetic-admin";
    var newPassword = () => Guid.NewGuid().ToString("N");
    AccountManagement Use(IAccountPasswords? passwords = null) =>
        new(new AccountStore(factory), passwords ?? real, new Blocklist(), secrets, clock);
    FirstAdministratorProvisioning Provisioner()
    {
        var store = new AccountStore(factory);
        return new(store, new AccountManagement(store, real, new Blocklist(), secrets, clock));
    }
    async Task<T> Read<T>(Func<AutoCare360DbContext, Task<T>> query)
    {
        await using var db = factory.CreateDbContext();
        return await query(db);
    }
    async Task<int> Count(string sql) => await Read(db => db.Database.SqlQueryRaw<int>(sql).SingleAsync());
    async Task Migrate(string migration)
    {
        await using var db = factory.CreateDbContext();
        await db.Database.OpenConnectionAsync();
        guard.Verify(db.Database.GetDbConnection());
        await db.GetService<IMigrator>().MigrateAsync(migration);
    }
    async Task<(Guid TenantId, Guid WorkshopId, Guid AccountId, AccountChallengeReceipt Activation)> Provision(string code, Guid? approval = null) =>
        await Provisioner().ProvisionAsync(code, "Synthetic Business", "workshop", "Synthetic Workshop", adminLogin,
            "Synthetic Admin", approval ?? Guid.NewGuid(), default);
    async Task Activate(AccountChallengeReceipt receipt, string pass) =>
        Check(await Use().ConsumeChallengeAsync(receipt.Id, receipt.Secret, ChallengePurpose.Activation, pass, default), "activation succeeds");
    async Task<UserAccount> Account(Guid id) =>
        await Read(db => db.Users.AsNoTracking().Include(x => x.Roles).SingleAsync(x => x.Id == id));

    phase = "creation and baseline migrations";
    var masterSettings = new SqlConnectionStringBuilder(settings.ConnectionString) { InitialCatalog = "master" };
    await using (var master = new SqlConnection(masterSettings.ConnectionString))
    {
        await master.OpenAsync();
        new SessionGuard("master").Verify(master);
        await using var check = master.CreateCommand();
        check.CommandText = "SELECT COUNT(*) FROM sys.databases WHERE name = @name";
        check.Parameters.AddWithValue("@name", target);
        Check((int)(await check.ExecuteScalarAsync())! == 0, "database must not already exist");
        // CREATE DATABASE itself fails if another process creates this name first.
        await using var create = master.CreateCommand();
        create.CommandText = "CREATE DATABASE [AutoCare360_AC004B_Integration]";
        await create.ExecuteNonQueryAsync();
    }

    await Migrate(baseline);
    Check((await Read(db => db.Database.GetAppliedMigrationsAsync())).SequenceEqual(
        new[] { "20261006163242_InitialCreate", baseline }), "exact baseline migration history");

    phase = "legacy fixtures and upgrade";
    var legacy = Guid.NewGuid();
    var customer = Guid.NewGuid();
    var vehicle = Guid.NewGuid();
    var legacyHash = real.Hash(new UserAccount(Guid.NewGuid(), "legacy", "Synthetic Legacy"), newPassword());
    await Read(db => db.Database.ExecuteSqlInterpolatedAsync($"""
        INSERT dbo.tblUser (Id,UserLogin,PasswordHash,TenantId,DisplayName,Role,IsActive,CreatedAtUtc)
        VALUES ({legacy},N'legacy',{legacyHash},N'UNMAPPED',N'Synthetic Legacy',N'Administrator',1,SYSUTCDATETIME());
        INSERT dbo.Customers (Id,FirstName,LastName,Email,PhoneNumber,CreatedAtUtc)
        VALUES ({customer},N'Synthetic',N'Customer',N'legacy@example.test',N'555-0101',SYSUTCDATETIME());
        INSERT dbo.Vehicles (Id,CustomerId,RegistrationNumber,Make,Model,Year,CreatedAtUtc)
        VALUES ({vehicle},{customer},N'AC004B-LEGACY',N'Synthetic',N'Car',2024,SYSUTCDATETIME());
        """));

    async Task<string[]> LegacyFingerprints() => await Read(db => db.Database.SqlQueryRaw<string>("""
        SELECT CONVERT(varchar(64),HASHBYTES('SHA2_256',(SELECT * FROM dbo.tblUser ORDER BY Id FOR JSON PATH, INCLUDE_NULL_VALUES)),2) AS [Value]
        UNION ALL SELECT CONVERT(varchar(64),HASHBYTES('SHA2_256',(SELECT * FROM dbo.Customers ORDER BY Id FOR JSON PATH, INCLUDE_NULL_VALUES)),2)
        UNION ALL SELECT CONVERT(varchar(64),HASHBYTES('SHA2_256',(SELECT * FROM dbo.Vehicles ORDER BY Id FOR JSON PATH, INCLUDE_NULL_VALUES)),2)
        """).ToArrayAsync());
    var fingerprints = await LegacyFingerprints();
    var tableNames = "'Tenants','Workshops','EmployeeAccounts','EmployeeRoles','EmployeeRoleAssignments','EmployeeAccountChallenges','SecurityAuditEvents'";
    await Migrate(foundation);
    async Task VerifySchema()
    {
        Check(await Count($"SELECT COUNT(*) AS [Value] FROM sys.tables WHERE name IN ({tableNames})") == 7, "seven foundation tables");
        Check(await Count($"SELECT COUNT(*) AS [Value] FROM sys.indexes WHERE object_id IN (SELECT object_id FROM sys.tables WHERE name IN ({tableNames}))") == 16, "all foundation indexes");
        Check(await Count($"SELECT COUNT(*) AS [Value] FROM sys.foreign_keys WHERE is_disabled = 0 AND is_not_trusted = 0 AND parent_object_id IN (SELECT object_id FROM sys.tables WHERE name IN ({tableNames}))") == 5, "five enabled and trusted foreign keys");
        var roles = await Read(db => db.Set<Role>().Select(x => x.Code).ToListAsync());
        Check(roles.Order().SequenceEqual(RoleCatalog.All.Select(x => x.Code).Order()) && roles.Count == 7, "seven catalog roles");
        Check((await LegacyFingerprints()).SequenceEqual(fingerprints), "all legacy fields preserved");
        Check(await Read(db => Task.FromResult(!db.Database.HasPendingModelChanges())), "EF model is current");
    }
    await VerifySchema();
    Console.WriteLine("Baseline, legacy preservation, upgrade, and schema checks passed.");

    phase = "tenant, account and roles";
    var a = await Provision(" Alpha ");
    var b = await Provision("Beta");
    Check((await Account(a.AccountId)).State == AccountState.PendingActivation, "pending admin");
    Check(await Read(db => db.Set<Workshop>().CountAsync(x => x.TenantId == a.TenantId)) == 1, "one initial workshop");
    Check((await Account(b.AccountId)).NormalizedLogin == (await Account(a.AccountId)).NormalizedLogin, "same login across tenants");
    await Rejected<InvalidOperationException>(() => Provision(" ALPHA "), "duplicate normalized tenant");
    var aPassword = newPassword();
    await Activate(a.Activation, aPassword);
    await Activate(b.Activation, newPassword());
    var worker = await Use().CreateAsync(a.TenantId, a.AccountId, " Worker ", "Synthetic Worker",
        [RoleCatalog.WorkshopManager, RoleCatalog.ServiceAdvisor, RoleCatalog.ServiceAdvisor], default);
    Check((await Account(worker.Account.Id)).Roles.Count == 2, "multiple roles and idempotent duplicate assignment");
    await Rejected<AccountWriteConflictException>(() => Use().CreateAsync(a.TenantId, a.AccountId, "wOrKeR", "Duplicate", [], default), "same-tenant normalized login");
    await Rejected<ArgumentException>(() => Use().SetRoleAsync(a.TenantId, a.AccountId, worker.Account.Id, "unknown", true, default), "unknown role rejected");
    await Rejected<KeyNotFoundException>(() => Use().GetAsync(a.TenantId, a.AccountId, b.AccountId, default), "foreign target hidden");
    await Rejected<UnauthorizedAccessException>(() => Use().GetAsync(a.TenantId, b.AccountId, worker.Account.Id, default), "foreign actor rejected");
    async Task Assignment(Guid tenant, Guid employee, string role) => await Read(db =>
        db.Database.ExecuteSqlInterpolatedAsync($"INSERT dbo.EmployeeRoleAssignments (TenantId,UserId,RoleCode) VALUES ({tenant},{employee},{role})"));
    await SqlRejected(() => Assignment(a.TenantId, worker.Account.Id, RoleCatalog.ServiceAdvisor), 2627);
    await SqlRejected(() => Assignment(b.TenantId, worker.Account.Id, RoleCatalog.Administrator), 547);
    await SqlRejected(() => Assignment(a.TenantId, worker.Account.Id, "unknown"), 547);
    await SqlRejected(() => Read(db => db.Database.ExecuteSqlInterpolatedAsync($"""
        INSERT dbo.EmployeeAccountChallenges (Id,TenantId,UserId,SecurityVersion,Purpose,Verifier,ExpiresAtUtc,CreatedAtUtc)
        VALUES ({Guid.NewGuid()},{b.TenantId},{worker.Account.Id},0,0,0x00,SYSUTCDATETIME(),SYSUTCDATETIME())
        """)), 547);
    var workerPassword = newPassword();
    Check(await Use().VerifyCredentialsAsync("alpha", "worker", workerPassword, default) is null, "pending credentials reject");
    Check(!await Use().ConsumeChallengeAsync(worker.Activation.Id, newPassword(), ChallengePurpose.Activation, workerPassword, default), "invalid challenge");
    clock.Utc = clock.Utc.AddMinutes(31);
    Check(!await Use().ConsumeChallengeAsync(worker.Activation.Id, worker.Activation.Secret, ChallengePurpose.Activation, workerPassword, default), "expired challenge");
    var refreshed = await Use().IssueChallengeAsync(a.TenantId, a.AccountId, worker.Account.Id, ChallengePurpose.Activation, default);
    await Activate(refreshed, workerPassword);
    Check(!await Use().ConsumeChallengeAsync(refreshed.Id, refreshed.Secret, ChallengePurpose.Activation, workerPassword, default), "used challenge rejects");
    var initialVersion = (await Account(worker.Account.Id)).SecurityVersion;
    var next = newPassword();
    Check(await Use().ChangePasswordAsync(a.TenantId, worker.Account.Id, workerPassword, next, default), "password change");
    Check((await Account(worker.Account.Id)).SecurityVersion == initialVersion + 1, "password change increments version");
    await Use().SetRoleAsync(a.TenantId, a.AccountId, worker.Account.Id, RoleCatalog.WorkshopManager, false, default);
    var afterRole = await Account(worker.Account.Id);
    Check(afterRole.SecurityVersion == initialVersion + 2 && afterRole.Roles.Count == 1, "role removal persisted and version advanced");
    await Use().SetActiveAsync(a.TenantId, a.AccountId, worker.Account.Id, false, default);
    Check((await Account(worker.Account.Id)).SecurityVersion == initialVersion + 3 &&
        await Use().VerifyCredentialsAsync("alpha", "worker", next, default) is null, "inactive rejected and version advanced");
    await Use().SetActiveAsync(a.TenantId, a.AccountId, worker.Account.Id, true, default);
    Console.WriteLine("Tenant, account, role constraints, lifecycle, and version checks passed.");

    phase = "coordinated provisioning and rollback";
    var approval = Guid.NewGuid();
    int[] Counts() => new[] { "Tenants","Workshops","EmployeeAccounts","EmployeeRoleAssignments","EmployeeAccountChallenges","SecurityAuditEvents" }
        .Select(t => Count($"SELECT COUNT(*) AS [Value] FROM dbo.[{t}]").GetAwaiter().GetResult()).ToArray();
    var before = Counts();
    var race = await Pair(async () => await Outcome(() => Provision("Race", approval)),
                          async () => await Outcome(() => Provision(" race ", approval)));
    Check(race.Count(x => x) == 1, "one concurrent provisioning winner");
    Check(Counts().Zip(before).Select(x => x.First - x.Second).SequenceEqual(new[]{1,1,1,1,1,2}), "single complete committed graph");
    before = Counts();
    await Rejected<AccountWriteConflictException>(() => Provision("Rollback Distinct", approval), "approval replay fails inside SaveChanges");
    Check(Counts().SequenceEqual(before), "failed provisioning rolled back all six record sets");

    phase = "activation concurrency";
    var challengeRace = await Use().CreateAsync(a.TenantId, a.AccountId, "paralleluser", "Synthetic Parallel", [], default);
    var parallelPassword = newPassword();
    var activations = await Pair(
        () => Use().ConsumeChallengeAsync(challengeRace.Activation.Id, challengeRace.Activation.Secret, ChallengePurpose.Activation, parallelPassword, default),
        () => Use().ConsumeChallengeAsync(challengeRace.Activation.Id, challengeRace.Activation.Secret, ChallengePurpose.Activation, parallelPassword, default));
    Check(activations.Count(x => x) == 1, "one activation winner");
    Check((await Account(challengeRace.Account.Id)).State == AccountState.Active &&
        await Read(db => db.Set<AccountChallenge>().CountAsync(x => x.Id == challengeRace.Activation.Id && x.ConsumedAtUtc != null)) == 1,
        "activation state and one consumed challenge");

    phase = "hash upgrade and concurrent reset";
    var oldHasher = new PasswordHasher<UserAccount>(Options.Create(new PasswordHasherOptions { IterationCount = 10_000 }));
    async Task SeedOld(string password)
    {
        await using var db = factory.CreateDbContext();
        var user = await db.Users.SingleAsync(x => x.Id == worker.Account.Id);
        user.UpgradeHash(oldHasher.HashPassword(user, password));
        await db.SaveChangesAsync();
    }
    await SeedOld(next);
    var versionBeforeUpgrade = (await Account(worker.Account.Id)).SecurityVersion;
    Check(await Use().VerifyCredentialsAsync("alpha", "worker", next, default) is not null, "supported legacy hash verifies");
    var upgraded = await Account(worker.Account.Id);
    Check(upgraded.SecurityVersion == versionBeforeUpgrade &&
        real.Verify(upgraded, upgraded.PasswordHash!, next) == PasswordCheck.Verified, "rehash persisted without changing version");
    await SeedOld(next);
    var recovery = await Use().IssueChallengeAsync(a.TenantId, a.AccountId, worker.Account.Id, ChallengePurpose.Recovery, default);
    var versionBeforeReset = (await Account(worker.Account.Id)).SecurityVersion;
    using (var gate = new PasswordGate(real, PasswordCheck.UpgradeRequired, 1))
    {
        var upgrading = Task.Run(() => Use(gate).VerifyCredentialsAsync("alpha", "worker", next, default));
        try
        {
            await gate.Arrived.Task.WaitAsync(TimeSpan.FromSeconds(20));
            workerPassword = newPassword();
            Check(await Use().ConsumeChallengeAsync(recovery.Id, recovery.Secret, ChallengePurpose.Recovery, workerPassword, default), "reset commits while old verifier waits");
        }
        finally { gate.Release.Set(); }
        Check(await upgrading is null, "stale rehash cannot overwrite reset");
    }
    Check((await Account(worker.Account.Id)).SecurityVersion == versionBeforeReset + 1 &&
        await Use().VerifyCredentialsAsync("alpha", "worker", workerPassword, default) is not null,
        "new credential and version persisted");

    phase = "credential counter concurrency";
    using (var gate = new PasswordGate(real, PasswordCheck.Failed, 2))
    {
        var one = Task.Run(() => Use(gate).VerifyCredentialsAsync("alpha", "worker", newPassword(), default));
        var two = Task.Run(() => Use(gate).VerifyCredentialsAsync("alpha", "worker", newPassword(), default));
        try { await gate.Arrived.Task.WaitAsync(TimeSpan.FromSeconds(20)); }
        finally { gate.Release.Set(); }
        Check(await one is null && await two is null, "concurrent failures generic");
    }
    Check((await Account(worker.Account.Id)).FailedAttempts == 2, "no lost failed-attempt increments");
    for (var i = 0; i < 3; i++) await Use().VerifyCredentialsAsync("alpha", "worker", newPassword(), default);
    Check((await Account(worker.Account.Id)).FailedAttempts == 5 &&
        await Use().VerifyCredentialsAsync("alpha", "worker", workerPassword, default) is null, "locked rejects correct password");
    clock.Utc = clock.Utc.AddMinutes(15);
    Check(await Use().VerifyCredentialsAsync("alpha", "worker", workerPassword, default) is not null &&
        (await Account(worker.Account.Id)).FailedAttempts == 0, "lockout expiry and counter reset");

    phase = "last administrator concurrency";
    var second = await Use().CreateAsync(a.TenantId, a.AccountId, "secondadmin", "Synthetic Second Admin", [RoleCatalog.Administrator], default);
    await Activate(second.Activation, newPassword());
    var adminRace = await Pair(
        () => Outcome(() => Use().SetActiveAsync(a.TenantId, a.AccountId, a.AccountId, false, default)),
        () => Outcome(() => Use().SetRoleAsync(a.TenantId, second.Account.Id, second.Account.Id, RoleCatalog.Administrator, false, default)));
    Check(adminRace.Count(x => x) == 1 &&
        await Read(db => db.Users.CountAsync(x => x.TenantId == a.TenantId && x.State == AccountState.Active &&
            x.Roles.Any(role => role.RoleCode == RoleCatalog.Administrator))) == 1, "one active admin survives concurrent removal");
    Console.WriteLine("Provisioning, atomic rollback, activation, reset versus rehash, counters, and last-admin races passed.");

    phase = "disposable downgrade and reapply";
    await Migrate(baseline);
    Check(await Count($"SELECT COUNT(*) AS [Value] FROM sys.tables WHERE name IN ({tableNames})") == 0, "downgrade removes all seven tables");
    Check((await LegacyFingerprints()).SequenceEqual(fingerprints), "downgrade preserves legacy fixtures");
    await Migrate(foundation);
    await VerifySchema();
    Check(await Count("SELECT COUNT(*) AS [Value] FROM dbo.EmployeeAccounts") == 0, "downgrade removes new account data");
    await Provision("Inspection Synthetic");
    Check((await Read(db => db.Database.GetAppliedMigrationsAsync())).Last() == foundation &&
        await Count("SELECT COUNT(*) AS [Value] FROM dbo.EmployeeAccounts") == 1, "final migration and inspection fixture");
    Console.WriteLine("Downgrade and reapply passed. Database retained at " + foundation + ".");
}
catch (Exception ex)
{
    Console.Error.WriteLine($"FAILED phase: {phase}; exception: {ex.GetType().Name}; " +
        (ex is ValidationFailure failure ? failure.Message : ""));
    return 1;
}
return 0;

static void Check(bool passed, string description)
{
    if (!passed) throw new ValidationFailure(description);
}
static async Task Rejected<T>(Func<Task> act, string description) where T : Exception
{
    try { await act(); } catch (T) { return; }
    throw new ValidationFailure(description);
}
static async Task SqlRejected(Func<Task> act, int number)
{
    try { await act(); }
    catch (SqlException ex) when (ex.Number == number) { return; }
    throw new ValidationFailure($"Expected SQL error {number}");
}
static async Task<bool> Outcome(Func<Task> act)
{
    try { await act(); return true; }
    catch (AccountWriteConflictException) { return false; }
    catch (InvalidOperationException ex) when (ex.Message is "Tenant already exists." or "The tenant must retain an active administrator.") { return false; }
}
static async Task<T[]> Pair<T>(Func<Task<T>> a, Func<Task<T>> b)
{
    using var barrier = new Barrier(2);
    Task<T> Start(Func<Task<T>> action) => Task.Run(() =>
    {
        if (!barrier.SignalAndWait(TimeSpan.FromSeconds(15))) throw new TimeoutException();
        return action();
    });
    return await Task.WhenAll(Start(a), Start(b));
}

sealed class ValidationFailure(string message) : Exception(message);
sealed class Clock : TimeProvider
{
    public DateTimeOffset Utc { get; set; } = DateTimeOffset.UtcNow;
    public override DateTimeOffset GetUtcNow() => Utc;
}
sealed class Blocklist : IPasswordBlocklist
{
    public Task<bool> ContainsAsync(string password, CancellationToken ct) => Task.FromResult(false);
}
sealed class SessionGuard(string database) : DbConnectionInterceptor
{
    public void Verify(DbConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT CONCAT(CONVERT(nvarchar(128),SERVERPROPERTY('MachineName')),'|',CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName')),'|',DB_NAME())";
        if (command.ExecuteScalar() is not string actual ||
            !actual.Equals($"{Environment.MachineName}|SQLEXPRESS|{database}", StringComparison.OrdinalIgnoreCase) ||
            connection.Database != database) throw new ValidationFailure("Live SQL session target mismatch");
    }
    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData) => Verify(connection);
    public override Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken ct = default)
    { Verify(connection); return Task.CompletedTask; }
}
sealed class Factory(string connection, SessionGuard guard) : IDbContextFactory<AutoCare360DbContext>
{
    public AutoCare360DbContext CreateDbContext() => new(
        new DbContextOptionsBuilder<AutoCare360DbContext>().UseSqlServer(connection).AddInterceptors(guard).Options);
}
sealed class PasswordGate(IAccountPasswords backend, PasswordCheck expected, int participants) : IAccountPasswords, IDisposable
{
    private int count;
    public TaskCompletionSource Arrived { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public ManualResetEventSlim Release { get; } = new(false);
    public string Hash(UserAccount account, string password) => backend.Hash(account, password);
    public PasswordCheck Verify(UserAccount account, string hash, string password)
    {
        var result = backend.Verify(account, hash, password);
        if (result == expected)
        {
            var position = Interlocked.Increment(ref count);
            if (position == participants) Arrived.TrySetResult();
            if (position <= participants && !Release.Wait(TimeSpan.FromSeconds(30))) throw new TimeoutException();
        }
        return result;
    }
    public void VerifyDummy(string password) => backend.VerifyDummy(password);
    public void Dispose() => Release.Dispose();
}
