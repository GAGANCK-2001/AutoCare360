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
var catalog = "AutoCare360_AC008B_Integration_" + Guid.NewGuid().ToString("N");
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
    var north = new Tenant("AC008B-N-" + Guid.NewGuid().ToString("N"), "Synthetic North");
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

    var south = new Tenant("AC008B-S-" + Guid.NewGuid().ToString("N"), "Synthetic South");
    var admin = Employee(north, RoleCatalog.Administrator);
    var other = Employee(south, RoleCatalog.Administrator);
    var foreignOfficer = Employee(south, "claims-officer");
    var tech = Employee(north, "technician");
    var manager = Employee(north, RoleCatalog.WorkshopManager);
    var reviewer = Employee(north, RoleCatalog.WorkshopManager);
    var customer = new Customer(north.Id, "Synthetic", "North", "north@example.test", "555-0101");
    var vehicle = new Vehicle(north.Id, customer.Id, "SYNTH-N", "Synthetic", "Car", 2024);
    var customer2 = new Customer(south.Id, "Synthetic", "South", "south@example.test", "555-0102");
    var vehicle2 = new Vehicle(south.Id, customer2.Id, "SYNTH-S", "Synthetic", "Car", 2024);
    await using (var db = new AutoCare360DbContext(options, new TenantScope(north.Id)))
    { db.AddRange(north, admin.Account, tech.Account, manager.Account, reviewer.Account, customer, vehicle); await db.SaveChangesAsync(); }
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
    phase = "claims setup";
    using var m = await Login(host, north, manager);
    using var r = await Login(host, north, reviewer);
    using var foreign = await Login(host, south, foreignOfficer);
    var path = "/api/v1/repair-orders/" + orderId;
    var draft = new { lines = new[] { new { type = "Labor", description = "Synthetic labor", quantity = 1.5m, unitRate = 80m, discountRate = 0.1m } } };
    using var estimateRequest = new HttpRequestMessage(HttpMethod.Post, path + "/estimates") { Content = JsonContent.Create(draft) };
    estimateRequest.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));
    estimateRequest.Headers.TryAddWithoutValidation("X-XSRF-TOKEN", a.Xsrf);
    var er = await a.Send(estimateRequest); await Expect(er, 201); var est = await Read(er);
    var eid = est.GetProperty("id").GetGuid();
    var sr = await a.OperateAsync(HttpMethod.Post, "/api/v1/estimates/" + eid + "/submit", new { version = est.GetProperty("version").GetString() });
    await Expect(sr, 200); var sub = await Read(sr); var rev = sub.GetProperty("currentRevision").GetProperty("id").GetGuid();
    var ar = await a.OperateAsync(HttpMethod.Post, "/api/v1/estimates/" + eid + "/approve", new {
        version = sub.GetProperty("version").GetString(), revisionId = rev,
        evidence = new { reference = "SYNTH-REF", method = "Phone", verifiedAtUtc = DateTime.UtcNow } });
    await Expect(ar, 200);
    var claimPath = path + "/claims";
    var intake = new { revisionId = rev, summary = "Synthetic incident", incidentDate = DateOnly.FromDateTime(DateTime.UtcNow), insurer = "SYNTH-INS" };
    async Task<HttpResponseMessage> Create(Browser browser, string key, object body)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, claimPath) { Content = JsonContent.Create(body) };
        req.Headers.Add("Idempotency-Key", key); req.Headers.TryAddWithoutValidation("X-XSRF-TOKEN", browser.Xsrf);
        return await browser.Send(req);
    }
    phase = "claim create and replay";
    var key = Guid.NewGuid().ToString("N");
    await Expect(await Create(b, key, intake), 403);
    await Expect(await Create(a, key, intake), 403);
    var races = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => Create(m, key, intake)));
    foreach (var response in races) await Expect(response, 201);
    var claim = await Read(races[0]); var id = claim.GetProperty("id").GetGuid();
    foreach (var response in races) Check((await Read(response)).GetProperty("id").GetGuid() == id, "same replay");
    Check(claim.GetProperty("claimNumber").GetString() == "CL-00000001", "number");
    await Expect(await Create(m, key, new { revisionId = rev, summary = "Changed", incidentDate = DateOnly.FromDateTime(DateTime.UtcNow), insurer = "SYNTH-INS" }), 409);
    await Expect(await Create(m, Guid.NewGuid().ToString("N"), intake), 409);
    var cp = "/api/v1/claims/" + id;
    var lookup = await m.Raw(cp + "/approved-revision"); await Expect(lookup, 200);
    var current = await Read(lookup); Check(current.GetProperty("revisionId").GetGuid() == rev && current.GetProperty("repairOrderId").GetGuid() == orderId, "approved lookup");
    await Expect(await foreign.Raw(cp + "/approved-revision"), 404);
    await Expect(await a.Raw(cp + "/approved-revision"), 403);
    await Expect(await m.Raw("/api/v1/claims/" + Guid.NewGuid() + "/approved-revision"), 404);
    await Expect(await foreign.Raw(cp), 404);
    await Expect(await foreign.OperateAsync(HttpMethod.Post, cp + "/review", new { version = claim.GetProperty("version").GetString() }), 403);
    await Expect(await b.Raw(cp), 403); await Expect(await m.Raw(cp + "000"), 404);
    var list = await m.Raw("/api/v1/claims?pageNumber=1&pageSize=1"); await Expect(list, 200);
    Check((await Read(list)).GetProperty("totalCount").GetInt32() == 1, "list count");
    var version = claim.GetProperty("version").GetString();
    var consent = new { recipient = "SYNTH-INS", scope = "Estimate", revisionId = rev, method = "Phone", verifiedAtUtc = DateTime.UtcNow, reference = "SYNTH-CONSENT" };
    phase = "submit review and decision";
    await Expect(await foreign.OperateAsync(HttpMethod.Post, cp + "/submit", new { version, revisionId = rev, consent }), 404);
    await Expect(await m.OperateAsync(HttpMethod.Post, cp + "/submit", new { version, revisionId = rev, consent = new { recipient = "SYNTH-INS", scope = "Estimate", revisionId = rev, method = "Phone", verifiedAtUtc = DateTime.UtcNow, reference = "../bad" } }), 400);
    var submitted = await m.OperateAsync(HttpMethod.Post, cp + "/submit", new { version, revisionId = rev, consent });
    await Expect(submitted, 200); var submittedClaim = await Read(submitted);
    version = submittedClaim.GetProperty("version").GetString();
    await Expect(await m.OperateAsync(HttpMethod.Post, cp + "/review", new { version }), 409);
    var reviewed = await r.OperateAsync(HttpMethod.Post, cp + "/review", new { version });
    await Expect(reviewed, 200); var reviewedClaim = await Read(reviewed);
    var sid = reviewedClaim.GetProperty("submissions")[0].GetProperty("id").GetGuid();
    version = reviewedClaim.GetProperty("version").GetString();
    await Expect(await m.OperateAsync(HttpMethod.Post, cp + "/decisions", new { version, submissionId = sid, outcome = "Partial", evidenceReference = "SYNTH-DECISION" }), 400);
    var decisions = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => m.OperateAsync(HttpMethod.Post, cp + "/decisions",
        new { version, submissionId = sid, outcome = "Approved", evidenceReference = "SYNTH-DECISION" })));
    Check(decisions.Count(x => (int)x.StatusCode == 200) == 1 && decisions.Count(x => (int)x.StatusCode == 409) == 1, "decision race");
    var decided = await Read(decisions.Single(x => (int)x.StatusCode == 200));
    var amendKey = Guid.NewGuid().ToString("N");
    var amendBody = new { version = decided.GetProperty("version").GetString(), revisionId = rev,
        consent = new { recipient = "SYNTH-INS", scope = "Estimate", revisionId = rev, method = "Phone", verifiedAtUtc = DateTime.UtcNow, reference = "SYNTH-NEW" } };
    async Task<HttpResponseMessage> Amend()
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, cp + "/submissions") { Content = JsonContent.Create(amendBody) };
        req.Headers.Add("Idempotency-Key", amendKey); req.Headers.TryAddWithoutValidation("X-XSRF-TOKEN", m.Xsrf);
        return await m.Send(req);
    }
    var amended = await Amend(); await Expect(amended, 201); var replacement = await Read(amended);
    await Expect(await Amend(), 201);
    Check(replacement.GetProperty("submissions").GetArrayLength() == 2 && replacement.GetProperty("decisions").GetArrayLength() == 1, "history preserved");
    phase = "SQL assertions and rollback";
    await using (var foreignDb = new AutoCare360DbContext(options, new TenantScope(south.Id)))
    {
        Check(!await foreignDb.Set<AutoCare360.Domain.Claims.InsuranceClaim>().AnyAsync(x => x.Id == id), "tenant query filter");
        var invalid = new AutoCare360.Domain.Claims.InsuranceClaim(south.Id, orderId, 99, "Synthetic", DateOnly.FromDateTime(DateTime.UtcNow), "SYNTH-INS", DateTime.UtcNow);
        invalid.Bind(eid, rev);
        foreignDb.Add(invalid);
        var rejected = false;
        try { await foreignDb.SaveChangesAsync(); } catch (DbUpdateException ex) when (ex.InnerException is SqlException sql && sql.Number == 547) { rejected = true; }
        Check(rejected, "cross tenant foreign key");
    }
    await using (var db = new AutoCare360DbContext(options, new TenantScope(north.Id)))
    {
        Check(await db.Set<AutoCare360.Domain.Claims.InsuranceClaim>().CountAsync() == 1, "one claim");
        Check(await db.Set<AutoCare360.Domain.Claims.ClaimSubmission>().CountAsync() == 2, "two submissions");
        Check(await db.Set<AutoCare360.Domain.Claims.ClaimDecision>().CountAsync() == 1, "one decision");
        Check(await db.Set<AutoCare360.Domain.Claims.ClaimCounter>().Select(x => x.NextNumber).SingleAsync() == 2, "counter");
        Check(await db.Set<AutoCare360.Domain.Claims.InsuranceClaimEvent>().CountAsync() == 5, "audit sequence");
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var store = new AutoCare360.Infrastructure.Persistence.Repositories.ClaimRepository(db, new TenantScope(north.Id), TimeProvider.System);
        await store.ExecuteAsync(new("review", id, replacement.GetProperty("version").GetString()), reviewer.Account.Id, default);
        await tx.RollbackAsync();
    }
    await using (var db = new AutoCare360DbContext(options, new TenantScope(north.Id)))
        Check(await db.Set<AutoCare360.Domain.Claims.InsuranceClaim>().Select(x => x.Status).SingleAsync() == AutoCare360.Domain.Claims.InsuranceClaimStatus.Submitted, "rollback");
    Console.WriteLine("PASS: guarded claims SQL validation. Retained " + catalog); return 0;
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
