using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using AutoCare360.Domain.Customers;
using AutoCare360.Domain.Service;
using AutoCare360.Domain.Users;
using AutoCare360.Domain.Vehicles;
using AutoCare360.Infrastructure.Persistence;
using AutoCare360.Infrastructure.Security;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

if (args is not ["--create-fresh"]) { Console.Error.WriteLine("Explicit --create-fresh required."); return 1; }
var catalog = "AutoCare360_AC006B_Integration_" + Guid.NewGuid().ToString("N");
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
    var north = new Tenant("AC006B-N-" + Guid.NewGuid().ToString("N"), "Synthetic North");
    var south = new Tenant("AC006B-S-" + Guid.NewGuid().ToString("N"), "Synthetic South");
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
    async Task<JsonElement> CreateCheckedIn(bool checkIn = true)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, route)
        {
            Content = JsonContent.Create(new { customerId = customer.Id, vehicleId = vehicle.Id,
                type = "Diagnostic", source = "WalkIn", priority = "High", reportedConcerns = "Synthetic warning",
                items = new[] { "Inspect" }, notes = "Synthetic note", odometer = 42, odometerUnit = "Km" })
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));
        request.Headers.TryAddWithoutValidation("X-XSRF-TOKEN", a.Xsrf);
        var created = await a.Send(request); await Expect(created, 201);
        var row = await Read(created);
        if (!checkIn) return row;
        var checkin = await a.OperateAsync(HttpMethod.Post, route + "/" + row.GetProperty("id").GetGuid() + "/check-in",
            new { version = row.GetProperty("version").GetString() });
        await Expect(checkin, 200); return await Read(checkin);
    }
    async Task<HttpResponseMessage> Convert(Browser browser, Guid id, string version, string key)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, route + "/" + id + "/convert")
            { Content = JsonContent.Create(new { version }) };
        req.Headers.Add("Idempotency-Key", key);
        if (browser.Xsrf.Length > 0) req.Headers.TryAddWithoutValidation("X-XSRF-TOKEN", browser.Xsrf);
        return await browser.Send(req);
    }
    phase = "conversion";
    var source = await CreateCheckedIn();
    var id = source.GetProperty("id").GetGuid();
    var version = source.GetProperty("version").GetString()!;
    var key = Guid.NewGuid().ToString("N");
    var notCheckedIn = await CreateCheckedIn(false);
    await Expect(await Convert(a, notCheckedIn.GetProperty("id").GetGuid(), notCheckedIn.GetProperty("version").GetString()!, Guid.NewGuid().ToString("N")), 409);
    await Expect(await Convert(t, id, version, key), 403);
    await Expect(await Convert(b, id, version, key), 404);
    await Expect(await Convert(a, id, version, "short"), 400);
    await Expect(await Convert(a, id, "invalid", key), 400);
    var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Convert(a, id, version, key)));
    var ids = new List<Guid>();
    foreach (var response in results)
    {
        await Expect(response, 201); var order = await Read(response);
        ids.Add(order.GetProperty("id").GetGuid());
        Check(response.Headers.Location is not null, "Location missing");
        Check(order.GetProperty("status").GetString() == "Open", "order status");
        Check(order.GetProperty("customerId").GetGuid() == customer.Id && order.GetProperty("vehicleId").GetGuid() == vehicle.Id, "ownership");
        Check(order.GetProperty("intake").GetProperty("odometer").GetInt32() == 42, "snapshot");
    }
    Check(ids.Distinct().Count() == 1, "duplicate replay");
    var orderId = ids[0];
    await Expect(await Convert(a, id, version, Guid.NewGuid().ToString("N")), 409);
    await Expect(await Convert(a, id, "AAAAAAAAAAA=", key), 409);
    await Expect(await t.Raw("/api/v1/repair-orders"), 403);
    await Expect(await t.Raw("/api/v1/repair-orders/" + orderId), 403);
    var foreignPage = await b.Raw("/api/v1/repair-orders?pageNumber=1&pageSize=1");
    await Expect(foreignPage, 200); Check((await Read(foreignPage)).GetProperty("totalCount").GetInt32() == 0, "tenant-scoped list");
    await Expect(await a.Raw("/api/v1/repair-orders/" + orderId), 200);
    await Expect(await b.Raw("/api/v1/repair-orders/" + orderId), 404);
    await Expect(await a.Raw("/api/v1/repair-orders?pageNumber=0"), 400);
    await Expect(await a.Raw("/api/v1/repair-orders?pageNumber=1&pageSize=10"), 200);
    var current = await a.Raw(route + "/" + id); await Expect(current, 200); var converted = await Read(current);
    Check(converted.GetProperty("status").GetString() == "Converted", "source status");
    await Expect(await a.OperateAsync(HttpMethod.Post, route + "/" + id + "/cancel",
        new { version = converted.GetProperty("version").GetString(), reason = "Synthetic" }), 409);
    await Expect(await a.OperateAsync(HttpMethod.Delete, "/api/v1/customers/" + customer.Id), 409);
    await Expect(await a.OperateAsync(HttpMethod.Delete, "/api/v1/vehicles/" + vehicle.Id), 409);
    phase = "concurrent distinct keys";
    var second = await CreateCheckedIn(); var secondId = second.GetProperty("id").GetGuid();
    var secondVersion = second.GetProperty("version").GetString()!;
    await Expect(await Convert(a, secondId, secondVersion, key), 409);
    await Expect(await Convert(a, secondId, version, Guid.NewGuid().ToString("N")), 409);
    var races = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Convert(a, secondId, secondVersion, Guid.NewGuid().ToString("N"))));
    Check(races.Count(r => (int)r.StatusCode == 201) == 1 && races.Count(r => (int)r.StatusCode == 409) == 3, "concurrent conversion");
    foreach (var response in races) response.Dispose();
    phase = "rollback";
    var rollbackSource = await CreateCheckedIn();
    var rollbackId = rollbackSource.GetProperty("id").GetGuid();
    var rollbackVersion = rollbackSource.GetProperty("version").GetString()!;
    var rollbackKey = Guid.NewGuid().ToString("N");
    await using (var db = new AutoCare360DbContext(options, new TenantScope(north.Id)))
    {
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var repository = new AutoCare360.Infrastructure.Persistence.Repositories.RepairOrderRepository(db, new TenantScope(north.Id), TimeProvider.System);
        await repository.ConvertAsync(rollbackId, rollbackVersion, rollbackKey, admin.Account.Id, default);
        // Simulate a failure after both saves but before the protected boundary commits.
        await tx.RollbackAsync();
    }
    await using (var db = new AutoCare360DbContext(options, new TenantScope(north.Id)))
    {
        Check(await db.ServiceRequests.Where(x => x.Id == rollbackId).Select(x => x.Status).SingleAsync() == ServiceRequestStatus.CheckedIn, "rollback source");
        Check(!await db.Set<RepairOrder>().AnyAsync(x => x.TenantId == north.Id && x.SourceRequestId == rollbackId), "rollback order");
        Check(!await db.Set<ConversionReplay>().AnyAsync(x => x.TenantId == north.Id && x.Key == rollbackKey), "rollback replay");
        Check(!await db.Set<RequestHistory>().AnyAsync(x => x.TenantId == north.Id && x.RequestId == rollbackId && x.Action == "Converted"), "rollback history");
    }
    phase = "SQL relationship constraint";
    await using (var sql = new SqlConnection(cs))
    {
        await sql.OpenAsync(); await Guard.Verify(sql, catalog);
        await using var tx = (SqlTransaction)await sql.BeginTransactionAsync();
        await using var cmd = sql.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO RepairOrders (Id,TenantId,SourceRequestId,SourceRequestNumber,CustomerId,VehicleId,CreatedById,Number,Status,Type,Source,Priority,ReportedConcerns,CreatedAtUtc) SELECT @id,@tenant,SourceRequestId,SourceRequestNumber,CustomerId,VehicleId,@actor,999999,Status,Type,Source,Priority,ReportedConcerns,CreatedAtUtc FROM RepairOrders WHERE Id=@order";
        cmd.Parameters.AddWithValue("@id", Guid.NewGuid()); cmd.Parameters.AddWithValue("@tenant", south.Id);
        cmd.Parameters.AddWithValue("@actor", other.Account.Id); cmd.Parameters.AddWithValue("@order", orderId);
        var rejected = false;
        try { await cmd.ExecuteNonQueryAsync(); }
        catch (SqlException e) when (e.Number == 547 && e.Message.Contains("FK_RepairOrders_ServiceRequests_TenantId_SourceRequestId_CustomerId_VehicleId", StringComparison.Ordinal)) { rejected = true; }
        await tx.RollbackAsync(); Check(rejected, "cross-tenant SQL foreign key");
    }
    phase = "duplicate source SQL constraint";
    await using (var sql = new SqlConnection(cs))
    {
        await sql.OpenAsync(); await Guard.Verify(sql, catalog);
        await using var tx = (SqlTransaction)await sql.BeginTransactionAsync();
        await using var cmd = sql.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO RepairOrders (Id,TenantId,SourceRequestId,SourceRequestNumber,CustomerId,VehicleId,CreatedById,Number,Status,Type,Source,Priority,ReportedConcerns,CreatedAtUtc) SELECT @id,TenantId,SourceRequestId,SourceRequestNumber,CustomerId,VehicleId,CreatedById,999999,Status,Type,Source,Priority,ReportedConcerns,CreatedAtUtc FROM RepairOrders WHERE Id=@order";
        cmd.Parameters.AddWithValue("@id", Guid.NewGuid()); cmd.Parameters.AddWithValue("@order", orderId);
        var rejected = false;
        try { await cmd.ExecuteNonQueryAsync(); }
        catch (SqlException e) when (e.Number is 2601 or 2627 && e.Message.Contains("IX_RepairOrders_TenantId_SourceRequestId", StringComparison.Ordinal)) { rejected = true; }
        await tx.RollbackAsync(); Check(rejected, "unique source SQL constraint");
    }
    phase = "paged reads";
    var firstPage = await a.Raw("/api/v1/repair-orders?pageNumber=1&pageSize=1");
    var nextPage = await a.Raw("/api/v1/repair-orders?pageNumber=2&pageSize=1");
    var farPage = await a.Raw("/api/v1/repair-orders?pageNumber=2147483647&pageSize=100");
    await Expect(firstPage, 200); await Expect(nextPage, 200); await Expect(farPage, 200);
    var firstJson = await Read(firstPage); var nextJson = await Read(nextPage); var farJson = await Read(farPage);
    Check(firstJson.GetProperty("totalCount").GetInt32() == 2 && firstJson.GetProperty("hasNextPage").GetBoolean(), "first page metadata");
    Check(firstJson.GetProperty("items")[0].GetProperty("id").GetGuid() != nextJson.GetProperty("items")[0].GetProperty("id").GetGuid(), "distinct pages");
    Check(farJson.GetProperty("items").GetArrayLength() == 0 && farJson.GetProperty("totalCount").GetInt32() == 2, "large offset");
    phase = "persisted state";
    await using (var db = new AutoCare360DbContext(options, new TenantScope(north.Id)))
    {
        var orders = await db.Set<RepairOrder>().AsNoTracking().Where(x => x.TenantId == north.Id).ToListAsync();
        Check(orders.Count == 2 && orders.Select(x => x.Number).Distinct().Count() == 2, "unique numbers");
        Check(await db.Set<RequestHistory>().CountAsync(x => x.TenantId == north.Id && x.RequestId == id && x.Action == "Converted") == 1, "history");
        Check(await db.Set<ConversionReplay>().CountAsync(x => x.TenantId == north.Id) == 2, "replays");
        Check(await db.Set<RepairOrderItem>().CountAsync(x => x.TenantId == north.Id) == 2, "items");
    }
    Console.WriteLine("PASS: guarded SQL migration, tenant authorization, replay, concurrent conversion, snapshot, history and parent protection. Retained " + catalog);
    return 0;
}
catch (Exception e)
{
    Console.Error.WriteLine("FAILED " + phase + ": " + e.GetType().Name + (e is CheckFailure ? ": " + e.Message : e is SqlException s ? " SQL " + s.Number : ""));
    Console.Error.WriteLine("If created, retained database: " + catalog);
    return 1;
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
