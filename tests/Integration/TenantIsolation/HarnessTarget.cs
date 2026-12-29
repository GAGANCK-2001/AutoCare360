internal static class HarnessTarget
{
    internal const string Original = "AutoCare360_AC004D_Integration";
    internal const string Rerun = "AutoCare360_AC004D_Rerun_Integration";

    internal static string Select(string[] args) => args switch
    {
        ["--create-fresh"] => Original,
        ["--create-fresh", "--catalog-rerun"] => Rerun,
        _ => throw new ArgumentException("Expected --create-fresh and optionally --catalog-rerun.")
    };

    internal static string CreateStatement(string catalog) => catalog switch
    {
        Original => "CREATE DATABASE [AutoCare360_AC004D_Integration]",
        Rerun => "CREATE DATABASE [AutoCare360_AC004D_Rerun_Integration]",
        _ => throw new ArgumentException("Unapproved test catalog.")
    };

    internal static bool Matches(string machine, string catalog, string? actual, string connectionDatabase) =>
        (catalog is Original or Rerun or "master") && connectionDatabase == catalog &&
        string.Equals(actual, $"{machine}|SQLEXPRESS|{catalog}", StringComparison.OrdinalIgnoreCase);
}
