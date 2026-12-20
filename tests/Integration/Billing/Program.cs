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
var catalog = "AutoCare360_AC011C_Integration_" + Guid.NewGuid().ToString("N");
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
    var root = Directory.CreateTempSubdirectory("ac011c-validation-").FullName;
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
    { db.AddRange(south, other.Account, foreignOfficer.Account, foreignAccountant.Account, customer2, vehicle2); await db.SaveChangesAsync(); }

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
    detail = await Act(m, "close", new { version = Version(detail), reason = "Synthetic close" });
    phase = "billing";
    using var pay = await Login(host, north, accountant);
    using var foreign = await Login(host, south, foreignAccountant);
    const string invoices = "/api/v1/invoices";
    var eligible = await Read(await m.Raw("/api/v1/billing/eligible-orders"));
    var candidate = eligible.GetProperty("items").EnumerateArray().Single(x => x.GetProperty("orderId").GetGuid() == orderId);
    var createBody = new { revisionId = revision, executionVersion = candidate.GetProperty("executionVersion").GetString() };
    var invoicePath = "/api/v1/repair-orders/" + orderId + "/invoices";
    var key = Guid.NewGuid().ToString("N");
    var creates = await Task.WhenAll(Post(m, invoicePath, createBody, key), Post(m, invoicePath, createBody, key));
    foreach (var r in creates) await Expect(r, 200);
    var invoice = await Read(creates[0]); var invoiceId = invoice.GetProperty("id").GetGuid();
    Check((await Read(creates[1])).GetProperty("id").GetGuid() == invoiceId, "invoice replay");
    await Expect(await Post(m, invoicePath, createBody), 409);
    await Expect(await foreign.Raw(invoices + "/" + invoiceId), 404);
    var ip = invoices + "/" + invoiceId;
    string IV(JsonElement x) => x.GetProperty("version").GetString()!;
    var snapshot = invoice.GetProperty("snapshot").GetRawText();
    Check(invoice.GetProperty("snapshot").GetProperty("revisionId").GetGuid() == revision, "revision mapping");
    Check(invoice.GetProperty("snapshot").GetProperty("lines")[0].GetProperty("issueIds").GetArrayLength() == 1, "stock mapping");
    var issueKey = Guid.NewGuid().ToString("N");
    var otherIssueKey = Guid.NewGuid().ToString("N");
    var issueBody = new { version = IV(invoice) };
    var issueRace = await Task.WhenAll(Post(m, ip + "/issue", issueBody, issueKey), Post(m, ip + "/issue", issueBody, otherIssueKey));
    Check(issueRace.Count(r => (int)r.StatusCode == 200) == 1 && issueRace.Count(r => (int)r.StatusCode == 409) == 1, "concurrent issue");
    var issuedRow = await Read(issueRace.Single(r => (int)r.StatusCode == 200));
    var winnerKey = (int)issueRace[0].StatusCode == 200 ? issueKey : otherIssueKey;
    var issueReplay = await Post(m, ip + "/issue", issueBody, winnerKey); await Expect(issueReplay, 200);
    Check((await Read(issueReplay)).GetProperty("number").GetString() == issuedRow.GetProperty("number").GetString(), "issue replay number");
    Check(issuedRow.GetProperty("snapshot").GetRawText() == snapshot, "snapshot frozen");
    await Expect(await Post(m, ip + "/issue", new { version = IV(invoice) }), 409);
    var paymentBody = new { version = IV(issuedRow), amount = 10m, currency = "USD", reference = "SYNTH-" + Guid.NewGuid().ToString("N"), method = "Cash", receivedAtUtc = DateTime.UtcNow };
    var paymentKey = Guid.NewGuid().ToString("N");
    var payments = await Task.WhenAll(Post(pay, ip + "/payments", paymentBody, paymentKey), Post(pay, ip + "/payments", paymentBody, paymentKey));
    foreach (var r in payments) await Expect(r, 200);
    var paid = await Read(payments[0]);
    Check(paid.GetProperty("allocated").GetDecimal() == 10m && paid.GetProperty("outstanding").GetDecimal() == issuedRow.GetProperty("total").GetDecimal() - 10m, "partial balance");
    await Expect(await Post(pay, ip + "/payments", new { version = IV(paid), amount = 999m, currency = "USD", reference = "SYNTH-EXCESS", method = "Cash", receivedAtUtc = paymentBody.receivedAtUtc }), 409);
    var secondPayment = await Post(pay, ip + "/payments", new { version = IV(paid), amount = 5m, currency = "USD", reference = "SYNTH-SECOND", method = "Cash", receivedAtUtc = paymentBody.receivedAtUtc });
    await Expect(secondPayment, 200); var twicePaid = await Read(secondPayment);
    Check(twicePaid.GetProperty("allocated").GetDecimal() == 15m, "multiple allocations");
    await Expect(await Post(pay, ip + "/payments", new { version = IV(issuedRow), amount = 11m, currency = "USD", reference = paymentBody.reference, method = "Cash", receivedAtUtc = paymentBody.receivedAtUtc }, paymentKey), 409);
    var paymentList = await Read(await pay.Raw(ip + "/payments"));
    var paymentId = paymentList[0].GetProperty("id").GetGuid();
    await Expect(await Post(pay, ip + "/payments/reverse", new { version = IV(twicePaid), paymentId, reason = "Synthetic correction" }), 409);
    // A second accountant is required for reversal.
    var second = Employee(north, "accountant");
    await using (var db = new AutoCare360DbContext(options, new TenantScope(north.Id)))
    { db.Add(second.Account); await db.SaveChangesAsync(); }
    using var reverse = await Login(host, north, second);
    var reverseKey = Guid.NewGuid().ToString("N");
    var reverseBody = new { version = IV(twicePaid), paymentId, reason = "Synthetic correction" };
    var reversed = await Post(reverse, ip + "/payments/reverse", reverseBody, reverseKey); await Expect(reversed, 200);
    var reversedRow = await Read(reversed);
    await Expect(await Post(reverse, ip + "/payments/reverse", reverseBody, reverseKey), 200);
    await Expect(await Post(reverse, ip + "/payments/reverse", new { version = IV(reversedRow), paymentId, reason = "Synthetic correction" }), 409);
    await using (var db = new AutoCare360DbContext(options, new TenantScope(north.Id)))
    {
        Check(await db.Set<AutoCare360.Domain.Billing.Invoice>().CountAsync() == 1, "unique invoice");
        var saved = await db.Set<AutoCare360.Domain.Billing.Invoice>().SingleAsync();
        Check(saved.Snapshot().RevisionId == revision && saved.Total == issuedRow.GetProperty("total").GetDecimal() &&
            saved.Allocated == 5m && saved.Number == 1, "financial state");
        Check(await db.Set<AutoCare360.Domain.Billing.Payment>().CountAsync() == 2, "payment replay");
        Check(await db.Set<AutoCare360.Domain.Billing.PaymentReversal>().CountAsync() == 1, "reversal");
        Check(await db.Set<AutoCare360.Domain.Billing.InvoiceSourceLink>().CountAsync() == 2, "source links");
        Check(await db.Set<AutoCare360.Domain.Billing.BillingEvent>().CountAsync() == 5, "audit");
    }
    Console.WriteLine("PASS: guarded billing SQL validation. Retained " + catalog); return 0;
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
