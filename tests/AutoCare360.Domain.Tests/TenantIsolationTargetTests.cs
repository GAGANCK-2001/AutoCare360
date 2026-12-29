using AutoCare360.Api.Security;
using Microsoft.Data.SqlClient;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class TenantIsolationTargetTests
{
    [Fact]
    public void HarnessAllowsOnlyTwoExplicitFixedCatalogs()
    {
        Assert.Equal(HarnessTarget.Original, HarnessTarget.Select(["--create-fresh"]));
        Assert.Equal(HarnessTarget.Rerun, HarnessTarget.Select(["--create-fresh", "--catalog-rerun"]));
        Assert.Contains(HarnessTarget.Rerun, HarnessTarget.CreateStatement(HarnessTarget.Rerun));
        Assert.Throws<ArgumentException>(() => HarnessTarget.Select(["--catalog-rerun"]));
        Assert.Throws<ArgumentException>(() => HarnessTarget.Select(["--create-fresh", "AutoCare360"]));
        Assert.Throws<ArgumentException>(() => HarnessTarget.CreateStatement("AutoCare360"));
    }

    [Fact]
    public void LiveConnectionIdentityRequiresExactMachineInstanceAndCatalog()
    {
        var catalog = HarnessTarget.Rerun;
        Assert.True(HarnessTarget.Matches("MSI", catalog, $"MSI|SQLEXPRESS|{catalog}", catalog));
        Assert.False(HarnessTarget.Matches("MSI", catalog, $"REMOTE|SQLEXPRESS|{catalog}", catalog));
        Assert.False(HarnessTarget.Matches("MSI", catalog, $"MSI|OTHER|{catalog}", catalog));
        Assert.False(HarnessTarget.Matches("MSI", catalog, $"MSI|SQLEXPRESS|{HarnessTarget.Original}", catalog));
        Assert.False(HarnessTarget.Matches("MSI", catalog, $"MSI|SQLEXPRESS|{catalog}", "AutoCare360"));
        Assert.False(HarnessTarget.Matches("MSI", "AutoCare360", "MSI|SQLEXPRESS|AutoCare360", "AutoCare360"));
    }

    [Fact]
    public void ApiGuardRequiresExplicitSwitchAndRejectsOtherConnectionsAndModes()
    {
        static string Connection(string server, string catalog, bool integrated = true) =>
            new SqlConnectionStringBuilder { DataSource = server, InitialCatalog = catalog, IntegratedSecurity = integrated }.ConnectionString;
        var allowed = Connection(@".\SQLEXPRESS", HarnessTarget.Rerun);
        var guard = new SqlAuthenticationDatabase(allowed, true, false, tenantIsolationRerun: true);
        Assert.Equal(HarnessTarget.Rerun, new SqlConnectionStringBuilder(guard.ConnectionString).InitialCatalog);
        Assert.Throws<InvalidOperationException>(() => new SqlAuthenticationDatabase(allowed, true, false));
        Assert.Throws<InvalidOperationException>(() => new SqlAuthenticationDatabase(allowed, false, false, tenantIsolationRerun: true));
        Assert.Throws<InvalidOperationException>(() => new SqlAuthenticationDatabase(allowed, true, true, tenantIsolationRerun: true));
        Assert.Throws<InvalidOperationException>(() => new SqlAuthenticationDatabase(allowed, true, false, true, true));
        foreach (var invalid in new[] { Connection(@".\SQLEXPRESS", HarnessTarget.Original), Connection(@".\SQLEXPRESS", "AutoCare360"),
                     Connection(@"remote\SQLEXPRESS", HarnessTarget.Rerun), Connection(@".\SQLEXPRESS", HarnessTarget.Rerun, false) })
            Assert.Throws<InvalidOperationException>(() => new SqlAuthenticationDatabase(invalid, true, false, tenantIsolationRerun: true));
    }
}
