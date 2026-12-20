using System.Data.Common;
using System.Diagnostics;
using System.Security.Cryptography;
using AutoCare360.Domain.Users;
using AutoCare360.Infrastructure.Persistence;
using AutoCare360.Infrastructure.Security;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

try
{
    Require(args is ["--create-fresh"] or ["--security-validation"] or ["--security-demo"] or ["--security-followup"], "explicit isolated mode required");
    var security = args[0] != "--create-fresh";
    var demo = args[0] == "--security-demo";
    var followup = args[0] == "--security-followup";
    var catalog = followup ? $"AutoCare360_AC004F_Followup_{Guid.NewGuid():N}" :
        security ? "AutoCare360_AC004F_Integration" : "AutoCare360_AC004E_Integration";
    var config = new SqlConnectionStringBuilder { DataSource = @".\SQLEXPRESS", IntegratedSecurity = true,
        InitialCatalog = "master", Encrypt = true, TrustServerCertificate = true };
    await using (var master = new SqlConnection(config.ConnectionString))
    {
        await master.OpenAsync();
        await AngularGuard.VerifyAsync(master, "master");
        await using var cmd = master.CreateCommand();
        cmd.CommandText = "SELECT DB_ID(@catalog)";
        cmd.Parameters.AddWithValue("@catalog", catalog);
        Require(await cmd.ExecuteScalarAsync() is DBNull, "approved catalog already exists");
        // The catalog is either a fixed isolated name or a fixed prefix plus a generated GUID.
        cmd.CommandText = $"CREATE DATABASE [{catalog}]";
        await cmd.ExecuteNonQueryAsync();
    }
    config.InitialCatalog = catalog;
    var options = new DbContextOptionsBuilder<AutoCare360DbContext>().UseSqlServer(config.ConnectionString)
        .AddInterceptors(new AngularGuard(catalog)).Options;
    await using var db = new AutoCare360DbContext(options);
    await db.Database.OpenConnectionAsync();
    await AngularGuard.VerifyAsync(db.Database.GetDbConnection(), catalog);
    await db.GetService<IMigrator>().MigrateAsync();
    var north = new Tenant("NORTH", "Synthetic North");
    var south = new Tenant("SOUTH", "Synthetic South");
    var hasher = new FrameworkAccountPasswords();
    var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
    var replacement = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
    db.AddRange(north, south, Account(north, "admin", RoleCatalog.Administrator),
        Account(north, "advisor", RoleCatalog.ServiceAdvisor), Account(south, "tech", "technician"),
        Account(south, "admin", RoleCatalog.Administrator));
    await db.SaveChangesAsync();
    if (security)
    {
        var trusted = await db.Database.SqlQueryRaw<int>("""
            SELECT COUNT(*) AS [Value] FROM sys.foreign_keys
            WHERE name IN ('FK_Vehicles_Customers_TenantId_CustomerId','FK_EmployeeSessions_EmployeeAccounts_TenantId_EmployeeId')
                AND is_disabled=0 AND is_not_trusted=0
            """).SingleAsync();
        Require(trusted == 2, "expected trusted tenant-consistent SQL relationships");
    }
    Console.WriteLine("Verified fresh isolated catalog, applied migrations and created four synthetic employee accounts.");

    await using var certificate = new TestCertificate();
    var root = Directory.CreateTempSubdirectory("ac004e-validation-").FullName;
    await using var host = new ApiHost(root, certificate, 55643, "Test", true,
        database: catalog, serveAngular: true);
    await host.Start();
    Require(await host.ListensOnLoopbackOnly(), "test host must bind to loopback");
    await using (var sessionCheck = db.Database.GetDbConnection().CreateCommand())
    {
        sessionCheck.CommandText = "SELECT COUNT(*) FROM sys.dm_exec_sessions WHERE database_id=DB_ID() AND host_process_id=@pid";
        var pid = sessionCheck.CreateParameter(); pid.ParameterName = "@pid"; pid.Value = host.ProcessId;
        sessionCheck.Parameters.Add(pid);
        Require((int)(await sessionCheck.ExecuteScalarAsync())! > 0, "live API SQL session not verified");
    }
    var start = new ProcessStartInfo("node")
    {
        WorkingDirectory = Path.GetFullPath("src/AutoCare360.Web"),
        UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
    };
    start.ArgumentList.Add(Path.GetFullPath("tests/Integration/AngularAuth/browser.mjs"));
    if (security) start.Environment["AC004F_VALIDATE"] = "true";
    if (demo) start.Environment["AC004F_DEMO"] = "true";
    if (followup) start.Environment["AC004F_FOLLOWUP"] = "true";
    start.Environment["AC004E_SYNTHETIC_PASSWORD"] = password;
    start.Environment["AC004E_SYNTHETIC_REPLACEMENT"] = replacement;
    using var browser = Process.Start(start) ?? throw new CheckFailure("browser runner did not start");
    var summary = browser.StandardOutput.ReadToEndAsync();
    var violations = browser.StandardError.ReadToEndAsync();
    await browser.WaitForExitAsync();
    Console.Write(await summary);
    Console.Error.Write(await violations);
    Require(browser.ExitCode == 0, "browser validation failed");
    Require(!db.Database.HasPendingModelChanges(), "unexpected migration state");
    if (security && !demo)
    {
        Require(await db.Set<EmployeeSession>().AnyAsync(session => session.RevokedAtUtc != null),
            "no persisted session revocation");
        var events = await db.Set<SecurityAuditEvent>().Select(audit => audit.EventCode).Distinct().ToListAsync();
        Require(new[] { "session.created", "session.revoked", "credentials.rejected", "employee.password.changed" }
            .All(events.Contains), "expected restricted audit events were not persisted");
        Require(!await db.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS [Value] FROM dbo.Customers WHERE Email = 'rejected@example.test'").AnyAsync(count => count != 0),
            "rejected antiforgery request created a customer");
        Console.WriteLine("Verified persisted revocation and restricted audit event codes.");
    }
    if (followup)
    {
        var checks = await db.Database.SqlQueryRaw<int>("""
            SELECT (CASE WHEN EXISTS (SELECT 1 FROM dbo.Customers WHERE Email IN
                ('mismatch-rejected@example.test','stale-rejected@example.test','revoked-rejected@example.test')) THEN 1 ELSE 0 END)
              + (CASE WHEN (SELECT COUNT(*) FROM dbo.Customers WHERE Email='followup-north@example.test'
                  AND FirstName='Followup' AND LastName='Fresh' AND PhoneNumber='555-0118') <> 1 THEN 1 ELSE 0 END)
              + (CASE WHEN (SELECT COUNT(*) FROM dbo.Vehicles WHERE RegistrationNumber='F-NORTH' AND Make='Synthetic') <> 1 THEN 1 ELSE 0 END)
              + (CASE WHEN (SELECT COUNT(*) FROM dbo.Customers WHERE Email='followup-south@example.test'
                  AND FirstName='Fresh' AND LastName='South') <> 1 THEN 1 ELSE 0 END) AS [Value]
            """).SingleAsync();
        Require(checks == 0, "follow-up persisted data did not match the accepted mutations");
        Console.WriteLine("SQL confirmed rejected inserts were absent and only the expected fresh mutations persisted.");
    }
    Console.WriteLine($"Retained {catalog} with {(await db.Database.GetAppliedMigrationsAsync()).Count()} applied migrations.");
    return 0;

    UserAccount Account(Tenant tenant, string login, string role)
    {
        var account = new UserAccount(tenant.Id, login, "Synthetic " + tenant.Code + " " + login);
        account.AssignRole(tenant.Id, role);
        account.Activate(hasher.Hash(account, password));
        return account;
    }
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex is CheckFailure ? ex.Message : "Isolated validation failed: " + ex.GetType().Name);
    return 1;
}

static void Require(bool condition, string message)
{
    if (!condition) throw new CheckFailure(message);
}

sealed class CheckFailure(string message) : Exception(message);

sealed class AngularGuard(string expectedCatalog) : DbConnectionInterceptor
{
    internal static async Task VerifyAsync(DbConnection db, string catalog, CancellationToken ct = default)
    {
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT CONCAT(CONVERT(nvarchar(128),SERVERPROPERTY('MachineName')),'|',CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName')),'|',DB_NAME())";
        if (await command.ExecuteScalarAsync(ct) is not string actual || db.Database != catalog ||
            !actual.Equals($"{Environment.MachineName}|SQLEXPRESS|{catalog}", StringComparison.OrdinalIgnoreCase))
            throw new CheckFailure("Unexpected live SQL target.");
    }
    public override Task ConnectionOpenedAsync(DbConnection db, ConnectionEndEventData data, CancellationToken ct = default) =>
        VerifyAsync(db, expectedCatalog, ct);
    public override void ConnectionOpened(DbConnection db, ConnectionEndEventData data) =>
        VerifyAsync(db, expectedCatalog).GetAwaiter().GetResult();
}
