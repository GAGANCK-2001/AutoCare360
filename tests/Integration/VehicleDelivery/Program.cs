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

if (args.Length is < 1 or > 2 || args[0] != "--create-fresh" || (args.Length == 2 && args[1] is not ("--complete-first" or "--reverse-first" or "--source-race" or "--source-first" or "--complete-before-source"))) { Console.Error.WriteLine("Use --create-fresh [--complete-first|--reverse-first|--source-race|--source-first|--complete-before-source]."); return 1; }
var catalog = "AutoCare360_AC012B_Integration_" + Guid.NewGuid().ToString("N");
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
    var north = new Tenant("AC011C-N-" + Guid.NewGuid().ToString("N"), "Synthetic North");
    Environment.SetEnvironmentVariable("AC007B_TEST_TENANT", north.Id.ToString("D"));
    phase = "live API guard";
    await using var cert = new TestCertificate();
    var root = Directory.CreateTempSubdirectory("ac012b-validation-").FullName;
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

    var south = new Tenant("AC011C-S-" + Guid.NewGuid().ToString("N"), "Synthetic South");
    var admin = Employee(north, RoleCatalog.Administrator);
    var other = Employee(south, RoleCatalog.Administrator);
    var foreignOfficer = Employee(south, "claims-officer");
    var foreignManager = Employee(south, RoleCatalog.WorkshopManager);
    var manager = Employee(north, RoleCatalog.WorkshopManager);
    var tech = Employee(north, "technician");
    var reviewer = Employee(north, RoleCatalog.WorkshopManager);
    var stock = Employee(north, "inventory-manager");
    var accountant = Employee(north, "accountant");
    var foreignAccountant = Employee(south, "accountant");
    var workshop = new Workshop(north.Id, "SYNTH", "Synthetic workshop");
    var customer = new Customer(north.Id, "Synthetic", "North", "north@example.test", "555-0101");
    var vehicle = new Vehicle(north.Id, customer.Id, "SYNTH-N", "Synthetic", "Car", 2024);
    var customer2 = new Customer(south.Id, "Synthetic", "South", "south@example.test", "555-0102");
    var vehicle2 = new Vehicle(south.Id, customer2.Id, "SYNTH-S", "Synthetic", "Car", 2024);
    await using (var db = new AutoCare360DbContext(options, new TenantScope(north.Id)))
    { db.AddRange(north, workshop, admin.Account, tech.Account, manager.Account, reviewer.Account, stock.Account, accountant.Account, customer, vehicle); await db.SaveChangesAsync(); }
    await using (var db = new AutoCare360DbContext(options, new TenantScope(south.Id)))
    { db.AddRange(south, other.Account, foreignOfficer.Account, foreignManager.Account, foreignAccountant.Account, customer2, vehicle2); await db.SaveChangesAsync(); }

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

    phase = "work execution";

    var inspector = Employee(north, RoleCatalog.WorkshopManager);
    await using (var db = new AutoCare360DbContext(options, new TenantScope(north.Id)))
    { db.Add(inspector.Account); await db.SaveChangesAsync(); }
    using var m = await Login(host, north, manager);
    using var i = await Login(host, north, inspector);
    var estimatePath = "/api/v1/repair-orders/" + orderId + "/estimates";
    async Task<HttpResponseMessage> Post(Browser browser, string path, object body, string? key = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        req.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString("N"));
        req.Headers.TryAddWithoutValidation("X-XSRF-TOKEN", browser.Xsrf);
        return await browser.Send(req);
    }
    using var inventory = await Login(host, north, stock);
    const string inv = "/api/v1/inventory/";
    var partResponse = await Post(inventory, inv + "parts", new { sku = "SYNTH-WORK", description = "Synthetic part", unit = "each" });
    await Expect(partResponse, 200); var partResult = await Read(partResponse);
    var partId = partResult.GetProperty("part").GetProperty("id").GetGuid();
    var location = partResult.GetProperty("location").GetProperty("id").GetGuid();
    var receipt = await Post(inventory, inv + "receipts", new { partId, locationId = location, quantity = 10m, reference = "SYNTHETIC-DELIVERY" });
    await Expect(receipt, 200); var balance = (await Read(receipt)).GetProperty("balance");
    var reserve = await Post(m, inv + "balances/" + balance.GetProperty("id").GetGuid() + "/reservations",
        new { orderId, locationId = location, quantity = 3m, version = balance.GetProperty("version").GetString() });
    await Expect(reserve, 200); var reservationId = (await Read(reserve)).GetProperty("reservation").GetProperty("id").GetGuid();
    var draft = await Post(m, estimatePath, new { lines = new[] { new { type = "Part", description = "Synthetic part", quantity = 3m, unitRate = 10m, discountRate = 0m } } });
    await Expect(draft, 201);
    var estimate = await Read(draft); var eid = estimate.GetProperty("id").GetGuid();
    var submitted = await m.OperateAsync(HttpMethod.Post, "/api/v1/estimates/" + eid + "/submit", new { version = estimate.GetProperty("version").GetString() });
    await Expect(submitted, 200); var frozen = await Read(submitted);
    var revision = frozen.GetProperty("currentRevision").GetProperty("id").GetGuid();
    await Expect(await m.OperateAsync(HttpMethod.Post, "/api/v1/estimates/" + eid + "/approve",
        new { version = frozen.GetProperty("version").GetString(), revisionId = revision,
            evidence = new { reference = "SYNTHETIC-ACCEPT", method = "Phone", verifiedAtUtc = DateTime.UtcNow } }), 200);
    var createPath = "/api/v1/repair-orders/" + orderId + "/work-execution";
    var createKey = Guid.NewGuid().ToString("N");
    var created = await Post(m, createPath, new { }, createKey); await Expect(created, 200);
    var detail = await Read(created); var execution = detail.GetProperty("execution");
    var id = execution.GetProperty("id").GetGuid(); var path = "/api/v1/work-executions/" + id;
    var replay = await Post(m, createPath, new { }, createKey); await Expect(replay, 200);
    Check((await Read(replay)).GetProperty("execution").GetProperty("id").GetGuid() == id, "create replay");
    await Expect(await Post(m, createPath, new { }), 409);
    await Expect(await b.Raw(path), 403);
    await Expect(await t.Raw(path), 404);
    string Version(JsonElement d) => d.GetProperty("execution").GetProperty("version").GetString()!;
    async Task<JsonElement> Act(Browser browser, string action, object body)
    { var response = await Post(browser, path + "/" + action, body); await Expect(response, 200); return await Read(response); }
    detail = await Act(m, "assign", new { version = Version(detail), technicianId = tech.Account.Id, reason = "Synthetic assignment" });
    detail = await Act(m, "authorize", new { version = Version(detail), revisionId = revision, reference = "SYNTHETIC-AUTH", method = "Phone", verifiedAtUtc = DateTime.UtcNow });
    detail = await Act(t, "start", new { version = Version(detail) });
    var oldVersion = Version(detail);
    detail = await Act(t, "task", new { version = oldVersion, text = "Synthetic task", estimateLineIndex = 0, partId });
    await Expect(await Post(t, path + "/pause", new { version = oldVersion, reason = "Stale" }), 409);
    var taskId = detail.GetProperty("tasks")[0].GetProperty("id").GetGuid();
    detail = await Act(m, "issue", new { version = Version(detail), taskId, reservationId, quantity = 3m });
    detail = await Act(t, "complete-task", new { version = Version(detail), taskId });
    detail = await Act(t, "request-completion", new { version = Version(detail) });
    await Expect(await Post(m, path + "/inspect-approve", new { version = Version(detail) }), 200);
    detail = await Read(await m.Raw(path));
    var beforeClose = await Read(await m.Raw("/api/v1/vehicle-deliveries/eligible"));
    Check(!beforeClose.GetProperty("items").EnumerateArray().Any(x => x.GetProperty("orderId").GetGuid() == orderId), "unclosed work not eligible");
    detail = await Act(m, "close", new { version = Version(detail), reason = "Synthetic close" });
    phase = "billing and delivery";
    using var pay = await Login(host, north, accountant);
    var second = Employee(north, "accountant");
    await using (var db = new AutoCare360DbContext(options, new TenantScope(north.Id)))
    { db.Add(second.Account); await db.SaveChangesAsync(); }
    using var reverse = await Login(host, north, second);
    const string deliveries = "/api/v1/vehicle-deliveries";
    var candidate = (await Read(await m.Raw("/api/v1/billing/eligible-orders"))).GetProperty("items")
        .EnumerateArray().Single(x => x.GetProperty("orderId").GetGuid() == orderId);
    var invoiceResponse = await Post(m, "/api/v1/repair-orders/" + orderId + "/invoices",
        new { revisionId = revision, executionVersion = candidate.GetProperty("executionVersion").GetString() });
    await Expect(invoiceResponse, 200); var invoice = await Read(invoiceResponse);
    var ip = "/api/v1/invoices/" + invoice.GetProperty("id").GetGuid();
    string IV(JsonElement x) => x.GetProperty("version").GetString()!;
    var issuedResponse = await Post(m, ip + "/issue", new { version = IV(invoice) });
    await Expect(issuedResponse, 200); var issued = await Read(issuedResponse);
    await Expect(await m.Raw(deliveries), 200);
    var before = await Read(await m.Raw(deliveries + "/eligible"));
    Check(!before.GetProperty("items").EnumerateArray().Any(x => x.GetProperty("orderId").GetGuid() == orderId), "unpaid eligible");
    var paymentResponse = await Post(pay, ip + "/payments", new { version = IV(issued), amount = issued.GetProperty("total").GetDecimal(),
        currency = "USD", reference = "SYNTH-" + Guid.NewGuid().ToString("N"), method = "Cash", receivedAtUtc = DateTime.UtcNow });
    await Expect(paymentResponse, 200); var paid = await Read(paymentResponse);
    var paymentId = (await Read(await pay.Raw(ip + "/payments")))[0].GetProperty("id").GetGuid();
    var ready = (await Read(await m.Raw(deliveries + "/eligible"))).GetProperty("items")
        .EnumerateArray().Single(x => x.GetProperty("orderId").GetGuid() == orderId);
    Check(ready.EnumerateObject().Select(p => p.Name).Order().SequenceEqual(
        new[] { "estimateId", "executionId", "invoiceId", "orderId", "revisionId", "version" }.Order()), "minimal readiness projection");
    Check(ready.GetProperty("revisionId").GetGuid() == revision && ready.GetProperty("invoiceId").GetGuid() == issued.GetProperty("id").GetGuid(),
        "exact source binding");
    var prepareBody = new { orderId, sourceVersion = ready.GetProperty("version").GetString() };
    await Expect(await Post(m, deliveries, new { orderId, sourceVersion = new string('A', 64) }), 409);
    await Expect(await m.Raw(deliveries + "/not-a-guid"), 404);
    var key = Guid.NewGuid().ToString("N");
    var prepares = await Task.WhenAll(Post(m, deliveries, prepareBody, key), Post(m, deliveries, prepareBody, key));
    foreach (var response in prepares) await Expect(response, 200);
    var delivery = await Read(prepares[0]); var did = delivery.GetProperty("id").GetGuid();
    Check((await Read(prepares[1])).GetProperty("id").GetGuid() == did, "prepare replay");
    await Expect(await Post(m, deliveries, prepareBody), 409);
    await Expect(await b.Raw(deliveries + "/" + did), 403);
    using var foreign = await Login(host, south, foreignManager);
    await Expect(await foreign.Raw(deliveries + "/" + did), 404);
    await Expect(await foreign.Raw(deliveries + "/" + Guid.NewGuid()), 404);
    var foreignList = await Read(await foreign.Raw(deliveries));
    Check(foreignList.GetProperty("totalCount").GetInt32() == 0, "foreign list isolation");
    var foreignEligible = await Read(await foreign.Raw(deliveries + "/eligible"));
    Check(!foreignEligible.GetProperty("items").EnumerateArray().Any(), "foreign readiness isolation");
    await Expect(await Post(m, deliveries, new { orderId = Guid.NewGuid(), sourceVersion = ready.GetProperty("version").GetString() }, key), 409);
    var pathDelivery = deliveries + "/" + did;
    var handover = new { category = "Customer", method = "InPerson", reference = "SYNTH-VERIFY",
        verifiedAtUtc = DateTime.UtcNow, odometer = 42, unit = "Km", condition = "Synthetic condition", items = new[] { "Keys" } };
    await Expect(await Post(m, pathDelivery + "/complete", new { version = IV(delivery), handover = new { } }), 400);
    var completeBody = new { version = IV(delivery), handover };
    var completeKey = Guid.NewGuid().ToString("N");
    var reverseBody = new { version = IV(paid), paymentId, reason = "Synthetic reversal" };
    if (args.Any(a => a is "--source-race" or "--source-first" or "--complete-before-source"))
    {
        var currentEstimate = await Read(await m.Raw("/api/v1/estimates/" + eid));
        var reviseBody = new { version = IV(currentEstimate), draft = new { lines = new[] {
            new { type = "Part", description = "Synthetic replacement", quantity = 3m, unitRate = 11m, discountRate = 0m } } } };
        var revisePath = "/api/v1/estimates/" + eid + "/revise";
        HttpResponseMessage[] sourceRace;
        if (args.Contains("--source-first"))
        {
            var changed = await Post(m, revisePath, reviseBody);
            sourceRace = [await Post(m, pathDelivery + "/complete", completeBody, completeKey), changed];
        }
        else if (args.Contains("--complete-before-source"))
        {
            var completed = await Post(m, pathDelivery + "/complete", completeBody, completeKey);
            sourceRace = [completed, await Post(m, revisePath, reviseBody)];
        }
        else sourceRace = await Task.WhenAll(Post(m, pathDelivery + "/complete", completeBody, completeKey), Post(m, revisePath, reviseBody));
        var delivered = (int)sourceRace[0].StatusCode == 200;
        Check(delivered ? (int)sourceRace[1].StatusCode == 409 : (int)sourceRace[0].StatusCode == 409 && (int)sourceRace[1].StatusCode == 201,
            "completion/revision serialization");
        await using var verify = new AutoCare360DbContext(options, new TenantScope(north.Id));
        var savedDelivery = await verify.Set<AutoCare360.Domain.Delivery.VehicleDelivery>().SingleAsync();
        var savedEstimate = await verify.Set<Estimate>().SingleAsync();
        Check(delivered ? savedDelivery.State == AutoCare360.Domain.Delivery.DeliveryState.Completed && savedEstimate.Status == EstimateStatus.Approved
            : savedDelivery.State == AutoCare360.Domain.Delivery.DeliveryState.Ready && savedEstimate.Status == EstimateStatus.Draft, "source race persisted state");
        Check(await verify.Set<AutoCare360.Domain.Delivery.DeliveryEvent>().CountAsync() == (delivered ? 2 : 1), "source race audit");
        Console.WriteLine("PASS: guarded delivery/source validation. Retained " + catalog); return 0;
    }
    HttpResponseMessage[] race;
    if (args.Contains("--complete-first"))
        race = [await Post(m, pathDelivery + "/complete", completeBody, completeKey),
            await Post(reverse, ip + "/payments/reverse", reverseBody)];
    else if (args.Contains("--reverse-first"))
    {
        var reversed = await Post(reverse, ip + "/payments/reverse", reverseBody);
        race = [await Post(m, pathDelivery + "/complete", completeBody, completeKey), reversed];
    }
    else race = await Task.WhenAll(Post(m, pathDelivery + "/complete", completeBody, completeKey),
        Post(reverse, ip + "/payments/reverse", reverseBody));
    Check(race.Count(r => (int)r.StatusCode == 200) == 1 && race.Count(r => (int)r.StatusCode == 409) == 1, "completion/reversal serialization");
    if ((int)race[0].StatusCode == 200)
    {
        var completed = await Read(race[0]);
        await Expect(await Post(m, pathDelivery + "/complete", completeBody, completeKey), 200);
        await Expect(await Post(m, pathDelivery + "/cancel", new { version = IV(completed), reason = "Synthetic" }), 409);
    }
    else
    {
        await Expect(await Post(m, pathDelivery + "/complete", completeBody, completeKey), 409);
        var cancelled = await Post(m, pathDelivery + "/cancel", new { version = IV(delivery), reason = "Source changed" });
        await Expect(cancelled, 200);
    }
    await using (var db = new AutoCare360DbContext(options, new TenantScope(north.Id)))
    {
        var saved = await db.Set<AutoCare360.Domain.Delivery.VehicleDelivery>().SingleAsync();
        var invoiceState = await db.Set<AutoCare360.Domain.Billing.Invoice>().SingleAsync();
        Check(saved.State == AutoCare360.Domain.Delivery.DeliveryState.Completed ? invoiceState.Outstanding == 0 : invoiceState.Outstanding > 0, "atomic readiness");
        Check(await db.Set<AutoCare360.Domain.Delivery.DeliveryEvent>().CountAsync() == 2, "delivery audit");
    }
    Console.WriteLine("PASS: guarded delivery SQL validation. Retained " + catalog); return 0;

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
