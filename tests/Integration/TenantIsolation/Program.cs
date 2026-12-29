
using System.Data.Common;
using System.Security.Cryptography;
using System.Text.Json;
using AutoCare360.Domain.Users;
using AutoCare360.Infrastructure.Persistence;
using AutoCare360.Infrastructure.Persistence.Repositories;
using AutoCare360.Infrastructure.Security;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

const string previous = "20261219035349_AddEmployeeSessions";
const string current = "20261219043048_StageOperationalTenantOwnership";
const string customers = "/api/v1/customers";
const string vehicles = "/api/v1/vehicles";
var phase = "configuration";
try
{
    var catalog = HarnessTarget.Select(args);
    var connection = new SqlConnectionStringBuilder
    {
        DataSource = @".\SQLEXPRESS", InitialCatalog = catalog, IntegratedSecurity = true,
        Encrypt = true, TrustServerCertificate = true
    };
    var apiDll = Path.GetFullPath("src/AutoCare360.Api/bin/Release/net10.0/AutoCare360.Api.dll");
    Ensure(File.Exists(apiDll), "build the Release API and run from the repository root");

    phase = "create the isolated database";
    var masterSettings = new SqlConnectionStringBuilder(connection.ConnectionString) { InitialCatalog = "master" };
    await using (var master = new SqlConnection(masterSettings.ConnectionString))
    {
        await master.OpenAsync();
        await SqlGuard.VerifyAsync(master, "master");
        await using var exists = master.CreateCommand();
        exists.CommandText = "SELECT IIF(DB_ID(@name) IS NULL, 0, 1)";
        exists.Parameters.AddWithValue("@name", catalog);
        Ensure((int)(await exists.ExecuteScalarAsync())! == 0, "database already exists");
        await using var create = master.CreateCommand();
        create.CommandText = HarnessTarget.CreateStatement(catalog);
        await create.ExecuteNonQueryAsync();
    }
    var options = new DbContextOptionsBuilder<AutoCare360DbContext>().UseSqlServer(connection.ConnectionString)
        .AddInterceptors(new SqlGuard(catalog)).Options;

    phase = "baseline migration";
    await Migrate(previous);
    var north = new Tenant("AC004D-NORTH", "Synthetic North");
    var south = new Tenant("AC004D-SOUTH", "Synthetic South");
    // Seed only columns that existed at the historical baseline. Current EF entities
    // must not be saved until all migrations required by the current model are applied.
    phase = "baseline tenant fixtures";
    await Db(db => db.Database.ExecuteSqlInterpolatedAsync($"""
        INSERT dbo.Tenants (Id,Code,Name,IsActive,CreatedAtUtc)
        VALUES ({north.Id},{north.Code},{north.Name},1,{north.CreatedAtUtc}),
               ({south.Id},{south.Code},{south.Name},1,{south.CreatedAtUtc});
        """));
    phase = "baseline legacy fixtures";
    var mappedCustomer = Guid.NewGuid();
    var mappedVehicle = Guid.NewGuid();
    var unmappedCustomer = Guid.NewGuid();
    var unmappedVehicle = Guid.NewGuid();
    var legacyUser = Guid.NewGuid();
    await Db(async db => await db.Database.ExecuteSqlInterpolatedAsync($"""
        INSERT dbo.tblUser (Id,UserLogin,PasswordHash,TenantId,DisplayName,Role,IsActive,CreatedAtUtc)
        VALUES ({legacyUser},N'synthetic-legacy',N'unused-fixture',N'UNKNOWN',N'Synthetic Legacy',N'Administrator',0,SYSUTCDATETIME());
        INSERT dbo.Customers (Id,FirstName,LastName,Email,PhoneNumber,CreatedAtUtc)
        VALUES ({mappedCustomer},N'Mapped',N'Legacy',N'mapped@example.test',N'555-0100',SYSUTCDATETIME()),
               ({unmappedCustomer},N'Unmapped',N'Legacy',N'unmapped@example.test',N'555-0101',SYSUTCDATETIME());
        INSERT dbo.Vehicles (Id,CustomerId,RegistrationNumber,Make,Model,Year,CreatedAtUtc)
        VALUES ({mappedVehicle},{mappedCustomer},N'MAPPED-LEGACY',N'Synthetic',N'Fixture',2024,SYSUTCDATETIME()),
               ({unmappedVehicle},{unmappedCustomer},N'UNMAPPED-LEGACY',N'Synthetic',N'Fixture',2024,SYSUTCDATETIME());
        """));
    var fingerprints = await LegacyFingerprints();
    phase = "staged ownership migration";
    await Migrate(current);
    Ensure(Enumerable.SequenceEqual(fingerprints, await LegacyFingerprints()), "staging preserved legacy values and identifiers");
    Ensure(await Scalar<int>("SELECT COUNT(*) FROM dbo.Customers WHERE TenantId IS NULL") == 2, "no automatic ownership assignment");
    Ensure(await Scalar<int>("SELECT COUNT(*) FROM dbo.Vehicles WHERE TenantId IS NULL") == 2, "no automatic vehicle assignment");
    Ensure(await Scalar<int>("SELECT COUNT(*) FROM sys.foreign_keys WHERE name IN ('FK_Vehicles_Customers_TenantId_CustomerId','FK_Vehicles_Customers_CustomerId') AND is_disabled=0 AND is_not_trusted=0") == 2,
        "trusted legacy and composite customer FKs");
    Ensure(await Scalar<int>("SELECT COUNT(*) FROM sys.indexes WHERE name IN ('IX_Customers_Tenant_NormalizedEmail','IX_Vehicles_Tenant_NormalizedRegistration','IX_Customers_LegacyEmail','IX_Vehicles_LegacyRegistration') AND is_unique=1") == 4,
        "tenant and legacy unique indexes exist");
    Console.WriteLine("Staging passed: five migrations, unchanged baseline fixtures, trusted FKs and four scoped unique indexes.");

    phase = "explicit legacy mapping";
    await using (var sql = new SqlConnection(connection.ConnectionString))
    {
        await sql.OpenAsync();
        await SqlGuard.VerifyAsync(sql, catalog);
        await using var map = sql.CreateCommand();
        map.CommandText = """
            CREATE TABLE #ApprovedCustomerOwnership(CustomerId uniqueidentifier PRIMARY KEY, TenantId uniqueidentifier NOT NULL);
            CREATE TABLE #ApprovedVehicleOwnership(VehicleId uniqueidentifier PRIMARY KEY, TenantId uniqueidentifier NOT NULL);
            """;
        await map.ExecuteNonQueryAsync();
        map.CommandText = """
            INSERT #ApprovedCustomerOwnership VALUES (@customer,@north);
            INSERT #ApprovedVehicleOwnership VALUES (@vehicle,@south);
            """;
        map.Parameters.AddWithValue("@customer", mappedCustomer);
        map.Parameters.AddWithValue("@vehicle", mappedVehicle);
        map.Parameters.AddWithValue("@north", north.Id);
        map.Parameters.AddWithValue("@south", south.Id);
        await map.ExecuteNonQueryAsync();
        await using var backfill = sql.CreateCommand();
        backfill.CommandText = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Invoke-OperationalOwnershipBackfill.sql"));
        await RejectSqlAsync(() => backfill.ExecuteNonQueryAsync(), 51011);
        Ensure(await Scalar<int>("SELECT COUNT(*) FROM dbo.Customers WHERE TenantId IS NOT NULL") == 0, "unsafe mapping atomic rollback");
        await using var correct = sql.CreateCommand();
        correct.CommandText = "UPDATE #ApprovedVehicleOwnership SET TenantId = @tenant WHERE VehicleId = @vehicle";
        correct.Parameters.AddWithValue("@tenant", north.Id);
        correct.Parameters.AddWithValue("@vehicle", mappedVehicle);
        Ensure(await correct.ExecuteNonQueryAsync() == 1, "approved fixture map is explicit");
        await backfill.ExecuteNonQueryAsync();
        await backfill.ExecuteNonQueryAsync();
    }
    Ensure(Enumerable.SequenceEqual(fingerprints, await LegacyFingerprints()), "explicit map preserved every original fixture field");
    Ensure(await Scalar<int>("SELECT COUNT(*) FROM dbo.Customers WHERE TenantId IS NULL") == 1, "unmapped customer retained");
    Ensure(await Scalar<int>("SELECT COUNT(*) FROM dbo.Vehicles WHERE TenantId IS NULL") == 1, "unmapped vehicle retained");
    Console.WriteLine("Legacy mapping passed: rejected mismatched ownership atomically, applied explicit map, kept unmapped rows and original values.");

    phase = "current schema migration";
    await Migrate(null);
    Ensure(!await Db(db => Task.FromResult(db.Database.HasPendingModelChanges())), "EF model matches current migration snapshot");
    Ensure(Enumerable.SequenceEqual(fingerprints, await LegacyFingerprints()), "later migrations preserve legacy fixtures");

    phase = "current synthetic account and workshop fixtures";
    var adminA = Employee(north, "admin", RoleCatalog.Administrator);
    var adminB = Employee(south, "admin", RoleCatalog.Administrator);
    var advisor = Employee(north, "advisor", RoleCatalog.ServiceAdvisor);
    var technician = Employee(north, "tech", "technician");
    await using (var db = new AutoCare360DbContext(options))
    {
        db.AddRange(new Workshop(north.Id, "NORTH", "North Workshop"), new Workshop(north.Id, "NORTH-2", "North Workshop 2"), new Workshop(south.Id, "SOUTH", "South Workshop"), adminA.Account, adminB.Account, advisor.Account, technician.Account);
        await db.SaveChangesAsync();
    }
    phase = "platform garage metadata isolation";
    var platformDirectory = new PlatformGarageDirectory(new DirectoryContextFactory(options));
    var platformPage = await platformDirectory.ListAsync(1, 10, CancellationToken.None);
    Ensure(platformPage.TotalCount == 2 && platformPage.Items.Any(x => x.Id == north.Id) &&
        platformPage.Items.Any(x => x.Id == south.Id), "platform list includes both synthetic garages");
    var firstGarage = await platformDirectory.ListAsync(1, 1, CancellationToken.None);
    var secondGarage = await platformDirectory.ListAsync(2, 1, CancellationToken.None);
    var pastGarages = await platformDirectory.ListAsync(3, 1, CancellationToken.None);
    Ensure(firstGarage.TotalCount == 2 && firstGarage.Items.Count == 1 && firstGarage.Items[0].Id == north.Id &&
        secondGarage.TotalCount == 2 && secondGarage.Items.Count == 1 && secondGarage.Items[0].Id == south.Id &&
        pastGarages.TotalCount == 2 && pastGarages.Items.Count == 0, "platform garage pages are ordered and counted");
    var northDetail = await platformDirectory.FindAsync(north.Id, 1, 1, CancellationToken.None);
    var northNext = await platformDirectory.FindAsync(north.Id, 2, 1, CancellationToken.None);
    var northPastEnd = await platformDirectory.FindAsync(north.Id, 3, 1, CancellationToken.None);
    var southDetail = await platformDirectory.FindAsync(south.Id, 1, 10, CancellationToken.None);
    Ensure(northDetail?.Workshops.TotalCount == 2 && northDetail.Workshops.Items.Count == 1 && northDetail.Workshops.Items[0].Code == "NORTH", "north first workshop page is scoped and counted");
    Ensure(northNext?.Workshops.TotalCount == 2 && northNext.Workshops.Items.Count == 1 && northNext.Workshops.Items[0].Code == "NORTH-2", "north second workshop page is ordered and scoped");
    Ensure(northPastEnd?.Workshops.TotalCount == 2 && northPastEnd.Workshops.Items.Count == 0, "north page past end retains count");
    Ensure(southDetail?.Workshops.TotalCount == 1 && southDetail.Workshops.Items.Count == 1 && southDetail.Workshops.Items[0].Code == "SOUTH", "south platform detail only includes south workshops");
    Ensure(await platformDirectory.FindAsync(Guid.NewGuid(), 1, 10, CancellationToken.None) is null, "unknown platform garage not found");

    phase = "HTTPS isolation and policies";
    await using var cert = new TestCertificate();
    var root = Directory.CreateTempSubdirectory("ac004d-validation-").FullName;
    await using var host = new ApiHost(root, cert, 55543, "Test", true, database: catalog);
    await host.Start();
    Ensure(await host.ListensOnLoopbackOnly(), "test API listens only on loopback");
    using var anonymous = host.Browser();
    await Expect(await anonymous.Raw(customers), 401);
    await Expect(await anonymous.Raw(vehicles), 401);
    await Expect(await anonymous.Raw("/api/v1/api-route-does-not-exist"), 404);
    await Expect(await anonymous.Raw(customers + "/not-a-guid"), 404);
    using var a = await Login(north, adminA);
    using var b = await Login(south, adminB);
    using var t = await Login(north, technician);
    using var s = await Login(north, advisor);
    await Expect(await t.Raw(customers), 403);
    await Expect(await t.Raw(vehicles), 403);
    await Expect(await t.OperateAsync(HttpMethod.Delete, customers + "/" + mappedCustomer), 403);
    await Expect(await s.Raw(customers), 200);
    await Expect(await s.OperateAsync(HttpMethod.Delete, customers + "/" + mappedCustomer), 403);
    await Expect(await a.OperateAsync(HttpMethod.Post, customers, Customer("blocked@example.test"), token: ""), 400);
    await Expect(await a.OperateAsync(HttpMethod.Post, customers, Customer("blocked@example.test"), token: "invalid"), 400);
    await Expect(await a.Raw(customers + "/" + mappedCustomer), 200);
    await Expect(await a.Raw(vehicles + "/" + mappedVehicle), 200);
    await Expect(await a.Raw(customers + "/" + unmappedCustomer), 404);
    await Expect(await a.Raw(vehicles + "/" + unmappedVehicle), 404);
    await Expect(await b.Raw(customers + "/" + mappedCustomer), 404);

    phase = "garage administration read isolation";
    const string garageAdministration = "/api/v1/garage-administration";
    await Expect(await anonymous.Raw("/api/v1/platform/garages"), 401);
    await Expect(await a.Raw("/api/v1/platform/garages"), 403);
    await Expect(await b.Raw("/api/v1/platform/garages/" + north.Id), 403);
    await Expect(await anonymous.Raw(garageAdministration + "/garage"), 401);
    await Expect(await t.Raw(garageAdministration + "/employees"), 403);
    await Expect(await s.Raw(garageAdministration + "/garage"), 403);
    await GarageScope(a, north.Id, ["NORTH"], south.Id, 1, 1, 2);
    await GarageScope(a, north.Id, ["NORTH-2"], south.Id, 2, 1, 2);
    await GarageScope(a, north.Id, [], south.Id, 3, 1, 2);
    await GarageScope(b, south.Id, ["SOUTH"], north.Id, 1, 2, 1);
    await GarageScope(b, south.Id, [], north.Id, 2, 2, 1);
    await Expect(await a.Raw(garageAdministration + "/garage?pageNumber=0"), 400);
    await Expect(await a.Raw(garageAdministration + "/garage?pageSize=101"), 400);
    await EmployeeScope(a, [adminA.Account.Id, advisor.Account.Id, technician.Account.Id], south.Id);
    await EmployeeScope(b, [adminB.Account.Id], north.Id);
    await Page(a, garageAdministration + "/employees?search=advisor&state=Active&pageSize=1", advisor.Account.Id, 1);
    await Page(b, garageAdministration + "/employees?search=advisor", null, 0);
    await Expect(await a.Raw(garageAdministration + "/employees?pageSize=101"), 400);

    phase = "two-tenant CRUD";
    var ownA = await Id(await a.OperateAsync(HttpMethod.Post, customers, Customer("shared@example.test")));
    var ownB = await Id(await b.OperateAsync(HttpMethod.Post, customers, Customer("SHARED@example.test")));
    Ensure(ownA != ownB, "independent customer identifiers");
    await Expect(await a.OperateAsync(HttpMethod.Post, customers, Customer(" SHARED@example.test ")), 409);
    await Expect(await b.OperateAsync(HttpMethod.Post, customers, Customer("shared@example.test")), 409);
    await Expect(await a.OperateAsync(HttpMethod.Post, customers, Customer("invalid-email")), 400);
    await Expect(await a.OperateAsync(HttpMethod.Put, customers + "/" + ownA, Customer("shared@example.test")), 200);
    await Expect(await a.Raw(customers + "/" + ownB), 404);
    await Expect(await a.OperateAsync(HttpMethod.Put, customers + "/" + ownB, Customer("changed@example.test")), 404);
    await Expect(await a.OperateAsync(HttpMethod.Delete, customers + "/" + ownB), 404);
    await Expect(await b.Raw(customers + "/" + ownA), 404);

    var vehicleA = await Id(await a.OperateAsync(HttpMethod.Post, vehicles, Vehicle(ownA,"shared-123")));
    var vehicleB = await Id(await b.OperateAsync(HttpMethod.Post, vehicles, Vehicle(ownB,"SHARED-123")));
    await Expect(await a.OperateAsync(HttpMethod.Post, vehicles, Vehicle(ownA," shared-123 ")), 409);
    await Expect(await a.OperateAsync(HttpMethod.Post, vehicles, Vehicle(ownB,"foreign-owner")), 404);
    await Expect(await b.OperateAsync(HttpMethod.Post, vehicles, Vehicle(ownA,"foreign-owner")), 404);
    await Expect(await a.Raw(vehicles + "/" + vehicleB), 404);
    await Expect(await a.OperateAsync(HttpMethod.Put, vehicles + "/" + vehicleB, VehicleEdit("blocked")), 404);
    await Expect(await a.OperateAsync(HttpMethod.Delete, vehicles + "/" + vehicleB), 404);
    await Expect(await b.Raw(vehicles + "/" + vehicleA), 404);
    await Expect(await a.OperateAsync(HttpMethod.Put, vehicles + "/" + vehicleA, VehicleEdit("SHARED-123")), 200);
    await Expect(await a.OperateAsync(HttpMethod.Delete, customers + "/" + ownA), 409);

    phase = "SQL constraints and concurrent queries";
    await RejectSqlAsync(() => Db(db => db.Database.ExecuteSqlInterpolatedAsync($"""
        INSERT dbo.Vehicles (Id,TenantId,CustomerId,RegistrationNumber,Make,Model,Year,CreatedAtUtc)
        VALUES ({Guid.NewGuid()},{north.Id},{ownB},N'INVALID-OWNER',N'Synthetic',N'Fixture',2024,SYSUTCDATETIME());
        """)), 547);
    await RejectSqlAsync(() => Db(db => db.Database.ExecuteSqlInterpolatedAsync($"""
        INSERT dbo.Customers (Id,TenantId,FirstName,LastName,Email,PhoneNumber,CreatedAtUtc)
        VALUES ({Guid.NewGuid()},{north.Id},N'Synthetic',N'Collision',N'shared@example.test ',N'555-0101',SYSUTCDATETIME());
        """)), 2601);

    await Task.WhenAll(
        Page(a, customers + "?search=shared&sortBy=email&sortDirection=asc&pageSize=1", ownA,1),
        Page(b, customers + "?search=shared&sortBy=email&sortDirection=desc&pageSize=1", ownB,1),
        Page(a, vehicles + "?search=shared&sortBy=make&sortDirection=asc&pageSize=1", vehicleA,1),
        Page(b, vehicles + "?search=shared&sortBy=year&sortDirection=desc&pageSize=1", vehicleB,1));
    await Page(a, vehicles + "?customerId=" + ownB, null,0);
    await Page(b, customers + "?search=shared&pageSize=1&pageNumber=2", null,1);
    using (var spoof = new HttpRequestMessage(HttpMethod.Get, customers + "?tenantId=" + south.Id))
    {
        spoof.Headers.Add("X-Tenant-Id", south.Id.ToString());
        await PageResponse(await a.Send(spoof), null,2, requireEmpty:false);
    }

    phase = "revocation and deletion";
    var prior = a.Auth;
    await Expect(await a.Post("logout"), 204);
    a.Auth = prior;
    await Expect(await a.OperateAsync(HttpMethod.Delete, vehicles + "/" + vehicleA), 401);
    await Expect(await a.Raw(customers), 401);
    await Expect(await b.OperateAsync(HttpMethod.Delete, customers + "/" + ownB), 409);
    await Expect(await b.OperateAsync(HttpMethod.Delete, vehicles + "/" + vehicleB), 204);
    await Expect(await b.OperateAsync(HttpMethod.Delete, customers + "/" + ownB), 204);
    await Expect(await b.Raw(customers + "/" + ownB), 404);
    await Expect(await b.OperateAsync(HttpMethod.Delete, customers + "/" + ownB), 404);
    Ensure(await Scalar<int>("SELECT COUNT(*) FROM dbo.Customers") == 3, "only the current-run synthetic row was deleted");
    Ensure(await Scalar<int>("SELECT COUNT(*) FROM dbo.Vehicles") == 3, "only the current-run synthetic vehicle was deleted");
    Ensure(Enumerable.SequenceEqual(fingerprints, await LegacyFingerprints()), "legacy fixtures preserved after live tests");
    Console.WriteLine("Real HTTPS and SQL passed: two tenants, CRUD, scoped 404 and 409, CSRF, concurrent scoped counts/search/sorts, spoofed tenant input ignored, cross-tenant FK, and stale-session rejection.");
    Console.WriteLine("Retained isolated catalog at the latest migration.");
    return 0;

    async Task Migrate(string? migration)
    {
        await using var db = new AutoCare360DbContext(options);
        await db.Database.OpenConnectionAsync();
        await SqlGuard.VerifyAsync(db.Database.GetDbConnection(), catalog);
        await db.GetService<IMigrator>().MigrateAsync(migration);
    }

    async Task<T> Db<T>(Func<AutoCare360DbContext, Task<T>> work)
    {
        await using var db = new AutoCare360DbContext(options);
        return await work(db);
    }

    async Task<T> Scalar<T>(string sql)
    {
        await using var db = new SqlConnection(connection.ConnectionString);
        await db.OpenAsync();
        await SqlGuard.VerifyAsync(db, catalog);
        await using var command = db.CreateCommand();
        command.CommandText = sql;
        return (T)(await command.ExecuteScalarAsync())!;
    }

    async Task<Browser> Login(Tenant tenant, (UserAccount Account,string Password) account)
    {
        var client = host.Browser();
        await Expect(await client.Get("csrf"),204);
        await Expect(await client.Post("login",new { tenantCode = tenant.Code, userLogin = account.Account.UserLogin, password = account.Password }),200);
        return client;
    }

    Task<string> LegacyFingerprints() => Scalar<string>($"""
        SELECT CONCAT(
            CONVERT(varchar(64),HASHBYTES('SHA2_256',(SELECT * FROM dbo.tblUser ORDER BY Id FOR JSON PATH, INCLUDE_NULL_VALUES)),2),'|',
            CONVERT(varchar(64),HASHBYTES('SHA2_256',(SELECT Id,FirstName,LastName,Email,PhoneNumber,CreatedAtUtc,UpdatedAtUtc FROM dbo.Customers
                WHERE Id IN ('{mappedCustomer:D}','{unmappedCustomer:D}') ORDER BY Id FOR JSON PATH, INCLUDE_NULL_VALUES)),2),'|',
            CONVERT(varchar(64),HASHBYTES('SHA2_256',(SELECT Id,CustomerId,RegistrationNumber,Make,Model,Year,CreatedAtUtc,UpdatedAtUtc FROM dbo.Vehicles
                WHERE Id IN ('{mappedVehicle:D}','{unmappedVehicle:D}') ORDER BY Id FOR JSON PATH, INCLUDE_NULL_VALUES)),2))
        """);
}
catch (Exception exception)
{
    Console.Error.WriteLine(HarnessDiagnostics.Describe(phase, exception));
    if (exception is CheckFailure failure) Console.Error.WriteLine($"Check: {failure.Message}");
    return 1;
}

static void Ensure(bool condition, string message)
{
    if (!condition) throw new CheckFailure(message);
}
static (UserAccount Account, string Password) Employee(Tenant tenant,string login,string role)
{
    var account = new UserAccount(tenant.Id,login,"Synthetic Employee");
    account.AssignRole(tenant.Id,role);
    var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
    account.Activate(new FrameworkAccountPasswords().Hash(account,password));
    return (account,password);
}
static object Customer(string email) => new { firstName = "Synthetic", lastName = "Scope", email, phoneNumber = "555-0102" };
static object Vehicle(Guid customerId,string registrationNumber) => new { customerId, registrationNumber, make = "Synthetic", model = "Car", year = 2024 };
static object VehicleEdit(string registrationNumber) => new { registrationNumber, make = "Synthetic", model = "Car", year = 2024 };
static async Task Page(Browser browser,string path,Guid? id,int count) =>
    await PageResponse(await browser.Raw(path), id, count);
static async Task PageResponse(HttpResponseMessage response, Guid? id, int count, bool requireEmpty = true)
{
    await Expect(response,200);
    using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    Ensure(doc.RootElement.GetProperty("totalCount").GetInt32() == count,"tenant-scoped total count");
    var items = doc.RootElement.GetProperty("items");
    if (id.HasValue) Ensure(items.GetArrayLength() == 1 && items[0].GetProperty("id").GetGuid() == id,"only expected tenant record was returned");
    else if (requireEmpty) Ensure(items.GetArrayLength() == 0,"no matching records in scope");
}
static async Task GarageScope(Browser browser, Guid expectedTenant, string[] workshopCodes, Guid foreignTenant,
    int pageNumber, int pageSize, int totalCount)
{
    using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/garage-administration/garage?pageNumber={pageNumber}&pageSize={pageSize}&tenantId={foreignTenant}");
    request.Headers.Add("X-Tenant-Id", foreignTenant.ToString());
    using var response = await browser.Send(request);
    await Expect(response, 200);
    using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    Ensure(doc.RootElement.GetProperty("id").GetGuid() == expectedTenant, "only authenticated tenant is visible");
    var workshops = doc.RootElement.GetProperty("workshops");
    Ensure(workshops.GetProperty("pageNumber").GetInt32() == pageNumber && workshops.GetProperty("pageSize").GetInt32() == pageSize &&
        workshops.GetProperty("totalCount").GetInt32() == totalCount, "workshop page metadata is tenant-scoped");
    Ensure(workshops.GetProperty("items").EnumerateArray().Select(w => w.GetProperty("code").GetString()).SequenceEqual(workshopCodes), "workshops are isolated and ordered");
}

static async Task EmployeeScope(Browser browser, Guid[] expectedIds, Guid foreignTenant)
{
    using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/garage-administration/employees?tenantId=" + foreignTenant);
    request.Headers.Add("X-Tenant-Id", foreignTenant.ToString());
    using var response = await browser.Send(request);
    await Expect(response, 200);
    using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    var items = doc.RootElement.GetProperty("items").EnumerateArray().ToArray();
    Ensure(doc.RootElement.GetProperty("totalCount").GetInt32() == expectedIds.Length, "employee count is isolated");
    Ensure(items.Select(e => e.GetProperty("id").GetGuid()).ToHashSet().SetEquals(expectedIds), "employees are isolated");
    Ensure(items.All(e => !e.TryGetProperty("passwordHash", out _) && !e.TryGetProperty("rowVersion", out _) &&
        !e.TryGetProperty("securityVersion", out _)), "credential and security data are not disclosed");
}

static async Task<Guid> Id(HttpResponseMessage response)
{
    await Expect(response,201);
    using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    return doc.RootElement.GetProperty("id").GetGuid();
}
static async Task Expect(HttpResponseMessage response,int status)
{
    Ensure((int)response.StatusCode == status,$"expected HTTP {status}, received {(int)response.StatusCode}");
    if (status != 201) Ensure(response.Headers.Location is null,"no redirect");
    if (status >= 400)
    {
        Ensure(response.Content.Headers.ContentType?.MediaType == "application/problem+json","structured Problem Details expected");
        Ensure(!(await response.Content.ReadAsStringAsync()).Contains("<html",StringComparison.OrdinalIgnoreCase),"no Angular fallback");
    }
}
static async Task RejectSqlAsync(Func<Task<int>> command,int number)
{
    try { await command(); }
    catch (SqlException exception) when (exception.Number == number) { return; }
    throw new CheckFailure($"expected SQL rejection {number}");
}

sealed class CheckFailure(string message) : Exception(message);
sealed class DirectoryContextFactory(DbContextOptions<AutoCare360DbContext> options) : IDbContextFactory<AutoCare360DbContext>
{
    public AutoCare360DbContext CreateDbContext() => new(options);
}
sealed class SqlGuard(string catalog) : DbConnectionInterceptor
{
    internal static async Task VerifyAsync(DbConnection connection,string catalog,CancellationToken ct = default)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT CONCAT(CONVERT(nvarchar(128),SERVERPROPERTY('MachineName')),'|',CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName')),'|',DB_NAME())";
        var actual = await command.ExecuteScalarAsync(ct) as string;
        if (!HarnessTarget.Matches(Environment.MachineName, catalog, actual, connection.Database))
            throw new CheckFailure("live SQL connection does not match the approved target");
    }

    public override Task ConnectionOpenedAsync(DbConnection connection,ConnectionEndEventData eventData,CancellationToken ct = default) =>
        VerifyAsync(connection,catalog,ct);
    public override void ConnectionOpened(DbConnection connection,ConnectionEndEventData eventData) =>
        VerifyAsync(connection,catalog).GetAwaiter().GetResult();
}
