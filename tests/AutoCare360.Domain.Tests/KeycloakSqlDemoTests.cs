using System.Security.Claims;
using System.Net;
using AutoCare360.KeycloakSqlDemo;
using AutoCare360.Application.Users;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class KeycloakSqlDemoTests
{
    [Fact]
    public async Task CallbackDiagnosticsReportOnlyFixedCategoriesAndPreserveTheNormalHandler()
    {
        var reports = new List<string>();
        var handler = new DemoCallbackDiagnostics(reports.Add);
        var context = new DefaultHttpContext(); context.Request.Path = "/api/v1/auth/platform/callback";
        context.Request.QueryString = new QueryString("?code=synthetic-secret");
        Assert.False(await handler.TryHandleAsync(context, new InvalidOperationException("synthetic-secret-token-subject"), default));
        Assert.Equal(new[] { "DEMO_CALLBACK_FAILURE=invalid-operation" }, reports);
        context.Request.Path = "/api/v1/auth/platform/session";
        Assert.False(await handler.TryHandleAsync(context, new Exception("synthetic-secret"), default));
        Assert.Single(reports);
    }

    [Theory]
    [InlineData("GRANT", true)]
    [InlineData("grant", true)]
    [InlineData(" Grant ", true)]
    [InlineData("grant extra", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void GrantRequiresTheCompleteConfirmationWord(string? input, bool expected) =>
        Assert.Equal(expected, OperatorConfirmation.IsGrant(input));

    [Theory]
    [InlineData("REVOKE", true)]
    [InlineData("revoke", true)]
    [InlineData("revoke extra", false)]
    [InlineData(null, false)]
    public void RevokeRequiresTheCompleteConfirmationWord(string? input, bool expected) =>
        Assert.Equal(expected, OperatorConfirmation.IsRevoke(input));

    [Fact]
    public void TargetIsFixedAndRejectsOtherInstancesCatalogsAndCredentialModes()
    {
        Assert.True(DemoTarget.IsAllowed(DemoTarget.Connection, "MSI"));
        Assert.False(DemoTarget.IsAllowed(DemoTarget.Connection, "OTHER"));
        Assert.False(DemoTarget.IsAllowed(DemoTarget.Connection.Replace(DemoTarget.Catalog, "AutoCare360"), "MSI"));
        Assert.False(DemoTarget.IsAllowed(DemoTarget.Connection.Replace(DemoTarget.Catalog, "AutoCare360_PlatformDemo_Integration"), "MSI"));
        Assert.False(DemoTarget.IsAllowed(DemoTarget.Connection.Replace(DemoTarget.Server, @".\SQLEXPRESS"), "MSI"));
        Assert.False(DemoTarget.IsAllowed(DemoTarget.Connection + ";User ID=synthetic", "MSI"));
        Assert.False(DemoTarget.IsAllowed(DemoTarget.Connection + ";Failover Partner=OTHER", "MSI"));
        Assert.False(DemoTarget.IsAllowed(DemoTarget.Connection + ";AttachDbFilename=C:\\other.mdf", "MSI"));
        Assert.False(DemoTarget.IsAllowed(DemoTarget.Connection + ";User Instance=true", "MSI"));
        Assert.True(DemoTarget.IsLiveTarget("MSI", "SQLEXPRESS", DemoTarget.Catalog));
        Assert.False(DemoTarget.IsLiveTarget("MSI", "OTHER", DemoTarget.Catalog));
        Assert.False(DemoTarget.IsLiveTarget("MSI", "SQLEXPRESS", "AutoCare360"));
    }

    [Fact]
    public void OnlyValidatedPlatformTicketCanBindAndGateRequiresFreshValidation()
    {
        var clock = new Clock(); var session = new DemoSession(clock);
        session.Observe(AuthenticateResult.NoResult(), "cookie-one");
        session.Observe(Ticket(clock, scheme: "EmployeeSession"), "cookie-one");
        session.Observe(Ticket(clock, issuer: "https://localhost:8443/realms/wrong"), "cookie-one");
        session.Observe(Ticket(clock, subject: "invalid\nsubject"), "cookie-one");
        session.Observe(Ticket(clock), "invalid\ncookie");
        var duplicate = new ClaimsPrincipal(new ClaimsIdentity([new Claim("platform-provider-issuer", DemoTarget.Issuer),
            new Claim("sub", "one"), new Claim("sub", "two")], "LocalPlatformSession"));
        session.Observe(AuthenticateResult.Success(new AuthenticationTicket(duplicate,
            new AuthenticationProperties { ExpiresUtc = clock.Now.AddMinutes(10) }, "LocalPlatformSession")), "cookie-one");
        Assert.Null(session.Snapshot());
        Assert.Equal(DemoSessionStatus.NotCaptured, session.Status());
        session.Observe(Ticket(clock), "cookie-one");
        var first = session.Snapshot()!.Value;
        Assert.Equal(DemoSessionStatus.Valid, session.Status());
        Assert.False(session.Allows("cookie-one"));
        Assert.False(session.Enable(first.Identity, first.Cookie, first.Validations));
        session.Observe(Ticket(clock, subject: "other-subject"), "cookie-two");
        Assert.Equal(first.Identity, session.Snapshot()!.Value.Identity);
        Assert.False(session.Enable(first.Identity, first.Cookie, first.Validations));
        session.Observe(Ticket(clock), "cookie-one");
        Assert.True(session.Enable(first.Identity, first.Cookie, first.Validations));
        Assert.True(session.Allows("cookie-one"));
        Assert.False(session.Allows("cookie-two"));
        session.Disable();
        Assert.False(session.Allows("cookie-one"));
    }

    [Fact]
    public void PendingSessionExpiresAndCannotBeReenabled()
    {
        var clock = new Clock(); var session = new DemoSession(clock);
        session.Observe(Ticket(clock), "cookie");
        var snapshot = session.Snapshot()!.Value;
        Assert.Equal(TimeSpan.FromMinutes(5), session.Remaining());
        clock.Now = clock.Now.AddMinutes(5);
        session.Observe(Ticket(clock), "cookie");
        Assert.Null(session.Snapshot());
        Assert.Equal(DemoSessionStatus.Expired, session.Status());
        Assert.False(session.Enable(snapshot.Identity, snapshot.Cookie, snapshot.Validations));
        Assert.False(session.Allows("cookie"));
        Assert.Equal(TimeSpan.Zero, session.Remaining());
    }

    [Fact]
    public async Task DirectoryReturnsOnlyThePinnedSyntheticGarageAndWorkshopMetadata()
    {
        var north = new DemoGarage(new(Guid.NewGuid(), "PDEMO-NORTH", "Synthetic North", true), new(Guid.NewGuid(), "NORTH", "Synthetic North Workshop"));
        var south = new DemoGarage(new(Guid.NewGuid(), "PDEMO-SOUTH", "Synthetic South", true), new(Guid.NewGuid(), "SOUTH", "Synthetic South Workshop"));
        var source = new DirectoryStub { Page = new([north.Garage, south.Garage], 1, 20, 2),
            Detail = new(north.Garage.Id, north.Garage.Code, north.Garage.Name, true, new([north.Workshop], 1, 20, 1)) };
        var directory = new DemoDirectory(source, new(north, south));
        Assert.Equal(2, (await directory.ListAsync(1, 20, default)).Items.Count);
        Assert.NotNull(await directory.FindAsync(north.Garage.Id, 1, 20, default));
        Assert.Null(await directory.FindAsync(Guid.NewGuid(), 1, 20, default));
        Assert.Equal(1, source.DetailCalls);
        source.Page = new([north.Garage with { Name = "Unexpected" }, south.Garage], 1, 20, 2);
        await Assert.ThrowsAsync<InvalidOperationException>(() => directory.ListAsync(1, 20, default));
        source.Page = new([north.Garage, south.Garage], 1, 20, 3);
        await Assert.ThrowsAsync<InvalidOperationException>(() => directory.ListAsync(1, 20, default));
        source.Detail = source.Detail! with { Workshops = new([south.Workshop], 1, 20, 1) };
        await Assert.ThrowsAsync<InvalidOperationException>(() => directory.FindAsync(north.Garage.Id, 1, 20, default));
    }

    [Fact]
    public async Task HostBoundaryAllowsOnlyLocalHttpsAndNarrowDemoRoutes()
    {
        using var services = new ServiceCollection().AddSingleton<IAuthenticationService>(new NoAuthentication()).BuildServiceProvider();
        var app = new ApplicationBuilder(services);
        new DemoBoundary(new DemoSession(TimeProvider.System)).Configure(next => next.Run(context =>
        { context.Response.StatusCode = 204; return Task.CompletedTask; }))(app);
        var pipeline = app.Build();
        async Task<int> Invoke(string path, string method = "GET", string host = "localhost:55643", string scheme = "https", string remote = "127.0.0.1")
        {
            var context = new DefaultHttpContext { RequestServices = services };
            context.Request.Path = path; context.Request.Method = method; context.Request.Host = HostString.FromUriComponent(host);
            context.Request.Scheme = scheme; context.Connection.LocalIpAddress = IPAddress.Loopback;
            context.Connection.RemoteIpAddress = IPAddress.Parse(remote);
            await pipeline(context); return context.Response.StatusCode;
        }
        Assert.Equal(204, await Invoke("/api/v1/auth/platform/sign-in"));
        Assert.Equal(204, await Invoke("/api/v1/auth/platform/session"));
        Assert.Equal(204, await Invoke("/api/v1/platform/garages"));
        Assert.Equal(204, await Invoke("/api/v1/auth/platform/logout", "POST"));
        Assert.Equal(404, await Invoke("/api/v1/platform/garages", "POST"));
        Assert.Equal(404, await Invoke("/api/v1/customers"));
        Assert.Equal(403, await Invoke("/api/v1/auth/platform/sign-in", host: "127.0.0.1:55643"));
        Assert.Equal(403, await Invoke("/api/v1/auth/platform/sign-in", host: "localhost:443"));
        Assert.Equal(403, await Invoke("/api/v1/auth/platform/sign-in", scheme: "http"));
        Assert.Equal(403, await Invoke("/api/v1/auth/platform/sign-in", remote: "192.0.2.1"));
    }

    private sealed class NoAuthentication : IAuthenticationService
    {
        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme) => Task.FromResult(AuthenticateResult.NoResult());
        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
    }

    private sealed class DirectoryStub : IPlatformGarageDirectory
    {
        internal required PlatformGaragePage Page { get; set; }
        internal PlatformGarageDetail? Detail { get; set; }
        internal int DetailCalls { get; private set; }
        public Task<PlatformGaragePage> ListAsync(int pageNumber, int pageSize, CancellationToken ct) => Task.FromResult(Page);
        public Task<PlatformGarageDetail?> FindAsync(Guid garageId, int pageNumber, int pageSize, CancellationToken ct)
        { DetailCalls++; return Task.FromResult(Detail); }
    }

    private static AuthenticateResult Ticket(Clock clock, string scheme = "LocalPlatformSession",
        string issuer = DemoTarget.Issuer, string subject = "synthetic-subject")
    {
        var identity = new ClaimsIdentity([new Claim("platform-provider-issuer", issuer), new Claim("sub", subject)], scheme);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity),
            new AuthenticationProperties { ExpiresUtc = clock.Now.AddMinutes(30) }, scheme));
    }

    private sealed class Clock : TimeProvider
    {
        internal DateTimeOffset Now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
