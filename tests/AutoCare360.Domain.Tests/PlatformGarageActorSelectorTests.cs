using System.Security.Claims;
using AutoCare360.Api.Security;
using AutoCare360.Application.Users;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class PlatformGarageActorSelectorTests
{
    private const string Issuer = "https://localhost:8443/realms/autocare360";
    private static readonly PlatformIdentityKey Identity = new(Issuer, "synthetic-subject");
    private static readonly Guid AssignmentId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid North = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid South = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");

    [Fact]
    public async Task ValidatedPlatformSessionSelectsOnlyAnActiveGarageAndRechecksAssignment()
    {
        var reader = new Reader { Values = [Assignment()] };
        var audit = new Audit(); var garages = new Garages();
        Assert.Equal(new PlatformGarageActor(AssignmentId, North), await Select(Session(), reader, garages, audit, North));
        Assert.Null(await Select(Session(), reader, garages, audit, South));
        reader.Values = [Assignment() with { IsActive = false }];
        Assert.Null(await Select(Session(), reader, garages, audit, North));
        Assert.Equal(new[] { true, false, false }, audit.Events.Select(e => e.Eligible));
        Assert.Equal(AssignmentId, audit.Events[0].AssignmentId);
        Assert.Equal(North, audit.Events[0].GarageId);
    }

    [Fact]
    public async Task EmployeeAndForgedClaimsCannotActAsPlatform()
    {
        var forged = Principal("EmployeeSession");
        var reader = new Reader { Values = [Assignment()] }; var audit = new Audit();
        Assert.Null(await Select(AuthenticateResult.NoResult(), reader, new Garages(), audit, North, forged));
        Assert.Null(await Select(AuthenticateResult.Success(new AuthenticationTicket(forged, "EmployeeSession")), reader, new Garages(), audit, North, forged));
        Assert.Equal(0, reader.Calls);
    }

    [Fact]
    public async Task MissingAmbiguousWrongPermissionOrUnavailableAssignmentsDeny()
    {
        var audit = new Audit(); var reader = new Reader(); var garages = new Garages();
        Assert.Null(await Select(Session(), reader, garages, audit, North));
        reader.Values = [Assignment(), Assignment() with { IsActive = false }];
        Assert.Null(await Select(Session(), reader, garages, audit, North));
        reader.Values = [Assignment() with { Permission = PlatformPermission.GarageDirectoryRead }];
        Assert.Null(await Select(Session(), reader, garages, audit, North));
        reader.Values = [Assignment() with { Identity = Identity with { SubjectId = "other" } }];
        Assert.Null(await Select(Session(), reader, garages, audit, North));
        reader.Failure = true;
        Assert.Null(await Select(Session(), reader, garages, audit, North));
        Assert.All(audit.Events, e => Assert.False(e.Eligible));
    }

    [Fact]
    public async Task WrongIssuerInvalidTargetAndAuditFailureDeny()
    {
        var reader = new Reader { Values = [Assignment()] };
        Assert.Null(await Select(Session("https://localhost:8443/realms/wrong"), reader, new Garages(), new Audit(), North));
        Assert.Null(await Select(Session(), reader, new Garages(), new Audit(), Guid.Empty));
        Assert.Null(await Select(Session(), reader, new Garages(), new Audit { Failure = true }, North));
    }

    private static PlatformAccessAssignment Assignment() => new(AssignmentId, Identity, PlatformPermission.SuperAdministrator, true);
    private static ClaimsPrincipal Principal(string type, string issuer = Issuer) => new(new ClaimsIdentity(
        [new Claim("platform-provider-issuer", issuer), new Claim("sub", Identity.SubjectId)], type));
    private static AuthenticateResult Session(string issuer = Issuer) => AuthenticateResult.Success(
        new AuthenticationTicket(Principal("LocalPlatformSession", issuer), "LocalPlatformSession"));

    private static async Task<PlatformGarageActor?> Select(AuthenticateResult result, Reader reader, Garages garages, Audit audit,
        Guid garageId, ClaimsPrincipal? caller = null)
    {
        using var services = new ServiceCollection().AddSingleton<IAuthenticationService>(new Auth(result)).BuildServiceProvider();
        var http = new DefaultHttpContext { RequestServices = services, User = caller ?? new ClaimsPrincipal() };
        return await new PlatformGarageActorSelector(Issuer, reader, garages, audit).SelectAsync(http, garageId, Guid.NewGuid(), default);
    }

    private sealed class Reader : IPlatformAssignmentReader
    {
        public IReadOnlyList<PlatformAccessAssignment> Values { get; set; } = [];
        public bool Failure { get; set; }
        public int Calls { get; private set; }
        public Task<IReadOnlyList<PlatformAccessAssignment>> FindAsync(PlatformIdentityKey identity, PlatformPermission permission, CancellationToken ct)
        {
            Calls++;
            Assert.Equal(PlatformPermission.SuperAdministrator, permission);
            if (Failure) throw new InvalidOperationException();
            return Task.FromResult(Values);
        }
    }
    private sealed class Garages : IPlatformGarageSelectionReader
    {
        public Task<bool> IsActiveGarageAsync(Guid garageId, CancellationToken ct) => Task.FromResult(garageId == North);
    }
    private sealed class Audit : IPlatformGarageSelectionAudit
    {
        public List<PlatformGarageSelectionAudit> Events { get; } = [];
        public bool Failure { get; set; }
        public Task RecordAsync(PlatformGarageSelectionAudit selection, CancellationToken ct)
        {
            if (Failure) throw new InvalidOperationException();
            Events.Add(selection); return Task.CompletedTask;
        }
    }
    private sealed class Auth(AuthenticateResult result) : IAuthenticationService
    {
        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme) => Task.FromResult(scheme == "LocalPlatformSession" ? result : AuthenticateResult.NoResult());
        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
    }
}
