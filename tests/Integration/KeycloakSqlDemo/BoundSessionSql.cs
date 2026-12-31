using System.Data.Common;
using System.Text.RegularExpressions;
using AutoCare360.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace AutoCare360.KeycloakSqlDemo;

// Fixed test catalog only. This guard is not a general SQL sandbox.
internal static class BoundSessionTarget
{
    internal const string Server = @"MSI\SQLEXPRESS";
    internal const string Catalog = "AutoCare360_PlatformTicket_Integration";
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

internal sealed class BoundSessionSqlGuard : DbConnectionInterceptor
{
    private static void Check(DbConnection connection)
    {
        if (!BoundSessionTarget.Allowed(connection.ConnectionString)) throw new InvalidOperationException("Session SQL target rejected.");
    }
    public override InterceptionResult ConnectionOpening(DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
    { Check(connection); return result; }
    public override ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection, ConnectionEventData eventData,
        InterceptionResult result, CancellationToken ct = default) { Check(connection); return ValueTask.FromResult(result); }
    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData) => Verify(connection).GetAwaiter().GetResult();
    public override Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken ct = default) => Verify(connection, ct);
    private static async Task Verify(DbConnection connection, CancellationToken ct = default)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT CONCAT(CONVERT(nvarchar(128),SERVERPROPERTY('MachineName')),'|',CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName')),'|',DB_NAME())";
        if (!string.Equals(await command.ExecuteScalarAsync(ct) as string, "MSI|SQLEXPRESS|" + BoundSessionTarget.Catalog, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Session SQL identity rejected.");
    }
}

internal sealed class BoundSessionCommandGuard : DbCommandInterceptor
{
    internal static void Check(DbCommand command)
    {
        var sql = command.CommandText;
        if (Regex.IsMatch(sql, @"\b(DELETE|DROP|ALTER|CREATE|TRUNCATE|MERGE|EXEC(?:UTE)?|GRANT|REVOKE|BACKUP|RESTORE|DBCC|WAITFOR|USE)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            throw new InvalidOperationException("Session SQL command rejected.");
        var matches = Regex.Matches(sql, @"\b(FROM|JOIN|INTO|UPDATE)\s+\[?([A-Za-z0-9_]+)\]?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (matches.Count == 0) throw new InvalidOperationException("Session SQL command rejected.");
        foreach (Match match in matches)
        {
            var action = match.Groups[1].Value;
            var table = match.Groups[2].Value;
            if (table is not ("PlatformSessions" or "PlatformAccessAuditEvents") ||
                action.Equals("UPDATE", StringComparison.OrdinalIgnoreCase) && table != "PlatformSessions")
                throw new InvalidOperationException("Session SQL command rejected.");
        }
    }
    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    { Check(command); return result; }
    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
        InterceptionResult<DbDataReader> result, CancellationToken ct = default) { Check(command); return ValueTask.FromResult(result); }
    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    { Check(command); return result; }
    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
        InterceptionResult<int> result, CancellationToken ct = default) { Check(command); return ValueTask.FromResult(result); }
    public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    { Check(command); return result; }
    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData,
        InterceptionResult<object> result, CancellationToken ct = default) { Check(command); return ValueTask.FromResult(result); }
}

internal sealed class BoundSessionFactory(DbContextOptions<AutoCare360DbContext> options) : IDbContextFactory<AutoCare360DbContext>
{
    public AutoCare360DbContext CreateDbContext() => new(options);
    public Task<AutoCare360DbContext> CreateDbContextAsync(CancellationToken ct = default) => Task.FromResult(CreateDbContext());
}
