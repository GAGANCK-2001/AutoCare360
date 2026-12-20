using System.Data.Common;
using AutoCare360.Application.Users;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace AutoCare360.Api.Security;

// This guard is deliberately separate from the integration-test catalog guard.
internal sealed class LocalDevelopmentDatabase : DbConnectionInterceptor
{
    internal LocalDevelopmentDatabase(string? connection)
    {
        if (string.IsNullOrWhiteSpace(connection)) throw InvalidConfiguration();
        SqlConnectionStringBuilder source;
        try { source = new SqlConnectionStringBuilder(connection); }
        catch (ArgumentException) { throw InvalidConfiguration(); }
        if (source.InitialCatalog != "AutoCare360" || !source.IntegratedSecurity ||
            source.UserID.Length != 0 || source.Password.Length != 0 || source.AttachDBFilename.Length != 0 ||
            !new[] { @".\SQLEXPRESS", @"localhost\SQLEXPRESS", @"MSI\SQLEXPRESS" }
                .Contains(source.DataSource, StringComparer.OrdinalIgnoreCase)) throw InvalidConfiguration();
        ConnectionString = new SqlConnectionStringBuilder
        {
            DataSource = source.DataSource, InitialCatalog = "AutoCare360", IntegratedSecurity = true,
            Encrypt = true, TrustServerCertificate = source.TrustServerCertificate
        }.ConnectionString;
    }

    internal string ConnectionString { get; }

    public override async Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken ct = default)
    {
        await using var command = GuardCommand(connection);
        Verify(connection, await command.ExecuteScalarAsync(ct), Environment.MachineName);
    }

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        using var command = GuardCommand(connection);
        Verify(connection, command.ExecuteScalar(), Environment.MachineName);
    }

    private static DbCommand GuardCommand(DbConnection connection)
    {
        var command = connection.CreateCommand();
        command.CommandText = "SELECT CONCAT(CONVERT(nvarchar(128),SERVERPROPERTY('MachineName')),'|',CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName')),'|',DB_NAME())";
        return command;
    }

    internal static void Verify(DbConnection connection, object? result, string localMachine)
    {
        if (!localMachine.Equals("MSI", StringComparison.OrdinalIgnoreCase) ||
            connection.Database != "AutoCare360" || result is not string actual ||
            !actual.Equals("MSI|SQLEXPRESS|AutoCare360", StringComparison.OrdinalIgnoreCase))
            throw new AuthenticationUnavailableException();
    }

    private static InvalidOperationException InvalidConfiguration() =>
        new("Local development requires the local AutoCare360 SQL Express database with Windows authentication.");
}
