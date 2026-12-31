using AutoCare360.KeycloakSqlDemo;
using Microsoft.Data.SqlClient;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class KeycloakRequestSqlGuardTests
{
    [Fact]
    public void OnlyTheFixedIsolatedCatalogAndServerAreAccepted()
    {
        var ok = KeycloakRequestTarget.Connection(KeycloakRequestTarget.Catalog);
        Assert.True(KeycloakRequestTarget.Allowed(ok));
        Assert.False(KeycloakRequestTarget.Allowed(ok.Replace(KeycloakRequestTarget.Catalog, "AutoCare360")));
        Assert.False(KeycloakRequestTarget.Allowed(ok.Replace(KeycloakRequestTarget.Catalog, BoundSessionTarget.Catalog)));
        Assert.False(KeycloakRequestTarget.Allowed(ok.Replace(@"MSI\SQLEXPRESS", @".\SQLEXPRESS")));
        Assert.False(KeycloakRequestTarget.Allowed(ok + ";AttachDbFilename=C:\\synthetic.mdf"));
        Assert.False(KeycloakRequestTarget.Allowed(ok + ";Failover Partner=OTHER"));
        Assert.Throws<InvalidOperationException>(() => KeycloakRequestTarget.Connection("AutoCare360"));
    }

    [Theory]
    [InlineData("SELECT * FROM [PlatformAccessAssignments] WHERE [Id]=@id")]
    [InlineData("INSERT INTO [ServiceRequests] ([Id]) VALUES (@id)")]
    [InlineData("INSERT INTO [PlatformOperationAuditEvents] ([Id]) VALUES (@id)")]
    [InlineData("UPDATE [ServiceRequestCounters] SET [NextNumber]=@value WHERE [TenantId]=@id")]
    [InlineData("UPDATE [ServiceRequests] SET [Status]=@value WHERE [Id]=@id AND [TenantId]=@tenant AND [RowVersion]=@version")]
    public void FixtureStatementsAreAllowed(string sql) => KeycloakRequestCommandGuard.Check(new SqlCommand(sql), Guid.NewGuid());

    [Theory]
    [InlineData("DELETE FROM [ServiceRequestReplays]")]
    [InlineData("UPDATE [ServiceRequests] SET [CreatedById]=@id")]
    [InlineData("UPDATE [PlatformOperationAuditEvents] SET [Outcome]=1")]
    [InlineData("SELECT * FROM [EmployeeAccounts]")]
    [InlineData("SELECT * FROM [ServiceRequests]; DROP TABLE [Tenants]")]
    [InlineData("EXEC sp_executesql @sql")]
    [InlineData("CREATE DATABASE [Other]")]
    public void OtherTablesOrOperationsAreRejected(string sql) =>
        Assert.Throws<InvalidOperationException>(() => KeycloakRequestCommandGuard.Check(new SqlCommand(sql), Guid.NewGuid()));

    [Fact]
    public void AllocationLockIsRestrictedToExactSyntheticGarage()
    {
        var tenant = Guid.NewGuid();
        using var command = new SqlCommand("DECLARE @result int; EXEC @result = sp_getapplock @Resource=@p0, @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=10000; IF @result < 0 THROW 51001, 'Request allocation lock unavailable.', 1;");
        command.Parameters.AddWithValue("@p0", "service-requests:" + tenant.ToString("N"));
        KeycloakRequestCommandGuard.Check(command, tenant);
        Assert.Throws<InvalidOperationException>(() => KeycloakRequestCommandGuard.Check(command, Guid.NewGuid()));
    }
    [Fact]
    public void EstimateAllocationIsRestrictedToExactSyntheticGarage()
    {
        var tenant = Guid.NewGuid();
        using var command = new SqlCommand("DECLARE @r int; EXEC @r = sp_getapplock @Resource=@p0, @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=10000; IF @r < 0 THROW 51003, 'Estimate lock unavailable.', 1;");
        command.Parameters.AddWithValue("@p0", "estimates:" + tenant.ToString("N"));
        KeycloakRequestCommandGuard.Check(command, tenant);
        Assert.Throws<InvalidOperationException>(() => KeycloakRequestCommandGuard.Check(command, Guid.NewGuid()));
    }
}
