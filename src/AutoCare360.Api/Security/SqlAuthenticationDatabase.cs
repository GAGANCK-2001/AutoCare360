
using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace AutoCare360.Api.Security;

internal sealed class SqlAuthenticationDatabase : DbConnectionInterceptor
{
    private readonly string databaseName;

    internal SqlAuthenticationDatabase(string? connection, bool operationalEnabled, bool angularEnabled, bool serviceRequestValidation = false, bool tenantIsolationRerun = false)
    {
        databaseName = angularEnabled ? "AutoCare360_AC004E_Integration" :
            operationalEnabled ? "AutoCare360_AC004D_Integration" : "AutoCare360_AC004C_Integration";
        if (string.IsNullOrWhiteSpace(connection)) throw InvalidConfiguration();
        SqlConnectionStringBuilder source;
        try { source = new SqlConnectionStringBuilder(connection); }
        catch (ArgumentException) { throw InvalidConfiguration(); }

        if (tenantIsolationRerun)
        {
            if (!operationalEnabled || angularEnabled || serviceRequestValidation) throw InvalidConfiguration();
            databaseName = "AutoCare360_AC004D_Rerun_Integration";
        }
        else if (serviceRequestValidation && operationalEnabled && !angularEnabled)
            databaseName = IsHistoryValidationCatalog(source.InitialCatalog) || IsDeliveryValidationCatalog(source.InitialCatalog) || IsBillingValidationCatalog(source.InitialCatalog) || IsWorkValidationCatalog(source.InitialCatalog) || IsRepairOrderValidationCatalog(source.InitialCatalog) || IsEstimateValidationCatalog(source.InitialCatalog) || IsClaimsValidationCatalog(source.InitialCatalog) || IsInventoryValidationCatalog(source.InitialCatalog)
                ? source.InitialCatalog : "AutoCare360_AC005B_Integration";
        else if (angularEnabled && IsSecurityValidationCatalog(source.InitialCatalog))
            databaseName = source.InitialCatalog;

        if (source.InitialCatalog != databaseName || !source.IntegratedSecurity ||
            source.UserID.Length != 0 || source.Password.Length != 0 || source.AttachDBFilename.Length != 0 ||
            !new[] { @".\SQLEXPRESS", @"localhost\SQLEXPRESS", Environment.MachineName + @"\SQLEXPRESS" }
                .Contains(source.DataSource, StringComparer.OrdinalIgnoreCase))
            throw InvalidConfiguration();


        ConnectionString = new SqlConnectionStringBuilder
        {
            InitialCatalog = databaseName,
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
        if (connection.Database != databaseName || value is not string actual ||
            !actual.Equals($"{Environment.MachineName}|SQLEXPRESS|{databaseName}", StringComparison.OrdinalIgnoreCase))
            throw new Application.Users.AuthenticationUnavailableException();
    }

    private static bool IsRepairOrderValidationCatalog(string catalog)
    {
        const string prefix = "AutoCare360_AC006B_Integration_";
        return catalog.StartsWith(prefix, StringComparison.Ordinal) &&
            Guid.TryParseExact(catalog.AsSpan(prefix.Length), "N", out _);
    }

    private static bool IsEstimateValidationCatalog(string catalog)
    {
        const string prefix = "AutoCare360_AC007B_Integration_";
        return catalog.StartsWith(prefix, StringComparison.Ordinal) && Guid.TryParseExact(catalog.AsSpan(prefix.Length), "N", out _);
    }

    private static bool IsWorkValidationCatalog(string catalog)
    {
        const string prefix = "AutoCare360_AC010B_Integration_";
        return catalog.StartsWith(prefix, StringComparison.Ordinal) && Guid.TryParseExact(catalog.AsSpan(prefix.Length), "N", out _);
    }

    private static bool IsHistoryValidationCatalog(string catalog)
    {
        const string prefix = "AutoCare360_AC013B_Integration_";
        return catalog.StartsWith(prefix, StringComparison.Ordinal) && Guid.TryParseExact(catalog.AsSpan(prefix.Length), "N", out _);
    }

    private static bool IsDeliveryValidationCatalog(string catalog)
    {
        const string prefix = "AutoCare360_AC012B_Integration_";
        return catalog.StartsWith(prefix, StringComparison.Ordinal) && Guid.TryParseExact(catalog.AsSpan(prefix.Length), "N", out _);
    }

    private static bool IsBillingValidationCatalog(string catalog)
    {
        const string prefix = "AutoCare360_AC011C_Integration_";
        return catalog.StartsWith(prefix, StringComparison.Ordinal) && Guid.TryParseExact(catalog.AsSpan(prefix.Length), "N", out _);
    }
    private static bool IsInventoryValidationCatalog(string catalog)
    {
        const string prefix = "AutoCare360_AC009B_Integration_";
        return catalog.StartsWith(prefix, StringComparison.Ordinal) && Guid.TryParseExact(catalog.AsSpan(prefix.Length), "N", out _);
    }

    private static bool IsClaimsValidationCatalog(string catalog)
    {
        const string prefix = "AutoCare360_AC008B_Integration_";
        return catalog.StartsWith(prefix, StringComparison.Ordinal) && Guid.TryParseExact(catalog.AsSpan(prefix.Length), "N", out _);
    }

    private static bool IsSecurityValidationCatalog(string catalog)
    {
        const string prefix = "AutoCare360_AC004F_Followup_";
        return catalog == "AutoCare360_AC004F_Integration" ||
            (catalog.StartsWith(prefix, StringComparison.Ordinal) &&
             Guid.TryParseExact(catalog.AsSpan(prefix.Length), "N", out _));
    }

    private static InvalidOperationException InvalidConfiguration() =>
        new("Authentication testing requires its dedicated local SQL Express catalog and Windows authentication.");
}
