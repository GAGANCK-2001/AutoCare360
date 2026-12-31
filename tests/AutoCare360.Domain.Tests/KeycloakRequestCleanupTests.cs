using AutoCare360.Application.Users;
using AutoCare360.KeycloakSqlDemo;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class KeycloakRequestCleanupTests
{
    private static readonly PlatformIdentityKey Identity = new("https://localhost:8443/realms/autocare360", "synthetic-subject");
    [Fact]
    public void OnlyExactAuditedGrantCanBeRevoked()
    {
        var id = Guid.NewGuid();
        var row = new PlatformAccessAssignment(id, Identity, PlatformPermission.SuperAdministrator, true, "AAAAAAAAAAA=");
        Assert.Equal(RequestCleanupDecision.Revoke, KeycloakRequestCleanup.Decide(Identity, [row], [id], false));
        Assert.Equal(RequestCleanupDecision.VerifyInactive, KeycloakRequestCleanup.Decide(Identity, [row with { IsActive = false }], [id], false));
        Assert.Equal(RequestCleanupDecision.Uncertain, KeycloakRequestCleanup.Decide(Identity, [row], [Guid.NewGuid()], false));
        Assert.Equal(RequestCleanupDecision.Uncertain, KeycloakRequestCleanup.Decide(Identity, [row, row], [id], false));
        Assert.Equal(RequestCleanupDecision.Uncertain, KeycloakRequestCleanup.Decide(Identity, [row], [id, id], false));
        Assert.Equal(RequestCleanupDecision.Uncertain, KeycloakRequestCleanup.Decide(Identity, [row with { Identity = Identity with { SubjectId = "other" } }], [id], false));
        Assert.Equal(RequestCleanupDecision.Uncertain, KeycloakRequestCleanup.Decide(Identity, [row with { Permission = PlatformPermission.GarageDirectoryRead }], [id], false));
        Assert.Equal(RequestCleanupDecision.Uncertain, KeycloakRequestCleanup.Decide(Identity, [row with { Revision = null }], [id], false));
    }
    [Fact]
    public void MissingGrantIsOnlySafeIfItsAuditIsAlsoAbsentAndMissingWasExpected()
    {
        Assert.Equal(RequestCleanupDecision.NoGrant, KeycloakRequestCleanup.Decide(Identity, [], [], true));
        Assert.Equal(RequestCleanupDecision.Uncertain, KeycloakRequestCleanup.Decide(Identity, [], [], false));
        Assert.Equal(RequestCleanupDecision.Uncertain, KeycloakRequestCleanup.Decide(Identity, [], [Guid.NewGuid()], true));
    }
}
