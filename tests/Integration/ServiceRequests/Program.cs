using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using AutoCare360.Domain.Customers;
using AutoCare360.Domain.Users;
using AutoCare360.Domain.Vehicles;
using AutoCare360.Infrastructure.Persistence;
using AutoCare360.Infrastructure.Security;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

const string catalog = "AutoCare360_AC005B_Integration";
var phase = "configuration";
try
{
    Check(args is ["--create-fresh"], "explicit fresh database flag required");
    var cs = new SqlConnectionStringBuilder { DataSource = @".\SQLEXPRESS", InitialCatalog = catalog,
        IntegratedSecurity = true, Encrypt = true, TrustServerCertificate = true }.ConnectionString;
    Check(File.Exists("src/AutoCare360.Api/bin/Release/net10.0/AutoCare360.Api.dll"), "build Release API first");
    phase = "create";
    var masterCs = new SqlConnectionStringBuilder(cs) { InitialCatalog = "master" }.ConnectionString;
    await using (var master = new SqlConnection(masterCs))
    {
        await master.OpenAsync(); await Guard.Verify(master, "master");
        await using var exists = master.CreateCommand();
        exists.CommandText = "SELECT IIF(DB_ID(@name) IS NULL, 0, 1)";
        exists.Parameters.AddWithValue("@name", catalog);
        Check((int)(await exists.ExecuteScalarAsync())! == 0, "database already exists; refusing to modify");
        await using var create = master.CreateCommand();
        create.CommandText = "CREATE DATABASE [AutoCare360_AC005B_Integration]";
        await create.ExecuteNonQueryAsync();
    }
    var options = new DbContextOptionsBuilder<AutoCare360DbContext>().UseSqlServer(cs).AddInterceptors(new Guard()).Options;
    await using (var db = new AutoCare360DbContext(options))
    {
        await db.Database.OpenConnectionAsync();
        await Guard.Verify(db.Database.GetDbConnection(), catalog);
        await db.Database.MigrateAsync();
        Check(!db.Database.HasPendingModelChanges(), "model differs from migration");
    }
    Console.WriteLine("Isolated database schema verified; EF model matches.");
    phase = "synthetic fixtures";
    var north = new Tenant("AC005B-N-" + Guid.NewGuid().ToString("N"), "Synthetic North");
    var south = new Tenant("AC005B-S-" + Guid.NewGuid().ToString("N"), "Synthetic South");
    var workshop = new Workshop(north.Id, "MAIN", "Synthetic Workshop");
    workshop.SetTimeZone("America/Chicago");
    var otherWorkshop = new Workshop(south.Id, "MAIN", "Synthetic Workshop");
    otherWorkshop.SetTimeZone("America/Chicago");
    var (admin, password) = Employee(north, RoleCatalog.Administrator);
    var (other, otherPassword) = Employee(south, RoleCatalog.Administrator);
    var (tech, techPassword) = Employee(north, "technician");
    var customer = new Customer(north.Id, "Synthetic", "Intake", "north@example.test", "555-0101");
    var vehicle = new Vehicle(north.Id, customer.Id, "SYNTH-N", "Synthetic", "Car", 2024);
    var otherCustomer = new Customer(south.Id, "Synthetic", "Intake", "south@example.test", "555-0102");
    var otherVehicle = new Vehicle(south.Id, otherCustomer.Id, "SYNTH-S", "Synthetic", "Car", 2024);
    await using (var db = new AutoCare360DbContext(options, new TenantScope(north.Id)))
    {
        // Scope operational writes separately for each tenant.
        db.AddRange(north, workshop, admin, tech, customer, vehicle); await db.SaveChangesAsync();
    }
    await using (var db = new AutoCare360DbContext(options, new TenantScope(south.Id)))
    {
        db.AddRange(south, otherWorkshop, other, otherCustomer, otherVehicle); await db.SaveChangesAsync();
    }
    phase = "HTTPS startup";
    await using var cert = new TestCertificate();
    var root = Directory.CreateTempSubdirectory("ac005b-validation-").FullName;
    await using var host = new ApiHost(root, cert, 55544, "Test", true, database: catalog);
    await host.Start();
    Check(await host.ListensOnLoopbackOnly(), "API is not loopback only");
    await VerifySession(host.ProcessId, cs);
    using var a = await Login(host, north, admin, password);
    using var b = await Login(host, south, other, otherPassword);
    using var t = await Login(host, north, tech, techPassword);
    const string route = "/api/v1/service-requests";
    var body = new { customerId = customer.Id, vehicleId = vehicle.Id, type = "Diagnostic", source = "WalkIn",
        priority = "Normal", reportedConcerns = "Synthetic warning", items = new[] { "Inspect" } };
    async Task<HttpResponseMessage> Create(Browser browser, object payload, string key, string? csrf = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, route) { Content = JsonContent.Create(payload) };
        req.Headers.Add("Idempotency-Key", key);
        req.Headers.Add("X-XSRF-TOKEN", csrf ?? browser.Xsrf);
        return await browser.Send(req);
    }
    phase = "authorization and creation";
    using (var anon = host.Browser()) await Expect(await anon.Raw(route), 401);
    await Expect(await t.Raw(route), 403);
    await Expect(await Create(a, body, Guid.NewGuid().ToString("N"), ""), 400);
    var key = Guid.NewGuid().ToString("N");
    var created = await Create(a, body, key); await Expect(created, 201);
    var first = await Read(created);
    var id = first.GetProperty("id").GetGuid();
    var version = first.GetProperty("version").GetString()!;
    Check(first.GetProperty("requestNumber").GetString() == "SR-00000001", "number format");
    Check(created.Headers.Location?.ToString().Contains(id.ToString()) == true, "Location");
    var replay = await Create(a, body, key); await Expect(replay, 201);
    Check((await Read(replay)).GetProperty("id").GetGuid() == id, "replay identity");
    await Expect(await Create(a, new { customerId = customer.Id, vehicleId = vehicle.Id, type = "Diagnostic",
        source = "WalkIn", priority = "High", reportedConcerns = "Changed" }, key), 409);
    await Expect(await Create(b, body, Guid.NewGuid().ToString("N")), 404);
    await Expect(await b.Raw(route + "/" + id), 404);
    await Expect(await a.Raw(route + "/" + Guid.NewGuid()), 404);
    var fetched = await a.Raw(route + "/" + id); await Expect(fetched, 200);
    Check((await Read(fetched)).GetProperty("version").GetString() == version, "create version differs from persisted version");
    phase = "validation and replay expiry";
    await Expect(await Create(a, new { customerId = customer.Id, vehicleId = vehicle.Id, type = "Diagnostic",
        source = "WalkIn", priority = "Normal", reportedConcerns = " " }, Guid.NewGuid().ToString("N")), 400);
    await Expect(await Create(a, body, "short"), 400);
    await using (var db = new AutoCare360DbContext(options, new TenantScope(north.Id)))
    {
        // Only the replay created by this run is expired.
        var changed = await db.Set<CreateReplay>().Where(r => r.TenantId == north.Id && r.RequestId == id && r.Key == key)
            .ExecuteUpdateAsync(set => set.SetProperty(r => r.ExpiresAtUtc, DateTime.UtcNow.AddMinutes(-1)));
        Check(changed == 1, "synthetic replay expiry");
    }
    var expired = await Create(a, body, key); await Expect(expired, 201);
    Check((await Read(expired)).GetProperty("id").GetGuid() != id, "expired key creates a new request");
    phase = "concurrent allocation";
    var parallel = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Create(a, body, Guid.NewGuid().ToString("N"))));
    foreach (var result in parallel) await Expect(result, 201);
    var numbers = new List<string>();
    foreach (var result in parallel) numbers.Add((await Read(result)).GetProperty("requestNumber").GetString()!);
    Check(numbers.Distinct().Count() == 8, "concurrent numbers unique");
    var sameKey = Guid.NewGuid().ToString("N");
    var repeats = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Create(a, body, sameKey)));
    var ids = new List<Guid>();
    foreach (var result in repeats) { await Expect(result, 201); ids.Add((await Read(result)).GetProperty("id").GetGuid()); }
    Check(ids.Distinct().Count() == 1, "concurrent replay");
    phase = "concurrent version conflict";
    var concurrentRow = await Read(parallel[0]);
    var concurrentId = concurrentRow.GetProperty("id").GetGuid();
    var concurrentVersion = concurrentRow.GetProperty("version").GetString()!;
    var updates = await Task.WhenAll(new[] { "Synthetic correction A", "Synthetic correction B" }.Select(notes =>
        a.OperateAsync(HttpMethod.Put, route + "/" + concurrentId, new { version = concurrentVersion, type = "Diagnostic",
            source = "WalkIn", priority = "Normal", reportedConcerns = "Synthetic warning", items = new[] { "Inspect" }, notes })));
    Check(updates.Select(r => (int)r.StatusCode).Order().SequenceEqual(new[] { 200, 409 }), "one concurrent update wins");
    foreach (var response in updates) await Expect(response, (int)response.StatusCode);
    await using (var db = new AutoCare360DbContext(options, new TenantScope(north.Id)))
    {
        Check(await db.Set<AutoCare360.Domain.Service.RequestHistory>().CountAsync(x => x.RequestId == concurrentId) == 2,
            "only the successful concurrent update records history");
    }
    phase = "lifecycle";
    var path = route + "/" + id;
    var scheduled = await a.OperateAsync(HttpMethod.Post, path + "/schedule", new { version, localAppointment = DateTime.Now.Date.AddDays(2).AddHours(12).ToString("yyyy-MM-ddTHH:mm:ss") });
    phase = "schedule result"; await Expect(scheduled, 200); var schedule = await Read(scheduled);
    Check(schedule.GetProperty("status").GetString() == "Scheduled", "schedule");
    await Expect(await a.OperateAsync(HttpMethod.Post, path + "/check-in", new { version }), 409);
    version = schedule.GetProperty("version").GetString()!;
    var checkin = await a.OperateAsync(HttpMethod.Post, path + "/check-in", new { version });
    phase = "check-in result"; await Expect(checkin, 200); var checkedIn = await Read(checkin);
    version = checkedIn.GetProperty("version").GetString()!;
    await Expect(await a.OperateAsync(HttpMethod.Put, path, new { version, type = "Maintenance", source = "WalkIn",
        priority = "Normal", reportedConcerns = "Changed", items = new[] { "Inspect" } }), 409);
    var edit = await a.OperateAsync(HttpMethod.Put, path, new { version, type = "Diagnostic", source = "WalkIn",
        priority = "Normal", reportedConcerns = "Synthetic warning", items = new[] { "Inspect" }, notes = "Correction",
        odometer = 20, odometerUnit = "Km" });
    phase = "checked-in edit result"; await Expect(edit, 200); version = (await Read(edit)).GetProperty("version").GetString()!;
    await Expect(await a.OperateAsync(HttpMethod.Post, path + "/cancel", new { version, reason = " " }), 400);
    var cancel = await a.OperateAsync(HttpMethod.Post, path + "/cancel", new { version, reason = "Synthetic withdrawal" });
    phase = "cancel result"; await Expect(cancel, 200);
    await Expect(await a.OperateAsync(HttpMethod.Delete, "/api/v1/vehicles/" + vehicle.Id), 409);
    await Expect(await a.OperateAsync(HttpMethod.Delete, "/api/v1/customers/" + customer.Id), 409);
    await Expect(await a.Raw(route + "?pageNumber=1&pageSize=2&status=Cancelled&sortBy=requestNumber&sortDirection=asc"), 200);
    phase = "persisted assertions";
    await using (var db = new AutoCare360DbContext(options, new TenantScope(north.Id)))
    {
        var rows = await db.ServiceRequests.AsNoTracking().Where(x => x.TenantId == north.Id).ToListAsync();
        Check(rows.Count == 11 && rows.Select(x => x.Number).Distinct().Count() == 11, "persisted unique count");
        var row = rows.Single(x => x.Id == id);
        Check(row.Status == AutoCare360.Domain.Service.ServiceRequestStatus.Cancelled && row.Odometer == 20, "persisted lifecycle");
        Check(await db.Set<AutoCare360.Domain.Service.RequestHistory>().CountAsync(x => x.RequestId == id) == 5, "history count");
    }
    Console.WriteLine("SQL passed: guarded migration, tenant isolation, 8 concurrent allocations, 4-way replay, lifecycle, stale version, parent protection and persistence.");
    Console.WriteLine("Retained " + catalog + ".");
    return 0;
}
catch (Exception e)
{
    Console.Error.WriteLine("FAILED " + phase + ": " + e.GetType().Name + (e is CheckFailure ? ": " + e.Message : e is SqlException sql ? " SQL " + sql.Number : ""));
    return 1;
}

static void Check(bool condition, string message) { if (!condition) throw new CheckFailure(message); }
static async Task Expect(HttpResponseMessage response, int expected)
{
    if ((int)response.StatusCode != expected) { var problem = await response.Content.ReadAsStringAsync(); throw new CheckFailure($"expected {expected}, got {(int)response.StatusCode}: " + (problem.Contains("The request has changed") ? "stale version" : problem.Contains("Invalid service request state") ? "invalid state" : "unexpected response")); }
    if (expected >= 400) Check(response.Content.Headers.ContentType?.MediaType == "application/problem+json", "Problem Details");
}
static async Task<JsonElement> Read(HttpResponseMessage response)
{
    using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    return doc.RootElement.Clone();
}
static (UserAccount, string) Employee(Tenant tenant, string role)
{
    var account = new UserAccount(tenant.Id, role, "Synthetic Employee");
    account.AssignRole(tenant.Id, role);
    var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
    account.Activate(new FrameworkAccountPasswords().Hash(account, password));
    return (account, password);
}
static async Task<Browser> Login(ApiHost host, Tenant tenant, UserAccount account, string password)
{
    var browser = host.Browser();
    await Expect(await browser.Get("csrf"), 204);
    await Expect(await browser.Post("login", new { tenantCode = tenant.Code, userLogin = account.UserLogin, password }), 200);
    return browser;
}
static async Task VerifySession(int pid, string cs)
{
    await using var sql = new SqlConnection(cs); await sql.OpenAsync();
    await Guard.Verify(sql, "AutoCare360_AC005B_Integration");
    await using var command = sql.CreateCommand();
    command.CommandText = "SELECT COUNT(*) FROM sys.dm_exec_sessions WHERE database_id=DB_ID() AND host_process_id=@pid";
    command.Parameters.AddWithValue("@pid", pid);
    Check((int)(await command.ExecuteScalarAsync())! > 0, "live API SQL session not verified");
}
sealed record TenantScope(Guid TenantId) : AutoCare360.Application.Tenancy.ICurrentTenant;
sealed class CheckFailure(string message) : Exception(message);
sealed class Guard : DbConnectionInterceptor
{
    internal static async Task Verify(DbConnection db, string catalog)
    {
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT CONCAT(CONVERT(nvarchar(128),SERVERPROPERTY('MachineName')),'|',CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName')),'|',DB_NAME())";
        var actual = await cmd.ExecuteScalarAsync() as string;
        if (db.Database != catalog || !string.Equals(actual, $"{Environment.MachineName}|SQLEXPRESS|{catalog}", StringComparison.OrdinalIgnoreCase))
            throw new CheckFailure("SQL target mismatch");
    }
    public override Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken ct = default) =>
        Verify(connection, "AutoCare360_AC005B_Integration");
    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData) =>
        Verify(connection, "AutoCare360_AC005B_Integration").GetAwaiter().GetResult();
}
