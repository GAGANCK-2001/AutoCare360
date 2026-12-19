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
var catalog = "AutoCare360_AC007B_Integration_" + Guid.NewGuid().ToString("N");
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
    var north = new Tenant("AC007B-N-" + Guid.NewGuid().ToString("N"), "Synthetic North");
    Environment.SetEnvironmentVariable("AC007B_TEST_TENANT", north.Id.ToString("D"));
    phase = "live API guard";
    await using var cert = new TestCertificate();
    var root = Directory.CreateTempSubdirectory("ac006b-validation-").FullName;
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

    var south = new Tenant("AC007B-S-" + Guid.NewGuid().ToString("N"), "Synthetic South");
    var admin = Employee(north, RoleCatalog.Administrator);
    var other = Employee(south, RoleCatalog.Administrator);
    var tech = Employee(north, "technician");
    var customer = new Customer(north.Id, "Synthetic", "North", "north@example.test", "555-0101");
    var vehicle = new Vehicle(north.Id, customer.Id, "SYNTH-N", "Synthetic", "Car", 2024);
    var customer2 = new Customer(south.Id, "Synthetic", "South", "south@example.test", "555-0102");
    var vehicle2 = new Vehicle(south.Id, customer2.Id, "SYNTH-S", "Synthetic", "Car", 2024);
    await using (var db = new AutoCare360DbContext(options, new TenantScope(north.Id)))
    { db.AddRange(north, admin.Account, tech.Account, customer, vehicle); await db.SaveChangesAsync(); }
    await using (var db = new AutoCare360DbContext(options, new TenantScope(south.Id)))
    { db.AddRange(south, other.Account, customer2, vehicle2); await db.SaveChangesAsync(); }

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
    var path = "/api/v1/repair-orders/" + orderId + "/estimates";
    var draft = new { lines = new[] { new { type = "Labor", description = "Synthetic labor", quantity = 1.5m, unitRate = 80m, discountRate = 0.1m } } };
    async Task<HttpResponseMessage> Create(Browser browser, string key)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(draft) };
        req.Headers.Add("Idempotency-Key", key); req.Headers.TryAddWithoutValidation("X-XSRF-TOKEN", browser.Xsrf);
        return await browser.Send(req);
    }
    var key = Guid.NewGuid().ToString("N");
    await Expect(await Create(b, key), 404); await Expect(await Create(t, key), 403);
    var race = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => Create(a, key)));
    foreach (var r in race) await Expect(r, 201);
    var first = await Read(race[0]); var id = first.GetProperty("id").GetGuid();
    foreach (var r in race) Check((await Read(r)).GetProperty("id").GetGuid() == id, "replay id");
    Check(first.GetProperty("currentRevision").GetProperty("pricing").GetProperty("total").GetDecimal() == 116.64m, "rounding");
    await Expect(await Create(a, Guid.NewGuid().ToString("N")), 409);
    await Expect(await b.Raw("/api/v1/estimates/" + id), 404); await Expect(await t.Raw("/api/v1/estimates/" + id), 403);
    // A failed protected transaction must not retain a state transition or audit event.
    await using (var db = new AutoCare360DbContext(options, new TenantScope(north.Id)))
    {
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var store = new AutoCare360.Infrastructure.Persistence.Repositories.EstimateRepository(db, new TenantScope(north.Id), TimeProvider.System, new SyntheticPolicies());
        await store.ExecuteAsync(new("submit", id, first.GetProperty("version").GetString(), null), admin.Account.Id, default);
        await tx.RollbackAsync();
    }
    await using (var db = new AutoCare360DbContext(options, new TenantScope(north.Id)))
    {
        Check(await db.Set<Estimate>().Where(x => x.Id == id).Select(x => x.Status).SingleAsync() == EstimateStatus.Draft, "rollback status");
        Check(!await db.Set<EstimateEvent>().AnyAsync(x => x.EstimateId == id && x.Action == "submit"), "rollback history");
        Check(!await db.Set<EstimateRevision>().AnyAsync(x => x.EstimateId == id && x.SubmittedAtUtc != null), "rollback revision");
    }
    await using (var db = new AutoCare360DbContext(options, new TenantScope(south.Id)))
    {
        db.Add(new Estimate(south.Id, orderId, 99999, other.Account.Id, DateTime.UtcNow));
        var rejected = false;
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException sql && sql.Number == 547 &&
            sql.Message.Contains("FK_Estimates_RepairOrders_TenantId_RepairOrderId", StringComparison.Ordinal)) { rejected = true; }
        Check(rejected, "cross-tenant order foreign key");
    }
    var submitted = await a.OperateAsync(HttpMethod.Post, "/api/v1/estimates/" + id + "/submit", new { version = first.GetProperty("version").GetString() });
    await Expect(submitted, 200); var frozen = await Read(submitted);
    var revisionId = frozen.GetProperty("currentRevision").GetProperty("id").GetGuid();
    var version = frozen.GetProperty("version").GetString();
    var evidence = new { reference = "synthetic-ref", method = "Phone", verifiedAtUtc = DateTime.UtcNow };
    // Stale versions, foreign revisions and invalid consent must leave the submitted revision unchanged.
    await Expect(await a.OperateAsync(HttpMethod.Post, "/api/v1/estimates/" + id + "/approve",
        new { version, revisionId = Guid.NewGuid(), evidence }), 409);
    await Expect(await a.OperateAsync(HttpMethod.Post, "/api/v1/estimates/" + id + "/decline",
        new { version, revisionId, evidence, reason = " " }), 400);
    await Expect(await a.OperateAsync(HttpMethod.Post, "/api/v1/estimates/" + id + "/approve",
        new { version, revisionId, evidence = new { reference = "bad/reference", method = "Phone", verifiedAtUtc = DateTime.UtcNow } }), 400);
    await Expect(await b.Raw("/api/v1/estimates/" + id), 404);
    await Expect(await a.Raw("/api/v1/estimates?pageNumber=0&pageSize=10"), 400);
    var list = await a.Raw("/api/v1/estimates?pageNumber=1&pageSize=1");
    await Expect(list, 200); Check((await Read(list)).GetProperty("totalCount").GetInt32() == 1, "tenant list");
    var decisions = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => a.OperateAsync(HttpMethod.Post,
        "/api/v1/estimates/" + id + "/approve", new { version, revisionId, evidence })));
    Check(decisions.Count(x => (int)x.StatusCode == 200) == 1 && decisions.Count(x => (int)x.StatusCode == 409) == 1, "decision race");
    var approved = await Read(decisions.Single(x => (int)x.StatusCode == 200));
    var approvedVersion = approved.GetProperty("version").GetString();
    await Expect(await a.OperateAsync(HttpMethod.Post, "/api/v1/estimates/" + id + "/submit", new { version }), 409);
    var reviseKey = Guid.NewGuid().ToString("N");
    async Task<HttpResponseMessage> Revise(object payload)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/estimates/" + id + "/revise")
            { Content = JsonContent.Create(payload) };
        req.Headers.Add("Idempotency-Key", reviseKey); req.Headers.TryAddWithoutValidation("X-XSRF-TOKEN", a.Xsrf);
        return await a.Send(req);
    }
    var revisionBody = new { version = approvedVersion, draft };
    var revised = await Revise(revisionBody); await Expect(revised, 201);
    var second = await Read(revised);
    var replayed = await Revise(revisionBody); await Expect(replayed, 201);
    Check((await Read(replayed)).GetProperty("currentRevision").GetProperty("id").GetGuid() ==
        second.GetProperty("currentRevision").GetProperty("id").GetGuid(), "revision replay");
    await Expect(await Revise(new { version = "AAAAAAAAAAA=", draft }), 409);
    await Expect(await a.OperateAsync(HttpMethod.Post, "/api/v1/estimates/" + id + "/approve",
        new { version = second.GetProperty("version").GetString(), revisionId, evidence }), 409);
    Check(second.GetProperty("currentRevision").GetProperty("sequence").GetInt32() == 2, "revision sequence");

    await using (var db = new AutoCare360DbContext(options, new TenantScope(north.Id)))
    {
        var audit = await db.Set<EstimateEvent>().SingleAsync(x => x.TenantId == north.Id && x.Action == "approve");
        Check(audit.ActorId == admin.Account.Id && audit.RevisionId == revisionId &&
            audit.CreatedAtUtc.Kind != DateTimeKind.Local && audit.VerifiedAtUtc.HasValue &&
            audit.EvidenceMethod == "Phone" && audit.EvidenceReference == "synthetic-ref", "decision audit");
        Check(await db.Set<EstimateCounter>().Where(x => x.TenantId == north.Id).Select(x => x.NextNumber).SingleAsync() == 2, "number allocation");
        Check(await db.Set<Estimate>().CountAsync() == 1, "single estimate");
        Check(await db.Set<EstimateRevision>().CountAsync(x => x.TenantId == north.Id) == 2, "two revisions");
        Check(await db.Set<EstimateEvent>().CountAsync(x => x.TenantId == north.Id && x.Action == "approve") == 1, "single approval");
        Check(await db.Set<EstimateReplay>().CountAsync(x => x.TenantId == north.Id) == 2, "two replays");
    }
    Console.WriteLine("PASS: guarded estimate SQL validation. Retained " + catalog); return 0;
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
    var account = new UserAccount(tenant.Id, role, "Synthetic Employee"); account.AssignRole(tenant.Id, role);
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


sealed class SyntheticPolicies : AutoCare360.Infrastructure.Persistence.Repositories.IEstimatePricingPolicies
{
    public PricingPolicy Get(Guid tenant) => new("USD", 2, 0.08m, 0.25m, "synthetic-v1");
}
