
using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace AutoCare360.Api.Security;

internal sealed class SqlAuthenticationDatabase : DbConnectionInterceptor
{
    internal const string DatabaseName = "AutoCare360_AC004C_Integration";


    internal SqlAuthenticationDatabase(string? connection)
    {
        if (string.IsNullOrWhiteSpace(connection)) throw InvalidConfiguration();
        SqlConnectionStringBuilder source;
        try { source = new SqlConnectionStringBuilder(connection); }
        catch (ArgumentException) { throw InvalidConfiguration(); }

        if (source.InitialCatalog != DatabaseName || !source.IntegratedSecurity ||
            source.UserID.Length != 0 || source.Password.Length != 0 || source.AttachDBFilename.Length != 0 ||
            !new[] { @".\SQLEXPRESS", @"localhost\SQLEXPRESS", Environment.MachineName + @"\SQLEXPRESS" }
                .Contains(source.DataSource, StringComparer.OrdinalIgnoreCase))
            throw InvalidConfiguration();


        ConnectionString = new SqlConnectionStringBuilder
        {
            InitialCatalog = DatabaseName,
            DataSource = source.DataSource,
            IntegratedSecurity = true,
            Encrypt = true,
            TrustServerCertificate = source.TrustServerCertificate
        }.ConnectionString;
    }

    internal string ConnectionString { get; }

    public override async Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken ct = default)
    {
        await using var command = GetGuardCommand(connection);
        Check(connection, await command.ExecuteScalarAsync(ct));
    }

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        using var command = GetGuardCommand(connection);
        Check(connection, command.ExecuteScalar());
    }

    private static DbCommand GetGuardCommand(DbConnection connection)
    {
        var command = connection.CreateCommand();
        command.CommandText = "SELECT CONCAT(CONVERT(nvarchar(128),SERVERPROPERTY('MachineName')),'|',CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName')),'|',DB_NAME())";
        return command;
    }

    private void Check(DbConnection connection, object? value)
    {
        if (connection.Database != DatabaseName || value is not string actual ||
            !actual.Equals($"{Environment.MachineName}|SQLEXPRESS|{DatabaseName}", StringComparison.OrdinalIgnoreCase))
            throw new Application.Users.AuthenticationUnavailableException();
    }

    private static InvalidOperationException InvalidConfiguration() =>
        new("Authentication testing requires its dedicated local SQL Express catalog and Windows authentication.");
}
