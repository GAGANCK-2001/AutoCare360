using AutoCare360.KeycloakSqlDemo;
using Microsoft.Data.SqlClient;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class BoundSessionSqlGuardTests
{
    [Fact]
    public void OnlyTheFixedIntegratedSecurityTargetIsAccepted()
    {
        var ok = BoundSessionTarget.Connection(BoundSessionTarget.Catalog);
        Assert.True(BoundSessionTarget.Allowed(ok));
        Assert.False(BoundSessionTarget.Allowed(ok.Replace(BoundSessionTarget.Catalog, "AutoCare360")));
        Assert.False(BoundSessionTarget.Allowed(ok.Replace(@"MSI\SQLEXPRESS", @".\SQLEXPRESS")));
        Assert.False(BoundSessionTarget.Allowed(ok + ";AttachDbFilename=C:\\synthetic.mdf"));
        Assert.False(BoundSessionTarget.Allowed(ok + ";Failover Partner=OTHER"));
        Assert.False(BoundSessionTarget.Allowed(ok.Replace("Integrated Security=True", "User ID=synthetic;Password=synthetic")));
        Assert.Throws<InvalidOperationException>(() => BoundSessionTarget.Connection("AutoCare360"));
    }

    [Theory]
    [InlineData("SELECT * FROM [PlatformSessions] WHERE [Id]=@id")]
    [InlineData("INSERT INTO [PlatformSessions] ([Id]) VALUES (@id); INSERT INTO [PlatformAccessAuditEvents] ([Id]) VALUES (@id)")]
    [InlineData("UPDATE [PlatformSessions] SET [RevokedAt]=@time WHERE [Id]=@id")]
    public void SessionQueriesAndAuditInsertsAreAccepted(string sql) => BoundSessionCommandGuard.Check(new SqlCommand(sql));

    [Theory]
    [InlineData("UPDATE [PlatformAccessAssignments] SET [IsActive]=1")]
    [InlineData("DELETE FROM [PlatformSessions]")]
    [InlineData("UPDATE [PlatformAccessAuditEvents] SET [Action]=1")]
    [InlineData("SELECT * FROM [PlatformSessions] JOIN [EmployeeAccounts] ON 1=1")]
    [InlineData("INSERT INTO [PlatformSessions] ([Id]) VALUES (@id); DROP TABLE [Tenants]")]
    [InlineData("EXEC sp_executesql @sql")]
    [InlineData("CREATE DATABASE [Other]; SELECT * FROM [PlatformSessions]")]
    public void OtherTablesAndDestructiveCommandsAreRejected(string sql) =>
        Assert.Throws<InvalidOperationException>(() => BoundSessionCommandGuard.Check(new SqlCommand(sql)));
}
