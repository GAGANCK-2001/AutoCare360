using System.Diagnostics;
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

if (args.Length != 1 || args[0] != "--create-fresh") { Console.Error.WriteLine("Use --create-fresh."); return 1; }
var catalog = "AutoCare360_AC004F_Followup_" + Guid.NewGuid().ToString("N");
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
    var root = Directory.CreateTempSubdirectory("ac013b-validation-").FullName;
    await using var host = new ApiHost(root, cert, 55546, "Test", true, database: catalog, serveAngular: true);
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
    var customer2 = new Customer(south.Id, "Synthetic", "South", "south@example.test", "555-0102");
    var vehicle2 = new Vehicle(south.Id, customer2.Id, "SYNTH-S", "Synthetic", "Car", 2024);
    await using (var db = new AutoCare360DbContext(options, new TenantScope(north.Id)))
    { db.AddRange(north, workshop, admin.Account, tech.Account, manager.Account, reviewer.Account, stock.Account, accountant.Account); await db.SaveChangesAsync(); }
    await using (var db = new AutoCare360DbContext(options, new TenantScope(south.Id)))
    { db.AddRange(south, other.Account, foreignOfficer.Account, foreignManager.Account, foreignAccountant.Account, customer2, vehicle2); await db.SaveChangesAsync(); }

    using var a = await Login(host, north, admin);
    using var b = await Login(host, south, other);
    using var t = await Login(host, north, tech);
    phase = "customer and vehicle registration";
    var customerResponse = await a.OperateAsync(HttpMethod.Post, "/api/v1/customers",
        new { firstName = "Synthetic", lastName = "North", email = "north@example.test", phoneNumber = "555-0101" });
    await Expect(customerResponse, 201);
    var customerId = (await Read(customerResponse)).GetProperty("id").GetGuid();
    var vehicleResponse = await a.OperateAsync(HttpMethod.Post, "/api/v1/vehicles",
        new { customerId, registrationNumber = "SYNTH-N", make = "Synthetic", model = "Car", year = 2024 });
    await Expect(vehicleResponse, 201);
    var vehicleId = (await Read(vehicleResponse)).GetProperty("id").GetGuid();
    await Expect(await a.Raw("/api/v1/customers/" + customerId), 200);
    await Expect(await a.Raw("/api/v1/vehicles/" + vehicleId), 200);
    const string route = "/api/v1/service-requests";
    phase = "estimate conversion";
    async Task<JsonElement> Source()
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, route) { Content = JsonContent.Create(new {
            customerId = customerId, vehicleId = vehicleId, type = "Diagnostic", source = "WalkIn", priority = "High",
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
    async Task<long> WorkChangeNumber()
    {
        await using var sql = new SqlConnection(cs);
        await sql.OpenAsync(); await Guard.Verify(sql, catalog);
        await using var cmd = sql.CreateCommand();
        cmd.CommandText = "SELECT ChangeNumber FROM WorkExecutions WHERE TenantId=@tenant AND Id=@id";
        cmd.Parameters.AddWithValue("@tenant", north.Id); cmd.Parameters.AddWithValue("@id", id);
        return (long)(await cmd.ExecuteScalarAsync() ?? throw new CheckFailure("work row missing"));
    }
    var beforeStale = await WorkChangeNumber();
    await Expect(await Post(t, path + "/pause", new { version = oldVersion, reason = "Stale" }), 409);
    Check(await WorkChangeNumber() == beforeStale, "stale write changed work");
    var beforeDenied = await WorkChangeNumber();
    await Expect(await Post(t, path + "/inspect-approve", new { version = Version(detail) }), 403);
    Check(await WorkChangeNumber() == beforeDenied, "denied role changed work");
    using var foreignWorkManager = await Login(host, south, foreignManager);
    await Expect(await Post(foreignWorkManager, path + "/pause", new { version = Version(detail), reason = "Synthetic" }), 404);
    Check(await WorkChangeNumber() == beforeDenied, "foreign tenant changed work");
    await Expect(await Post(t, path + "/request-completion", new { version = Version(detail) }), 409);
    Check(await WorkChangeNumber() == beforeDenied, "incomplete task changed work");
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
    await using (var unpaidDb = new AutoCare360DbContext(options, new TenantScope(north.Id)))
    {
        var invoiceIdBefore = issued.GetProperty("id").GetGuid();
        var beforeInvoice = await unpaidDb.Set<AutoCare360.Domain.Billing.Invoice>().AsNoTracking()
            .Where(x => x.Id == invoiceIdBefore).Select(x => new { x.Allocated, x.Total, x.State }).SingleAsync();
        var beforeCount = await unpaidDb.Set<AutoCare360.Domain.Delivery.VehicleDelivery>().CountAsync(x => x.OrderId == orderId);
        await Expect(await Post(m, deliveries, new { orderId, sourceVersion = new string('A', 64) }), 409);
        var afterInvoice = await unpaidDb.Set<AutoCare360.Domain.Billing.Invoice>().AsNoTracking()
            .Where(x => x.Id == invoiceIdBefore).Select(x => new { x.Allocated, x.Total, x.State }).SingleAsync();
        Check(beforeInvoice.Equals(afterInvoice) && beforeCount == await unpaidDb.Set<AutoCare360.Domain.Delivery.VehicleDelivery>().CountAsync(x => x.OrderId == orderId),
            "unpaid rejection changed invoice or delivery count");
    }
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
    var syntheticClaim = new AutoCare360.Domain.Claims.InsuranceClaim(north.Id, orderId, 1,
        "Synthetic pending claim", DateOnly.FromDateTime(DateTime.UtcNow), "SYNTH", DateTime.UtcNow);
    syntheticClaim.Bind(eid, revision);
    await using (var claimDb = new AutoCare360DbContext(options, new TenantScope(north.Id)))
    { claimDb.Add(syntheticClaim); await claimDb.SaveChangesAsync(); }
    var blockedByClaim = await Read(await m.Raw(deliveries + "/eligible"));
    Check(!blockedByClaim.GetProperty("items").EnumerateArray().Any(x => x.GetProperty("orderId").GetGuid() == orderId), "pending claim eligible");
    await using (var claimDb = new AutoCare360DbContext(options, new TenantScope(north.Id)))
    {
        var beforeClaim = await claimDb.Set<AutoCare360.Domain.Claims.InsuranceClaim>().AsNoTracking()
            .Where(x => x.Id == syntheticClaim.Id).Select(x => x.Status).SingleAsync();
        var beforeDeliveries = await claimDb.Set<AutoCare360.Domain.Delivery.VehicleDelivery>().CountAsync(x => x.OrderId == orderId);
        await Expect(await Post(m, deliveries, new { orderId, sourceVersion = ready.GetProperty("version").GetString() }), 409);
        var afterClaim = await claimDb.Set<AutoCare360.Domain.Claims.InsuranceClaim>().AsNoTracking()
            .Where(x => x.Id == syntheticClaim.Id).Select(x => x.Status).SingleAsync();
        Check(beforeClaim == afterClaim && beforeDeliveries == await claimDb.Set<AutoCare360.Domain.Delivery.VehicleDelivery>().CountAsync(x => x.OrderId == orderId),
            "pending claim rejection changed claim or delivery count");
    }
    async Task SetSyntheticClaimStatus(int status)
    {
        await using var sql = new SqlConnection(cs);
        await sql.OpenAsync(); await Guard.Verify(sql, catalog);
        await using var cmd = sql.CreateCommand();
        cmd.CommandText = "UPDATE InsuranceClaims SET Status=@status WHERE TenantId=@tenant AND Id=@id";
        cmd.Parameters.AddWithValue("@status", status); cmd.Parameters.AddWithValue("@tenant", north.Id);
        cmd.Parameters.AddWithValue("@id", syntheticClaim.Id);
        Check(await cmd.ExecuteNonQueryAsync() == 1, "synthetic claim scope");
    }
    await SetSyntheticClaimStatus((int)AutoCare360.Domain.Claims.InsuranceClaimStatus.Closed);
    var prepareBody = new { orderId, sourceVersion = ready.GetProperty("version").GetString() };
    await Expect(await Post(m, deliveries, new { orderId, sourceVersion = new string('A', 64) }), 409);
    await Expect(await m.Raw(deliveries + "/not-a-guid"), 404);
    var key = Guid.NewGuid().ToString("N");
    var prepares = await Task.WhenAll(Post(m, deliveries, prepareBody, key), Post(m, deliveries, prepareBody, key));
    foreach (var response in prepares) await Expect(response, 200);
    var delivery = await Read(prepares[0]); var did = delivery.GetProperty("id").GetGuid();
    Check((await Read(prepares[1])).GetProperty("id").GetGuid() == did, "prepare replay");
    await Expect(await Post(m, deliveries, prepareBody), 409);
    await using (var duplicateDb = new AutoCare360DbContext(options, new TenantScope(north.Id)))
    {
        Check(await duplicateDb.Set<AutoCare360.Domain.Delivery.VehicleDelivery>().CountAsync(x => x.OrderId == orderId) == 1,
            "duplicate submission changed delivery count");
    }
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
    var completed = await Post(m, pathDelivery + "/complete", completeBody, completeKey);
    await Expect(completed, 200);
    var completedRow = await Read(completed);
    await Expect(await Post(m, pathDelivery + "/complete", completeBody, completeKey), 200);
    await Expect(await Post(m, pathDelivery + "/cancel", new { version = IV(completedRow), reason = "Synthetic" }), 409);
    const string history = "/api/v1/vehicles/";
    var historyPath = history + vehicleId + "/service-history";
    var historyResponse = await m.Raw(historyPath);
    await Expect(historyResponse, 200);
    var page = await Read(historyResponse);
    Check(page.GetProperty("totalCount").GetInt64() == 1, "history count");
    var visit = page.GetProperty("items")[0];
    Check(visit.EnumerateObject().Select(x => x.Name).Order().SequenceEqual(
        new[] { "deliveryId", "completedAtUtc", "orderId", "executionId", "estimateId", "revisionId", "invoiceId" }.Order()), "minimal history");
    Check(visit.GetProperty("deliveryId").GetGuid() == did && visit.GetProperty("revisionId").GetGuid() == revision, "exact history binding");
    var beyond = await Read(await m.Raw(historyPath + "?pageNumber=2147483647&pageSize=100"));
    Check(beyond.GetProperty("totalCount").GetInt64() == 1 && beyond.GetProperty("items").GetArrayLength() == 0, "large offset");
    await Expect(await m.Raw(historyPath + "?pageNumber=0"), 400);
    await Expect(await t.Raw(historyPath), 403);
    await Expect(await foreign.Raw(historyPath), 404);
    await Expect(await foreign.Raw(history + Guid.NewGuid() + "/service-history"), 404);
    await Expect(await m.Raw(history + vehicle2.Id + "/service-history"), 404);
    await Expect(await m.Raw(history + Guid.NewGuid() + "/service-history"), 404);
    phase = "real browser workspace reads";
    var browserStart = new ProcessStartInfo("node")
    {
        WorkingDirectory = Path.GetFullPath("src/AutoCare360.Web"), UseShellExecute = false,
        CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
    };
    browserStart.ArgumentList.Add(Path.GetFullPath("tests/Integration/ServiceHistory/workspace-browser.mjs"));
    browserStart.Environment["AC014_TENANT"] = north.Code;
    browserStart.Environment["AC014_LOGIN"] = manager.Account.UserLogin;
    browserStart.Environment["AC014_PASSWORD"] = manager.Password;
    browserStart.Environment["AC014_DELIVERY"] = did.ToString();
    browserStart.Environment["AC014_TECH_ID"] = tech.Account.Id.ToString();
    browserStart.Environment["AC014_TECH_LOGIN"] = tech.Account.UserLogin;
    browserStart.Environment["AC014_TECH_PASSWORD"] = tech.Password;
    browserStart.Environment["AC014_PART_ID"] = partId.ToString();
    browserStart.Environment["AC014_ACCOUNTANT_LOGIN"] = accountant.Account.UserLogin;
    browserStart.Environment["AC014_ACCOUNTANT_PASSWORD"] = accountant.Password;
    using (var browserProcess = Process.Start(browserStart) ?? throw new CheckFailure("browser failed to start"))
    {
        var output = browserProcess.StandardOutput.ReadToEndAsync();
        var error = browserProcess.StandardError.ReadToEndAsync();
        await browserProcess.WaitForExitAsync();
        if (browserProcess.ExitCode != 0)
        {
            Console.Error.WriteLine(await error);
            throw new CheckFailure("real workspace browser failed");
        }
        Console.Write(await output);
    }
    // Mutate only this run's synthetic source rows, restoring each value after the read.
    // Guard the actual connection again before every write.
    async Task ExcludeWhen(string update, Guid resource, object invalid, object original)
    {
        await using var sql = new SqlConnection(cs);
        await sql.OpenAsync(); await Guard.Verify(sql, catalog);
        async Task Set(object value)
        {
            await using var cmd = sql.CreateCommand();
            cmd.CommandText = update;
            cmd.Parameters.AddWithValue("@value", value);
            cmd.Parameters.AddWithValue("@id", resource);
            cmd.Parameters.AddWithValue("@tenant", north.Id);
            Check(await cmd.ExecuteNonQueryAsync() == 1, "synthetic source scope");
        }
        await Set(invalid);
        try
        {
            var response = await m.Raw(historyPath);
            await Expect(response, 200);
            var excluded = await Read(response);
            Check(excluded.GetProperty("totalCount").GetInt64() == 0 &&
                excluded.GetProperty("items").GetArrayLength() == 0, "inconsistent source excluded");
        }
        finally { await Set(original); }
    }
    await ExcludeWhen("UPDATE VehicleDeliveries SET State=@value WHERE TenantId=@tenant AND Id=@id", did, "Ready", "Completed");
    await ExcludeWhen("UPDATE VehicleDeliveries SET InspectionSequence=@value WHERE TenantId=@tenant AND Id=@id", did, -1L,
        await InspectionSequence());
    async Task<long> InspectionSequence()
    {
        await using var sql = new SqlConnection(cs);
        await sql.OpenAsync(); await Guard.Verify(sql, catalog);
        await using var cmd = sql.CreateCommand();
        cmd.CommandText = "SELECT InspectionSequence FROM VehicleDeliveries WHERE TenantId=@tenant AND Id=@id";
        cmd.Parameters.AddWithValue("@tenant", north.Id); cmd.Parameters.AddWithValue("@id", did);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }
    await ExcludeWhen("UPDATE WorkExecutions SET State=@value WHERE TenantId=@tenant AND Id=@id",
        ready.GetProperty("executionId").GetGuid(), 0, (int)AutoCare360.Domain.WorkExecution.ExecutionState.Closed);
    await ExcludeWhen("UPDATE Estimates SET Status=@value WHERE TenantId=@tenant AND Id=@id",
        eid, 0, (int)EstimateStatus.Approved);
    await ExcludeWhen("UPDATE BillingInvoices SET State=@value WHERE TenantId=@tenant AND Id=@id",
        issued.GetProperty("id").GetGuid(), "Draft", "Issued");
    await ExcludeWhen("UPDATE BillingInvoices SET Allocated=@value WHERE TenantId=@tenant AND Id=@id",
        issued.GetProperty("id").GetGuid(), 0m, issued.GetProperty("total").GetDecimal());
    string originalSnapshot;
    await using (var sql = new SqlConnection(cs))
    {
        await sql.OpenAsync(); await Guard.Verify(sql, catalog);
        await using var cmd = sql.CreateCommand();
        cmd.CommandText = "SELECT SnapshotJson FROM BillingInvoices WHERE TenantId=@tenant AND Id=@id";
        cmd.Parameters.AddWithValue("@tenant", north.Id);
        cmd.Parameters.AddWithValue("@id", issued.GetProperty("id").GetGuid());
        originalSnapshot = (string)(await cmd.ExecuteScalarAsync())!;
    }
    await ExcludeWhen("UPDATE BillingInvoices SET SnapshotJson=@value WHERE TenantId=@tenant AND Id=@id",
        issued.GetProperty("id").GetGuid(), "invalid-json", originalSnapshot);
    // Exercise exact source binding and settlement using only IDs created above.
    // Each mutation is restored by ExcludeWhen even when the read fails.
    var executionId = ready.GetProperty("executionId").GetGuid();
    await ExcludeWhen("UPDATE Estimates SET CurrentSequence=@value WHERE TenantId=@tenant AND Id=@id",
        eid, -1, 1);
    await ExcludeWhen("UPDATE BillingPayments SET Amount=@value WHERE TenantId=@tenant AND Id=@id",
        paymentId, 0m, issued.GetProperty("total").GetDecimal());
    async Task<Guid> SourceId(string sqlText, Guid resource)
    {
        await using var sql = new SqlConnection(cs);
        await sql.OpenAsync(); await Guard.Verify(sql, catalog);
        await using var cmd = sql.CreateCommand();
        cmd.CommandText = sqlText;
        cmd.Parameters.AddWithValue("@tenant", north.Id);
        cmd.Parameters.AddWithValue("@id", resource);
        return (Guid)(await cmd.ExecuteScalarAsync() ?? throw new CheckFailure("synthetic source missing"));
    }
    var approvalEvent = await SourceId(
        "SELECT Id FROM EstimateEvents WHERE TenantId=@tenant AND EstimateId=@id AND Action='approve'", eid);
    await ExcludeWhen("UPDATE EstimateEvents SET Action=@value WHERE TenantId=@tenant AND Id=@id",
        approvalEvent, "synthetic-invalid", "approve");
    var inspectionEvent = await SourceId(
        "SELECT Id FROM WorkEvents WHERE TenantId=@tenant AND ExecutionId=@id AND Action='inspect-approve'", executionId);
    await ExcludeWhen("UPDATE WorkEvents SET Action=@value WHERE TenantId=@tenant AND Id=@id",
        inspectionEvent, "synthetic-invalid", "inspect-approve");
    await ExcludeWhen("UPDATE WorkEvents SET ActorId=@value WHERE TenantId=@tenant AND Id=@id",
        inspectionEvent, tech.Account.Id,
        await SourceId("SELECT ActorId FROM WorkEvents WHERE TenantId=@tenant AND Id=@id", inspectionEvent));
    // Reuse only this run's synthetic claim to test history exclusion.
    await SetSyntheticClaimStatus((int)AutoCare360.Domain.Claims.InsuranceClaimStatus.Draft);
    var pendingClaimHistory = await Read(await m.Raw(historyPath));
    Check(pendingClaimHistory.GetProperty("totalCount").GetInt64() == 0 &&
        pendingClaimHistory.GetProperty("items").GetArrayLength() == 0, "pending claim excludes visit");
    var empty = await Read(await foreign.Raw(history + vehicle2.Id + "/service-history"));
    Check(empty.GetProperty("totalCount").GetInt64() == 0 && empty.GetProperty("items").GetArrayLength() == 0, "empty history");
    await using (var db = new AutoCare360DbContext(options, new TenantScope(north.Id)))
    {
        var saved = await db.Set<AutoCare360.Domain.Delivery.VehicleDelivery>().SingleAsync(x => x.Id == did);
        var invoiceState = await db.Set<AutoCare360.Domain.Billing.Invoice>().SingleAsync(x => x.Id == issued.GetProperty("id").GetGuid());
        Check(saved.State == AutoCare360.Domain.Delivery.DeliveryState.Completed ? invoiceState.Outstanding == 0 : invoiceState.Outstanding > 0, "atomic readiness");
        Check(await db.Set<AutoCare360.Domain.Delivery.DeliveryEvent>().CountAsync(x => x.DeliveryId == did) == 2, "delivery audit");
    }
    Console.WriteLine("PASS: guarded service history SQL validation. Retained " + catalog); return 0;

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
