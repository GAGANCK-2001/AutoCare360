
using AutoCare360.Domain.Users;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class EmployeeSessionTests
{
    private static readonly DateTime Start = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void IdleExpiryIsExclusiveAndCannotBeRenewed()
    {
        var session = Session();
        Assert.True(session.IsLive(Start.AddMinutes(29)));
        Assert.False(session.TryRenew(Start.AddMinutes(30), TimeSpan.FromMinutes(30)));
        Assert.Equal(Start, session.LastActivityAtUtc);
    }

    [Fact]
    public void RenewalCapsAtAbsoluteExpiryAndNeverMovesActivityBackward()
    {
        var session = Session();
        for (var minute = 20; minute < 480; minute += 20)
            Assert.True(session.TryRenew(Start.AddMinutes(minute), TimeSpan.FromMinutes(30)));
        Assert.True(session.TryRenew(Start.AddMinutes(450), TimeSpan.FromMinutes(30)));
        Assert.Equal(Start.AddMinutes(460), session.LastActivityAtUtc);
        Assert.Equal(Start.AddHours(8), session.IdleExpiresAtUtc);
        Assert.False(session.TryRenew(Start.AddHours(8), TimeSpan.FromMinutes(30)));
    }

    [Fact]
    public void RevocationIsIdempotentAndTerminal()
    {
        var session = Session();
        session.Revoke(Start.AddMinutes(1));
        session.Revoke(Start.AddMinutes(2));
        Assert.Equal(Start.AddMinutes(1), session.RevokedAtUtc);
        Assert.False(session.TryRenew(Start.AddMinutes(3), TimeSpan.FromMinutes(30)));
    }

    [Fact]
    public void AccountScopeStateAndSecurityVersionAreRequired()
    {
        var tenant = new Tenant("test", "Synthetic");
        var other = new Tenant("other", "Synthetic");
        var employee = new UserAccount(tenant.Id, "worker", "Worker");
        employee.Activate("synthetic");
        var session = new EmployeeSession("session", tenant.Id, employee.Id, employee.SecurityVersion, [1],
            Start, TimeSpan.FromMinutes(30), TimeSpan.FromHours(8));

        Assert.True(session.IsFor(employee, tenant));
        Assert.False(session.IsFor(employee, other));
        employee.AssignRole(tenant.Id, RoleCatalog.ServiceAdvisor);
        Assert.False(session.IsFor(employee, tenant));
        employee.Deactivate();
        Assert.False(session.IsFor(employee, tenant));
    }

    private static EmployeeSession Session() =>
        new("session", Guid.NewGuid(), Guid.NewGuid(), 0, [1], Start, TimeSpan.FromMinutes(30), TimeSpan.FromHours(8));
}
