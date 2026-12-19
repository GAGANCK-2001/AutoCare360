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
    Require(args is ["--create-fresh"], "explicit fresh-database flag required");
    var config = new SqlConnectionStringBuilder { DataSource = @".\SQLEXPRESS", IntegratedSecurity = true,
        InitialCatalog = "master", Encrypt = true, TrustServerCertificate = true };
    await using (var master = new SqlConnection(config.ConnectionString))
    {
        await master.OpenAsync();
        await AngularGuard.VerifyAsync(master, "master");
        await using var cmd = master.CreateCommand();
        cmd.CommandText = "SELECT DB_ID('AutoCare360_AC004E_Integration')";
        Require(await cmd.ExecuteScalarAsync() is DBNull, "approved catalog already exists");
        cmd.CommandText = "CREATE DATABASE [AutoCare360_AC004E_Integration]";
        await cmd.ExecuteNonQueryAsync();
    }
    config.InitialCatalog = AngularGuard.Catalog;
    var options = new DbContextOptionsBuilder<AutoCare360DbContext>().UseSqlServer(config.ConnectionString)
        .AddInterceptors(new AngularGuard()).Options;
    await using var db = new AutoCare360DbContext(options);
    await db.Database.OpenConnectionAsync();
    await AngularGuard.VerifyAsync(db.Database.GetDbConnection(), AngularGuard.Catalog);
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
    Console.WriteLine("Verified fresh isolated catalog, applied migrations and created four synthetic employee accounts.");

    await using var certificate = new TestCertificate();
    var root = Directory.CreateTempSubdirectory("ac004e-validation-").FullName;
    await using var host = new ApiHost(root, certificate, 55643, "Test", true,
        database: AngularGuard.Catalog, serveAngular: true);
    await host.Start();
    Require(await host.ListensOnLoopbackOnly(), "test host must bind to loopback");
    var start = new ProcessStartInfo("node")
    {
        WorkingDirectory = Path.GetFullPath("src/AutoCare360.Web"),
        UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
    };
    start.ArgumentList.Add(Path.GetFullPath("tests/Integration/AngularAuth/browser.mjs"));
    start.Environment["AC004E_SYNTHETIC_PASSWORD"] = password;
    start.Environment["AC004E_SYNTHETIC_REPLACEMENT"] = replacement;
    using var browser = Process.Start(start) ?? throw new CheckFailure("browser runner did not start");
    var summary = browser.StandardOutput.ReadToEndAsync();
    var violations = browser.StandardError.ReadToEndAsync();
    await browser.WaitForExitAsync();
    Console.Write(await summary);
    Console.Error.Write(await violations);
    Require(browser.ExitCode == 0, "browser validation failed");
    Require((await db.Database.GetAppliedMigrationsAsync()).Count() == 5, "unexpected migration state");
    Console.WriteLine("AC-004E browser and SQL validation passed. The five-migration integration catalog was retained.");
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

sealed class AngularGuard : DbConnectionInterceptor
{
    internal const string Catalog = "AutoCare360_AC004E_Integration";
    internal static async Task VerifyAsync(DbConnection db, string catalog, CancellationToken ct = default)
    {
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT CONCAT(CONVERT(nvarchar(128),SERVERPROPERTY('MachineName')),'|',CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName')),'|',DB_NAME())";
        if (await command.ExecuteScalarAsync(ct) is not string actual || db.Database != catalog ||
            !actual.Equals($"{Environment.MachineName}|SQLEXPRESS|{catalog}", StringComparison.OrdinalIgnoreCase))
            throw new CheckFailure("Unexpected live SQL target.");
    }
    public override Task ConnectionOpenedAsync(DbConnection db, ConnectionEndEventData data, CancellationToken ct = default) =>
        VerifyAsync(db, Catalog, ct);
    public override void ConnectionOpened(DbConnection db, ConnectionEndEventData data) =>
        VerifyAsync(db, Catalog).GetAwaiter().GetResult();
}
