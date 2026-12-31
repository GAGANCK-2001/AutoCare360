using System.Data.Common;
using System.Text.RegularExpressions;
using AutoCare360.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace AutoCare360.KeycloakSqlDemo;

// Separate from the historical session fixture. This is a safety guard for
// trusted fixture-generated SQL, not a general-purpose SQL sandbox.
internal static class KeycloakRequestTarget
{
    internal const string Server = @"MSI\SQLEXPRESS";
    internal const string Catalog = "AutoCare360_KeycloakFinal33_Integration";
    internal static string Connection(string catalog)
    {
        if (catalog is not (Catalog or "master")) throw new InvalidOperationException();
        return new SqlConnectionStringBuilder { DataSource = Server, InitialCatalog = catalog,
            IntegratedSecurity = true, Encrypt = true, TrustServerCertificate = true }.ConnectionString;
    }
    internal static bool Allowed(string connection)
    {
        try
        {
            var value = new SqlConnectionStringBuilder(connection);
            return string.Equals(value.DataSource, Server, StringComparison.OrdinalIgnoreCase) && value.InitialCatalog == Catalog &&
                value.IntegratedSecurity && value.UserID.Length == 0 && value.Password.Length == 0 &&
                value.AttachDBFilename.Length == 0 && value.FailoverPartner.Length == 0 && !value.UserInstance;
        }
        catch (ArgumentException) { return false; }
    }
}

internal sealed class KeycloakRequestSqlGuard : DbConnectionInterceptor
{
    private static void Check(DbConnection connection)
    {
        if (!string.Equals(Environment.MachineName, "MSI", StringComparison.OrdinalIgnoreCase) ||
            !KeycloakRequestTarget.Allowed(connection.ConnectionString)) throw new InvalidOperationException("Request test SQL target rejected.");
    }
    public override InterceptionResult ConnectionOpening(DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
    { Check(connection); return result; }
    public override ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection, ConnectionEventData eventData, InterceptionResult result, CancellationToken ct = default)
    { Check(connection); return ValueTask.FromResult(result); }
    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData) => Verify(connection).GetAwaiter().GetResult();
    public override Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken ct = default) => Verify(connection, ct);
    private static async Task Verify(DbConnection connection, CancellationToken ct = default)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT CONCAT(CONVERT(nvarchar(128),SERVERPROPERTY('MachineName')),'|',CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName')),'|',DB_NAME())";
        if (!string.Equals(await command.ExecuteScalarAsync(ct) as string, "MSI|SQLEXPRESS|" + KeycloakRequestTarget.Catalog, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Request test SQL identity rejected.");
    }
}

internal sealed class KeycloakRequestCommandGuard(Guid northGarage, Guid southGarage = default) : DbCommandInterceptor
{
    private static readonly HashSet<string> ReadTables = new(StringComparer.OrdinalIgnoreCase)
    { "PlatformSessions", "PlatformAccessAssignments", "PlatformAccessAuditEvents", "Tenants", "GarageActors", "PlatformOperationAuditEvents",
      "ServiceRequests", "ServiceRequestHistory", "ServiceRequestItems", "ServiceRequestReplays", "ServiceRequestCounters", "Customers", "Vehicles",
      "RepairOrders", "RepairOrderItems", "RepairOrderConversionReplays", "RepairOrderCounters",
      "Estimates", "EstimateRevisions", "EstimateEvents", "EstimateReplays", "EstimateCounters", "VehicleDeliveries" };
    private static readonly HashSet<string> InsertTables = new(StringComparer.OrdinalIgnoreCase)
    { "PlatformSessions", "PlatformAccessAssignments", "PlatformAccessAuditEvents", "GarageActors", "PlatformOperationAuditEvents",
      "ServiceRequests", "ServiceRequestHistory", "ServiceRequestItems", "ServiceRequestReplays", "ServiceRequestCounters",
      "RepairOrders", "RepairOrderItems", "RepairOrderConversionReplays", "RepairOrderCounters",
      "Estimates", "EstimateRevisions", "EstimateEvents", "EstimateReplays", "EstimateCounters" };
    private static readonly HashSet<string> UpdateTables = new(StringComparer.OrdinalIgnoreCase)
    { "PlatformSessions", "PlatformAccessAssignments", "ServiceRequestCounters", "ServiceRequests", "RepairOrderCounters", "Estimates", "EstimateRevisions", "EstimateCounters" };
    private const string Allocation = "DECLARE @result int; EXEC @result = sp_getapplock @Resource=@p0, @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=10000; IF @result < 0 THROW 51001, 'Request allocation lock unavailable.', 1;";
    private const string RepairAllocation = "DECLARE @result int; EXEC @result = sp_getapplock @Resource=@p0, @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=10000; IF @result < 0 THROW 51002, 'Order allocation lock unavailable.', 1;";
    private const string EstimateAllocation = "DECLARE @r int; EXEC @r = sp_getapplock @Resource=@p0, @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=10000; IF @r < 0 THROW 51003, 'Estimate lock unavailable.', 1;";

    internal static void Check(DbCommand command, Guid garage, Guid secondGarage = default)
    {
        var sql = command.CommandText;
        if (sql.Trim() is Allocation or RepairAllocation or EstimateAllocation)
        {
            var resource = command.Parameters.Count == 1 ? command.Parameters[0].Value as string : null;
            var prefix = sql.Trim() == Allocation ? "service-requests:" : sql.Trim() == RepairAllocation ? "repair-orders:" : "estimates:";
            if (garage == Guid.Empty || resource != prefix + garage.ToString("N") &&
                (secondGarage == Guid.Empty || resource != prefix + secondGarage.ToString("N")))
                throw new InvalidOperationException("Request allocation lock rejected.");
            return;
        }
        if (Regex.IsMatch(sql, @"\b(DELETE|DROP|ALTER|CREATE|TRUNCATE|MERGE|EXEC(?:UTE)?|GRANT|REVOKE|BACKUP|RESTORE|DBCC|WAITFOR|USE)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            throw new InvalidOperationException("Request test SQL command rejected.");
        var matches = Regex.Matches(sql, @"\b(FROM|JOIN|INTO|UPDATE)\s+\[?([A-Za-z0-9_]+)\]?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (matches.Count == 0) throw new InvalidOperationException("Request test SQL command rejected.");
        foreach (Match match in matches)
        {
            var action = match.Groups[1].Value;
            var table = match.Groups[2].Value;
            var allowed = action.Equals("INTO", StringComparison.OrdinalIgnoreCase) ? InsertTables :
                action.Equals("UPDATE", StringComparison.OrdinalIgnoreCase) ? UpdateTables : ReadTables;
            if (!allowed.Contains(table)) throw new InvalidOperationException("Request test SQL command rejected.");
            if (action.Equals("UPDATE", StringComparison.OrdinalIgnoreCase) && table.Equals("ServiceRequests", StringComparison.OrdinalIgnoreCase) &&
                (!sql.Contains("WHERE", StringComparison.OrdinalIgnoreCase) || !sql.Contains("[Id]", StringComparison.Ordinal) ||
                 !sql.Contains("[RowVersion]", StringComparison.Ordinal)))
                throw new InvalidOperationException("Unscoped request update rejected.");
        }
    }
    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    { Check(command, northGarage, southGarage); return result; }
    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken ct = default)
    { Check(command, northGarage, southGarage); return ValueTask.FromResult(result); }
    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    { Check(command, northGarage, southGarage); return result; }
    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
    { Check(command, northGarage, southGarage); return ValueTask.FromResult(result); }
    public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    { Check(command, northGarage, southGarage); return result; }
    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken ct = default)
    { Check(command, northGarage, southGarage); return ValueTask.FromResult(result); }
}

internal sealed class KeycloakRequestFactory(DbContextOptions<AutoCare360DbContext> options) : IDbContextFactory<AutoCare360DbContext>
{
    public AutoCare360DbContext CreateDbContext() => new(options);
    public Task<AutoCare360DbContext> CreateDbContextAsync(CancellationToken ct = default) => Task.FromResult(CreateDbContext());
}
