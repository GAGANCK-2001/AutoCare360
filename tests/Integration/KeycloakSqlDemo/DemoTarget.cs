using Microsoft.Data.SqlClient;

namespace AutoCare360.KeycloakSqlDemo;

internal static class DemoTarget
{
    internal const string Server = @"MSI\SQLEXPRESS";
    internal const string Catalog = "AutoCare360_PlatformDemo_Rerun_Integration";
    internal const string Issuer = "https://localhost:8443/realms/autocare360";
    internal static string Connection => new SqlConnectionStringBuilder { DataSource = Server, InitialCatalog = Catalog,
        IntegratedSecurity = true, Encrypt = true, TrustServerCertificate = true }.ConnectionString;

    internal static bool IsAllowed(string connection, string machine)
    {
        try
        {
            var sql = new SqlConnectionStringBuilder(connection);
            return string.Equals(machine, "MSI", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(sql.DataSource, Server, StringComparison.OrdinalIgnoreCase) && sql.InitialCatalog == Catalog &&
                sql.IntegratedSecurity && sql.UserID.Length == 0 && sql.Password.Length == 0 &&
                sql.AttachDBFilename.Length == 0 && sql.FailoverPartner.Length == 0 && !sql.UserInstance;
        }
        catch (ArgumentException) { return false; }
    }

    internal static bool IsLiveTarget(string? machine, string? instance, string? catalog) =>
        string.Equals(machine, "MSI", StringComparison.OrdinalIgnoreCase) &&
        string.Equals(instance, "SQLEXPRESS", StringComparison.OrdinalIgnoreCase) && catalog == Catalog;
}
