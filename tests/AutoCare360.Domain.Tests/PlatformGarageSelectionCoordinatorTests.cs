using System.Security.Claims;
using AutoCare360.Api.Security;
using AutoCare360.Application.Users;
using AutoCare360.Application.ServiceRequests;
using AutoCare360.Domain.Service;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class PlatformGarageSelectionCoordinatorTests
{
    private const string Issuer = "https://localhost:8443/realms/autocare360";
    private static readonly PlatformIdentityKey Identity = new(Issuer, "synthetic-subject");
    private static readonly Guid North = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid South = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");

    [Fact]
    public async Task SelectionIsBoundToAuthenticatedSessionAndRevalidatedOnDisplay()
    {
        var store = new Store(); var coordinator = new PlatformGarageSelectionCoordinator(store, TimeProvider.System);
        var firstId = Guid.NewGuid(); var secondId = Guid.NewGuid();
        using var first = Context(Session(Identity), new(firstId, Identity));
        using var second = Context(Session(Identity), new(secondId, Identity));
        Assert.True(await coordinator.SelectAsync(first.Http, North, default));
        Assert.Equal(North, await coordinator.SelectedGarageAsync(first.Http, default));
        Assert.Null(await coordinator.SelectedGarageAsync(second.Http, default));
        Assert.True(await coordinator.SelectAsync(second.Http, South, default));
        Assert.Equal(South, await coordinator.SelectedGarageAsync(second.Http, default));
        Assert.Equal(North, await coordinator.SelectedGarageAsync(first.Http, default));
        store.Current = false;
        Assert.Null(await coordinator.SelectedGarageAsync(first.Http, default));
    }

    [Fact]
    public async Task FailedSwitchClearsPriorSelectionAndAuditFailureDenies()
    {
        var store = new Store(); var coordinator = new PlatformGarageSelectionCoordinator(store, TimeProvider.System);
        using var context = Context(Session(Identity), new(Guid.NewGuid(), Identity));
        Assert.True(await coordinator.SelectAsync(context.Http, North, default));
        store.Failure = true;
        Assert.False(await coordinator.SelectAsync(context.Http, South, default));
        store.Failure = false;
        Assert.Null(await coordinator.SelectedGarageAsync(context.Http, default));
        Assert.False(await coordinator.SelectAsync(context.Http, Guid.Empty, default));
    }

    [Fact]
    public async Task ForgedClaimsOrMismatchedBoundIdentityCannotReachTheStore()
    {
        var store = new Store(); var coordinator = new PlatformGarageSelectionCoordinator(store, TimeProvider.System);
        var forged = Principal(Identity, "EmployeeSession");
        using var noCookie = Context(AuthenticateResult.NoResult(), new(Guid.NewGuid(), Identity), forged);
        Assert.False(await coordinator.SelectAsync(noCookie.Http, North, default));
        using var wrongScheme = Context(AuthenticateResult.Success(new AuthenticationTicket(forged, "EmployeeSession")), new(Guid.NewGuid(), Identity), forged);
        Assert.False(await coordinator.SelectAsync(wrongScheme.Http, North, default));
        using var wrongIdentity = Context(Session(Identity), new(Guid.NewGuid(), Identity with { SubjectId = "other" }));
        Assert.False(await coordinator.SelectAsync(wrongIdentity.Http, North, default));
        using var noBoundState = Context(Session(Identity), null);
        Assert.False(await coordinator.SelectAsync(noBoundState.Http, North, default));
        Assert.Equal(0, store.SelectCalls);
    }

    [Fact]
    public async Task OperationLeasePinsTheAuthenticatedSessionsGarageUntilCallbackFinishes()
    {
        var coordinator = new PlatformGarageSelectionCoordinator(new Store(), TimeProvider.System);
        var id = Guid.NewGuid();
        using var first = Context(Session(Identity), new(id, Identity));
        using var second = Context(Session(Identity), new(id, Identity));
        Assert.True(await coordinator.SelectAsync(first.Http, North, default));
        first.Http.Request.Path = "/api/v1/platform/workspace/customers";
        first.Http.Request.Headers["X-Platform-Garage"] = North.ToString();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var operation = coordinator.WithSelectedGarageAsync(first.Http, async (session, selection, _) =>
        {
            Assert.Equal(id, session.Id);
            Assert.Equal(North, selection.GarageId);
            entered.SetResult();
            await release.Task;
            return true;
        }, default);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var change = coordinator.SelectAsync(second.Http, South, default);
        Assert.False(change.IsCompleted);
        release.SetResult();
        Assert.True(await operation);
        Assert.True(await change);
        Assert.Equal(South, await coordinator.SelectedGarageAsync(first.Http, default));
        var calledAfterSwitch = false;
        Assert.False(await coordinator.WithSelectedGarageAsync(first.Http, (_, _, _) => { calledAfterSwitch = true; return Task.FromResult(true); }, default));
        Assert.False(calledAfterSwitch);
    }

    [Fact]
    public async Task WorkspaceRejectsMissingAmbiguousAndStaleExpectedGarageUnderSelectionGate()
    {
        var coordinator = new PlatformGarageSelectionCoordinator(new Store(), TimeProvider.System);
        var id = Guid.NewGuid();
        using var first = Context(Session(Identity), new(id, Identity));
        using var second = Context(Session(Identity), new(id, Identity));
        first.Http.Request.Path = "/api/v1/platform/workspace/customers";
        Assert.True(await coordinator.SelectAsync(first.Http, North, default));
        var calls = 0;
        Task<bool> Execute(DatabaseBoundPlatformTicketStore.BoundSession _, PlatformGarageSelection selected, CancellationToken __)
        { calls++; Assert.Equal(North, selected.GarageId); return Task.FromResult(true); }
        Assert.False(await coordinator.WithSelectedGarageAsync(first.Http, Execute, default));
        first.Http.Request.Headers["X-Platform-Garage"] = new Microsoft.Extensions.Primitives.StringValues([North.ToString(), South.ToString()]);
        Assert.False(await coordinator.WithSelectedGarageAsync(first.Http, Execute, default));
        first.Http.Request.Headers["X-Platform-Garage"] = North.ToString();
        Assert.True(await coordinator.WithSelectedGarageAsync(first.Http, Execute, default));
        Assert.True(await coordinator.SelectAsync(second.Http, South, default));
        Assert.False(await coordinator.WithSelectedGarageAsync(first.Http, Execute, default));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task OperationLeaseRequiresCookieAndSelectionAndReleasesAfterFailure()
    {
        var coordinator = new PlatformGarageSelectionCoordinator(new Store(), TimeProvider.System);
        var id = Guid.NewGuid();
        using var authenticated = Context(Session(Identity), new(id, Identity));
        using var forged = Context(AuthenticateResult.NoResult(), new(id, Identity), Principal(Identity, "EmployeeSession"));
        var called = false;
        Task<bool> Operation(DatabaseBoundPlatformTicketStore.BoundSession _, PlatformGarageSelection __, CancellationToken ___)
        { called = true; throw new InvalidOperationException("synthetic failure"); }
        Assert.False(await coordinator.WithSelectedGarageAsync(authenticated.Http, Operation, default));
        Assert.False(await coordinator.WithSelectedGarageAsync(forged.Http, Operation, default));
        Assert.False(called);
        Assert.True(await coordinator.SelectAsync(authenticated.Http, North, default));
        Assert.False(await coordinator.WithSelectedGarageAsync(forged.Http, Operation, default));
        Assert.False(called);
        Assert.False(await coordinator.WithSelectedGarageAsync(authenticated.Http, Operation, default));
        Assert.True(called);
        Assert.True(await coordinator.SelectAsync(authenticated.Http, South, default));
    }

    [Fact]
    public async Task ValidatedOperationPropagatesSafeBusinessErrorsAndReleasesSelection()
    {
        var coordinator = new PlatformGarageSelectionCoordinator(new Store(), TimeProvider.System);
        using var context = Context(Session(Identity), new(Guid.NewGuid(), Identity));
        Assert.True(await coordinator.SelectAsync(context.Http, North, default));
        Task<bool> Conflict(DatabaseBoundPlatformTicketStore.BoundSession _, PlatformGarageSelection __, CancellationToken ___) =>
            throw new ServiceRequestConflictException("Synthetic conflict");
        Task<bool> Invalid(DatabaseBoundPlatformTicketStore.BoundSession _, PlatformGarageSelection __, CancellationToken ___) =>
            throw new ServiceRequestValidationException(new Dictionary<string, string[]> { ["key"] = ["invalid"] });
        await Assert.ThrowsAsync<ServiceRequestConflictException>(() => coordinator.WithSelectedGarageAsync(context.Http, Conflict, default));
        await Assert.ThrowsAsync<ServiceRequestValidationException>(() => coordinator.WithSelectedGarageAsync(context.Http, Invalid, default));
        Assert.True(await coordinator.SelectAsync(context.Http, South, default));
    }

    [Fact]
    public async Task BusySessionDoesNotBlockAnotherSession()
    {
        var coordinator = new PlatformGarageSelectionCoordinator(new Store(), TimeProvider.System);
        using var first = Context(Session(Identity), new(Guid.NewGuid(), Identity));
        using var other = Context(Session(Identity), new(Guid.NewGuid(), Identity));
        Assert.True(await coordinator.SelectAsync(first.Http, North, default));
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var operation = coordinator.WithSelectedGarageAsync(first.Http, async (_, _, _) =>
        { entered.SetResult(); await release.Task; return true; }, default);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            Assert.True(await coordinator.SelectAsync(other.Http, South, default).WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal(South, await coordinator.SelectedGarageAsync(other.Http, default).WaitAsync(TimeSpan.FromSeconds(5)));
        }
        finally { release.TrySetResult(); }
        Assert.True(await operation);
    }

    [Fact]
    public async Task CancelledWaiterDoesNotBreakSameSessionSerialization()
    {
        var coordinator = new PlatformGarageSelectionCoordinator(new Store(), TimeProvider.System);
        var id = Guid.NewGuid();
        using var first = Context(Session(Identity), new(id, Identity));
        using var waiting = Context(Session(Identity), new(id, Identity));
        Assert.True(await coordinator.SelectAsync(first.Http, North, default));
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var operation = coordinator.WithSelectedGarageAsync(first.Http, async (_, _, _) =>
        { entered.SetResult(); await release.Task; return true; }, default);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        using var cancellation = new CancellationTokenSource();
        var cancelledSwitch = coordinator.SelectAsync(waiting.Http, South, cancellation.Token);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelledSwitch);
        var nextSwitch = coordinator.SelectAsync(waiting.Http, South, default);
        Assert.False(nextSwitch.IsCompleted);
        release.SetResult();
        Assert.True(await operation);
        Assert.True(await nextSwitch);
        Assert.Equal(South, await coordinator.SelectedGarageAsync(first.Http, default));
    }

    [Fact]
    public async Task CapacityDeniesNewSessionsAndExpiredIdleSlotsAreReclaimed()
    {
        var clock = new TestClock(DateTimeOffset.UtcNow);
        var coordinator = new PlatformGarageSelectionCoordinator(new Store { Clock = clock }, clock);
        var contexts = Enumerable.Range(0, 101).Select(_ => Context(Session(Identity), new(Guid.NewGuid(), Identity))).ToArray();
        try
        {
            foreach (var context in contexts.Take(100)) Assert.True(await coordinator.SelectAsync(context.Http, North, default));
            Assert.False(await coordinator.SelectAsync(contexts[100].Http, North, default));
            clock.Now = clock.Now.AddMinutes(6);
            Assert.True(await coordinator.SelectAsync(contexts[100].Http, South, default));
            Assert.Null(await coordinator.SelectedGarageAsync(contexts[0].Http, default));
        }
        finally { foreach (var context in contexts) context.Dispose(); }
    }

    private static ClaimsPrincipal Principal(PlatformIdentityKey identity, string scheme) => new(new ClaimsIdentity(
        [new Claim("platform-provider-issuer", identity.Issuer), new Claim("sub", identity.SubjectId)], scheme));
    private static AuthenticateResult Session(PlatformIdentityKey identity) => AuthenticateResult.Success(
        new AuthenticationTicket(Principal(identity, PlatformAuthentication.CookieScheme), PlatformAuthentication.CookieScheme));
    private static TestContext Context(AuthenticateResult result, DatabaseBoundPlatformTicketStore.BoundSession? bound, ClaimsPrincipal? caller = null)
    {
        var services = new ServiceCollection().AddSingleton<IAuthenticationService>(new Auth(result, bound)).BuildServiceProvider();
        return new(services, new DefaultHttpContext { RequestServices = services, User = caller ?? new ClaimsPrincipal() });
    }
    private sealed record TestContext(ServiceProvider Services, DefaultHttpContext Http) : IDisposable { public void Dispose() => Services.Dispose(); }
    private sealed class Auth(AuthenticateResult result, DatabaseBoundPlatformTicketStore.BoundSession? bound) : IAuthenticationService
    {
        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme)
        {
            if (scheme == PlatformAuthentication.CookieScheme && bound is not null) context.Items[DatabaseBoundPlatformTicketStore.Current] = bound;
            return Task.FromResult(scheme == PlatformAuthentication.CookieScheme ? result : AuthenticateResult.NoResult());
        }
        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
    }
    private sealed class Store : IPlatformGarageSelectionStore
    {
        public TimeProvider Clock { get; set; } = TimeProvider.System;
        public bool Failure { get; set; }
        public bool Current { get; set; } = true;
        public int SelectCalls { get; private set; }
        public Task<PlatformGarageSelection?> SelectAsync(Guid sessionId, PlatformIdentityKey identity, Guid garageId, Guid correlationId, CancellationToken ct)
        {
            SelectCalls++;
            if (Failure) throw new InvalidOperationException("synthetic audit failure");
            return Task.FromResult<PlatformGarageSelection?>(new(garageId, Guid.NewGuid(), Clock.GetUtcNow().AddMinutes(5)));
        }
        public Task<bool> IsCurrentAsync(Guid sessionId, PlatformIdentityKey identity, PlatformGarageSelection selection, CancellationToken ct) => Task.FromResult(Current);
    }
    private sealed class TestClock(DateTimeOffset now) : TimeProvider
    {
        internal DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
