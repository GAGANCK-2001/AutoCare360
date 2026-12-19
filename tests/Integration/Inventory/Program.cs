using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using AutoCare360.Domain.Customers;
using AutoCare360.Domain.Service;
using AutoCare360.Domain.Estimates;
using AutoCare360.Domain.Users;
using AutoCare360.Domain.Vehicles;
using AutoCare360.Infrastructure.Persistence;
using AutoCare360.Infrastructure.Security;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

if (args is not ["--create-fresh"]) { Console.Error.WriteLine("Explicit --create-fresh required."); return 1; }
var catalog = "AutoCare360_AC009B_Integration_" + Guid.NewGuid().ToString("N");
var cs = new SqlConnectionStringBuilder { DataSource = @".\SQLEXPRESS", InitialCatalog = catalog,
    IntegratedSecurity = true, Encrypt = true, TrustServerCertificate = true }.ConnectionString;
var phase = "preflight";
try
{
    Check(File.Exists("src/AutoCare360.Api/bin/Release/net10.0/AutoCare360.Api.dll"), "build Release API first");
    await using (var master = new SqlConnection(new SqlConnectionStringBuilder(cs) { InitialCatalog = "master" }.ConnectionString))
    {
        await master.OpenAsync(); await Guard.Verify(master, "master");
        await using var exists = master.CreateCommand();
        exists.CommandText = "SELECT IIF(DB_ID(@name) IS NULL, 0, 1)";
        exists.Parameters.AddWithValue("@name", catalog);
        Check((int)(await exists.ExecuteScalarAsync())! == 0, "database already exists");
        await using var create = master.CreateCommand();
        // Catalog is generated locally from a GUID, never supplied by the caller.
        create.CommandText = "CREATE DATABASE [" + catalog + "]";
        await create.ExecuteNonQueryAsync();
    }
    Console.WriteLine("Created fresh " + catalog);
    var north = new Tenant("AC009B-N-" + Guid.NewGuid().ToString("N"), "Synthetic North");
    Environment.SetEnvironmentVariable("AC007B_TEST_TENANT", north.Id.ToString("D"));
    phase = "live API guard";
    await using var cert = new TestCertificate();
    var root = Directory.CreateTempSubdirectory("ac008b-validation-").FullName;
    await using var host = new ApiHost(root, cert, 55545, "Test", true, database: catalog);
    await host.Start(); Check(await host.ListensOnLoopbackOnly(), "not loopback");
    await using (var sql = new SqlConnection(cs))
    {
        await sql.OpenAsync(); await Guard.Verify(sql, catalog);
        await using var cmd = sql.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM sys.dm_exec_sessions WHERE database_id=DB_ID() AND host_process_id=@pid";
        cmd.Parameters.AddWithValue("@pid", host.ProcessId);
        Check((int)(await cmd.ExecuteScalarAsync())! > 0, "live API SQL session not verified");
    }
    var options = new DbContextOptionsBuilder<AutoCare360DbContext>().UseSqlServer(cs).AddInterceptors(new Guard(catalog)).Options;
    phase = "migrations";
    await using (var db = new AutoCare360DbContext(options))
    {
        await db.Database.OpenConnectionAsync(); await Guard.Verify(db.Database.GetDbConnection(), catalog);
        await db.Database.MigrateAsync(); Check(!db.Database.HasPendingModelChanges(), "pending model changes");
    }
    phase = "fixtures";

    var south = new Tenant("AC009B-S-" + Guid.NewGuid().ToString("N"), "Synthetic South");
    var admin = Employee(north, RoleCatalog.Administrator);
    var other = Employee(south, RoleCatalog.Administrator);
    var foreignOfficer = Employee(south, "claims-officer");
    var tech = Employee(north, "technician");
    var manager = Employee(north, RoleCatalog.WorkshopManager);
    var reviewer = Employee(north, RoleCatalog.WorkshopManager);
    var stock = Employee(north, "inventory-manager");
    var workshop = new Workshop(north.Id, "SYNTH", "Synthetic workshop");
    var customer = new Customer(north.Id, "Synthetic", "North", "north@example.test", "555-0101");
    var vehicle = new Vehicle(north.Id, customer.Id, "SYNTH-N", "Synthetic", "Car", 2024);
    var customer2 = new Customer(south.Id, "Synthetic", "South", "south@example.test", "555-0102");
    var vehicle2 = new Vehicle(south.Id, customer2.Id, "SYNTH-S", "Synthetic", "Car", 2024);
    await using (var db = new AutoCare360DbContext(options, new TenantScope(north.Id)))
    { db.AddRange(north, workshop, admin.Account, tech.Account, manager.Account, reviewer.Account, stock.Account, customer, vehicle); await db.SaveChangesAsync(); }
    await using (var db = new AutoCare360DbContext(options, new TenantScope(south.Id)))
    { db.AddRange(south, other.Account, foreignOfficer.Account, customer2, vehicle2); await db.SaveChangesAsync(); }

    using var a = await Login(host, north, admin);
    using var b = await Login(host, south, other);
    using var t = await Login(host, north, tech);
    const string route = "/api/v1/service-requests";
    phase = "estimate conversion";
    async Task<JsonElement> Source()
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, route) { Content = JsonContent.Create(new {
            customerId = customer.Id, vehicleId = vehicle.Id, type = "Diagnostic", source = "WalkIn", priority = "High",
            reportedConcerns = "Synthetic warning", items = new[] { "Inspect" }, notes = "Synthetic", odometer = 42, odometerUnit = "Km" }) };
        req.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));
        req.Headers.TryAddWithoutValidation("X-XSRF-TOKEN", a.Xsrf);
        var created = await a.Send(req); await Expect(created, 201); var row = await Read(created);
        var checkin = await a.OperateAsync(HttpMethod.Post, route + "/" + row.GetProperty("id").GetGuid() + "/check-in", new { version = row.GetProperty("version").GetString() });
        await Expect(checkin, 200); return await Read(checkin);
    }
    var source = await Source();
    var conversion = new HttpRequestMessage(HttpMethod.Post, route + "/" + source.GetProperty("id").GetGuid() + "/convert")
        { Content = JsonContent.Create(new { version = source.GetProperty("version").GetString() }) };
    conversion.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));
    conversion.Headers.TryAddWithoutValidation("X-XSRF-TOKEN", a.Xsrf);
    var converted = await a.Send(conversion); await Expect(converted, 201);
    var orderId = (await Read(converted)).GetProperty("id").GetGuid();
    phase = "inventory validation";
    using var managerBrowser = await Login(host, north, manager);
    using var reviewerBrowser = await Login(host, north, reviewer);
    using var stockBrowser = await Login(host, north, stock);
    async Task<HttpResponseMessage> Write(Browser browser, string path, object body, string? key = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/inventory/" + path) { Content = JsonContent.Create(body) };
        req.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString("N"));
        req.Headers.TryAddWithoutValidation("X-XSRF-TOKEN", browser.Xsrf);
        return await browser.Send(req);
    }
    var partBody = new { sku = " synth-1 ", description = "Synthetic part", unit = "each" };
    await Expect(await Write(a, "parts", partBody), 403);
    var key = Guid.NewGuid().ToString("N");
    var created = await Write(stockBrowser, "parts", partBody, key); await Expect(created, 200);
    var result = await Read(created); var part = result.GetProperty("part").GetProperty("id").GetGuid();
    var location = result.GetProperty("location").GetProperty("id").GetGuid();
    var replay = await Write(stockBrowser, "parts", partBody, key); await Expect(replay, 200);
    Check((await Read(replay)).GetProperty("part").GetProperty("id").GetGuid() == part, "replay");
    await Expect(await Write(stockBrowser, "parts", new { sku = "SYNTH-2", description = "Other", unit = "each" }, key), 409);
    await Expect(await Write(stockBrowser, "parts", partBody), 409);
    var receipt = await Write(stockBrowser, "receipts", new { partId = part, locationId = location, quantity = 10m, reference = "DELIVERY-1" });
    await Expect(receipt, 200); var balance = (await Read(receipt)).GetProperty("balance");
    var bid = balance.GetProperty("id").GetGuid(); var version = balance.GetProperty("version").GetString();
    var reservations = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Write(managerBrowser, "balances/" + bid + "/reservations",
        new { orderId, locationId = location, quantity = 7m, version })));
    Check(reservations.Count(x => (int)x.StatusCode == 200) == 1 && reservations.Count(x => (int)x.StatusCode == 409) == 1, "reservation race");
    var reserved = await Read(reservations.Single(x => (int)x.StatusCode == 200));
    var reservation = reserved.GetProperty("reservation"); var rid = reservation.GetProperty("id").GetGuid();
    await Expect(await Write(managerBrowser, "reservations/" + rid + "/release", new { locationId = location, version = reservation.GetProperty("version").GetString() }), 200);
    var current = (await Read(await stockBrowser.Raw("/api/v1/inventory/balances"))).GetProperty("items")[0];
    var request = await Write(stockBrowser, "balances/" + bid + "/adjustments", new { locationId = location, quantity = -1m, damaged = false, reason = "Synthetic count", version = current.GetProperty("version").GetString() });
    await Expect(request, 200); var adjustment = (await Read(request)).GetProperty("adjustment");
    var aid = adjustment.GetProperty("id").GetGuid(); var av = adjustment.GetProperty("version").GetString();
    await Expect(await Write(stockBrowser, "adjustments/" + aid + "/approve", new { locationId = location, version = av }), 403);
    await Expect(await Write(reviewerBrowser, "adjustments/" + aid + "/approve", new { locationId = location, version = av }), 200);
    await using (var db = new AutoCare360DbContext(options, new TenantScope(north.Id)))
    {
        Check((await db.Set<AutoCare360.Domain.Inventory.StockBalance>().SingleAsync()).OnHand == 9, "posted balance");
        Check(await db.Set<AutoCare360.Domain.Inventory.StockMovement>().CountAsync() == 4, "movement history");
        Check(await db.Set<AutoCare360.Domain.Inventory.StockAdjustment>().CountAsync() == 1, "adjustment history");
    }
    await using (var foreignDb = new AutoCare360DbContext(options, new TenantScope(south.Id)))
    {
        Check(!await foreignDb.Set<AutoCare360.Domain.Inventory.StockPart>().AnyAsync(x => x.Id == part), "foreign part filter");
        var invalid = new AutoCare360.Domain.Inventory.StockBalance(south.Id, part, location);
        foreignDb.Add(invalid);
        var rejected = false;
        try { await foreignDb.SaveChangesAsync(); }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException sql && sql.Number == 547) { rejected = true; }
        Check(rejected, "cross-tenant balance constraint");
    }
    await using (var db = new AutoCare360DbContext(options, new TenantScope(north.Id)))
    {
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var store = new AutoCare360.Infrastructure.Persistence.Repositories.StockRepository(db, new TenantScope(north.Id), TimeProvider.System);
        var row = await db.Set<AutoCare360.Domain.Inventory.StockBalance>().SingleAsync();
        await store.ExecuteAsync(new("receipt", PartId: part, LocationId: location, Quantity: 3,
            Reference: "ROLLBACK", Key: Guid.NewGuid().ToString("N")), stock.Account.Id, default);
        await tx.RollbackAsync();
    }
    await using (var db = new AutoCare360DbContext(options, new TenantScope(north.Id)))
    {
        Check((await db.Set<AutoCare360.Domain.Inventory.StockBalance>().SingleAsync()).OnHand == 9, "rollback balance");
        Check(await db.Set<AutoCare360.Domain.Inventory.StockMovement>().CountAsync() == 4, "rollback history");
    }
    Console.WriteLine("PASS: guarded inventory SQL validation. Retained " + catalog); return 0;
}
catch (Exception e)
{
    Console.Error.WriteLine("FAILED " + phase + ": " + e.GetType().Name + (e is CheckFailure ? ": " + e.Message : e is SqlException s ? " SQL " + s.Number : ""));
    Console.Error.WriteLine("If created, retained database: " + catalog); return 1;
}
static void Check(bool condition, string message) { if (!condition) throw new CheckFailure(message); }
static async Task Expect(HttpResponseMessage response, int code)
{
    if ((int)response.StatusCode != code) throw new CheckFailure($"expected {code}, got {(int)response.StatusCode}");
    if (code >= 400) Check(response.Content.Headers.ContentType?.MediaType == "application/problem+json", "Problem Details");
}
static async Task<JsonElement> Read(HttpResponseMessage response)
{
    using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync()); return json.RootElement.Clone();
}
static (UserAccount Account, string Password) Employee(Tenant tenant, string role)
{
    var account = new UserAccount(tenant.Id, role + "-" + Guid.NewGuid().ToString("N"), "Synthetic Employee"); account.AssignRole(tenant.Id, role);
    var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
    account.Activate(new FrameworkAccountPasswords().Hash(account, password)); return (account, password);
}
static async Task<Browser> Login(ApiHost host, Tenant tenant, (UserAccount Account, string Password) employee)
{
    var browser = host.Browser(); await Expect(await browser.Get("csrf"), 204);
    await Expect(await browser.Post("login", new { tenantCode = tenant.Code, userLogin = employee.Account.UserLogin, password = employee.Password }), 200);
    return browser;
}
sealed record TenantScope(Guid TenantId) : AutoCare360.Application.Tenancy.ICurrentTenant;
sealed class CheckFailure(string message) : Exception(message);
sealed class Guard(string catalog) : DbConnectionInterceptor
{
    internal static async Task Verify(DbConnection db, string catalog)
    {
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT CONCAT(CONVERT(nvarchar(128),SERVERPROPERTY('MachineName')),'|',CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName')),'|',DB_NAME())";
        var actual = await cmd.ExecuteScalarAsync() as string;
        if (db.Database != catalog || !string.Equals(actual, Environment.MachineName + "|SQLEXPRESS|" + catalog, StringComparison.OrdinalIgnoreCase))
            throw new CheckFailure("SQL target mismatch");
    }
    public override Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken ct = default) => Verify(connection, catalog);
    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData) => Verify(connection, catalog).GetAwaiter().GetResult();
}
