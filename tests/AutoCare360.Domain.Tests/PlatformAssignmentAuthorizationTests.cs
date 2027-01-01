using System.Security.Claims;
using AutoCare360.Api.Security;
using AutoCare360.Application.Users;
using AutoCare360.Infrastructure.Persistence;
using AutoCare360.Infrastructure.Persistence.Repositories;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class PlatformAssignmentAuthorizationTests
{
    private const string Issuer = "https://localhost:8443/realms/autocare360";
    private static readonly PlatformIdentityKey Identity = new(Issuer, "synthetic-subject");
    private static readonly PlatformAccessAssignment Assignment = new(Guid.Parse("a1111111-1111-1111-1111-111111111111"), Identity, PlatformPermission.GarageDirectoryRead, true);

    [Fact]
    public async Task ValidatedSessionRequiresAssignmentOnEveryRequestAndRevocationDenies()
    {
        var reader = new Reader(); var audit = new Audit();
        Assert.False(await Check(Session(), reader, audit));
        reader.Values = [Assignment];
        Assert.True(await Check(Session(), reader, audit));
        reader.Values = [Assignment with { IsActive = false }];
        Assert.False(await Check(Session(), reader, audit));
        reader.Values = [];
        Assert.False(await Check(Session(), reader, audit));
        Assert.Equal(4, reader.Calls);
        Assert.Equal(new[] { PlatformAuditOutcome.Ineligible, PlatformAuditOutcome.Eligible, PlatformAuditOutcome.Ineligible, PlatformAuditOutcome.Ineligible }, audit.Events.Select(e => e.Outcome));
    }

    [Fact]
    public async Task ForgedCallerClaimsAndEmployeeTicketCannotAuthenticateAsPlatform()
    {
        var reader = new Reader { Values = [Assignment] }; var audit = new Audit();
        var forged = new ClaimsPrincipal(new ClaimsIdentity([new Claim("platform-provider-issuer", Issuer), new Claim("sub", Identity.SubjectId)], "EmployeeSession"));
        Assert.False(await Check(AuthenticateResult.NoResult(), reader, audit, forged));
        Assert.False(await Check(AuthenticateResult.Success(new AuthenticationTicket(forged, "EmployeeSession")), reader, audit, forged));
        Assert.Equal(0, reader.Calls);
    }

    [Fact]
    public async Task WrongIssuerSubjectAmbiguousUnavailableOrAuditFailureDeny()
    {
        var reader = new Reader { Values = [Assignment] };
        Assert.False(await Check(Session("https://localhost:8443/realms/wrong"), reader, new Audit()));
        Assert.False(await Check(Session(Issuer, "different-subject"), reader, new Audit()));
        reader.Values = [Assignment, Assignment with { IsActive = false }];
        Assert.False(await Check(Session(), reader, new Audit()));
        reader.Failure = true;
        Assert.False(await Check(Session(), reader, new Audit()));
        reader.Failure = false; reader.Values = [Assignment];
        Assert.False(await Check(Session(), reader, new Audit { Failure = true }));
    }

    [Fact]
    public async Task SuperAdministratorDirectoryEligibilityRequiresExactlyOneActiveMatchingAssignmentAndAudit()
    {
        var super = Assignment with { Permission = PlatformPermission.SuperAdministrator };
        var reader = new Reader { Values = [super] };
        var audit = new Audit();
        var evaluator = new PlatformAssignmentEvaluator(Issuer, reader, audit, TimeProvider.System);
        Assert.Equal(PlatformAssignmentEligibility.Eligible,
            await evaluator.EvaluateSuperAdministratorDirectoryAssignmentAsync(Identity, Guid.NewGuid(), default));
        Assert.Equal(super.Id, Assert.Single(audit.Events).AssignmentId);
        reader.Values = [super with { IsActive = false }];
        Assert.Equal(PlatformAssignmentEligibility.Ineligible,
            await evaluator.EvaluateSuperAdministratorDirectoryAssignmentAsync(Identity, Guid.NewGuid(), default));
        reader.Values = [super, super];
        Assert.Equal(PlatformAssignmentEligibility.Ineligible,
            await evaluator.EvaluateSuperAdministratorDirectoryAssignmentAsync(Identity, Guid.NewGuid(), default));
        reader.Values = [Assignment];
        Assert.Equal(PlatformAssignmentEligibility.Ineligible,
            await evaluator.EvaluateSuperAdministratorDirectoryAssignmentAsync(Identity, Guid.NewGuid(), default));
        reader.Values = [super];
        Assert.Equal(PlatformAssignmentEligibility.Ineligible,
            await new PlatformAssignmentEvaluator(Issuer, reader, new Audit { Failure = true }, TimeProvider.System)
                .EvaluateSuperAdministratorDirectoryAssignmentAsync(Identity, Guid.NewGuid(), default));
        reader.Failure = true;
        Assert.Equal(PlatformAssignmentEligibility.Ineligible,
            await evaluator.EvaluateSuperAdministratorDirectoryAssignmentAsync(Identity, Guid.NewGuid(), default));
    }

    [Fact]
    public async Task LocalWorkspacePolicyRequiresSuperAdministratorRatherThanDirectoryGrant()
    {
        var reader = new Reader { Values = [Assignment] };
        Assert.False(await Check(Session(), reader, new Audit(), requireSuperAdministrator: true));
        reader.Values = [Assignment with { Permission = PlatformPermission.SuperAdministrator }];
        Assert.True(await Check(Session(), reader, new Audit(), requireSuperAdministrator: true));
        reader.Values = [Assignment with { Permission = PlatformPermission.SuperAdministrator, IsActive = false }];
        Assert.False(await Check(Session(), reader, new Audit(), requireSuperAdministrator: true));
    }

    [Fact]
    public async Task EntraSessionUsesValidatedDirectoryAndObjectIdentity()
    {
        var tenant = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var otherTenant = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var subject = Guid.Parse("33333333-3333-3333-3333-333333333333");
        var issuer = $"https://login.microsoftonline.com/{tenant:D}/v2.0";
        var reader = new Reader { Values = [Assignment with { Identity = new(issuer, subject.ToString("D")) }] };
        AuthenticateResult Entra(Guid t) => AuthenticateResult.Success(new AuthenticationTicket(
            new ClaimsPrincipal(new ClaimsIdentity([new Claim("tid", t.ToString("D")), new Claim("oid", subject.ToString("D"))], "LocalPlatformSession")), "LocalPlatformSession"));
        Assert.True(await Check(Entra(tenant), reader, new Audit(), trustedIssuer: issuer));
        Assert.False(await Check(Entra(otherTenant), reader, new Audit(), trustedIssuer: issuer));
    }

    [Fact]
    public void ModelKeepsPlatformTablesSeparateAndUsesCaseSensitiveUniqueIdentity()
    {
        using var db = new AutoCare360DbContext(new DbContextOptionsBuilder<AutoCare360DbContext>().UseSqlServer().Options);
        var assignment = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(PlatformAssignmentRecord))!;
        Assert.Equal("PlatformAccessAssignments", assignment.GetTableName());
        Assert.Empty(assignment.GetDeclaredQueryFilters());
        Assert.Null(assignment.FindProperty("TenantId"));
        Assert.True(assignment.FindProperty(nameof(PlatformAssignmentRecord.IsActive))!.IsConcurrencyToken);
        var version = assignment.FindProperty(nameof(PlatformAssignmentRecord.RowVersion))!;
        Assert.True(version.IsConcurrencyToken);
        Assert.Equal(ValueGenerated.OnAddOrUpdate, version.ValueGenerated);
        Assert.Equal("Latin1_General_100_BIN2", assignment.FindProperty(nameof(PlatformAssignmentRecord.SubjectId))!.GetCollation());
        Assert.Contains(assignment.GetIndexes(), index => index.IsUnique && index.Properties.Select(p => p.Name)
            .SequenceEqual(new[] { "Issuer", "SubjectId", "Permission" }));
        var audit = db.Model.FindEntityType(typeof(PlatformAuditRecord))!;
        Assert.DoesNotContain(audit.GetProperties(), p => p.Name is "Issuer" or "SubjectId" or "Email" or "Token");
    }

    [Fact]
    public void AssignmentQueryIsBoundedAndFiltersIdentityAndPermissionWithoutFilteringInactiveRows()
    {
        using var db = new AutoCare360DbContext(new DbContextOptionsBuilder<AutoCare360DbContext>().UseSqlServer().Options);
        var sql = PlatformAssignmentStore.Query(db, Identity, PlatformPermission.GarageDirectoryRead).ToQueryString();
        Assert.Contains("DECLARE @p int = 2", sql);
        Assert.Contains("TOP(@p)", sql);
        Assert.Contains("[p].[Issuer] =", sql);
        Assert.Contains("[p].[SubjectId] =", sql);
        Assert.Contains("[p].[Permission] =", sql);
        Assert.DoesNotContain("[p].[IsActive] =", sql);
    }

    [Fact]
    public async Task InvalidGrantIsRejectedBeforeAnyDatabaseFactoryCall()
    {
        var factory = new ThrowingFactory();
        var store = new PlatformAssignmentStore(factory);
        await Assert.ThrowsAsync<ArgumentException>(() => store.GrantAsync(Identity with { SubjectId = " " }, Issuer,
            Guid.NewGuid(), TimeProvider.System, default));
        await Assert.ThrowsAsync<ArgumentException>(() => store.GrantAsync(Identity, Issuer + "/wrong",
            Guid.NewGuid(), TimeProvider.System, default));
        var malformed = Issuer + "/\tunsafe";
        await Assert.ThrowsAsync<ArgumentException>(() => store.GrantAsync(new(malformed, "synthetic"), malformed,
            Guid.NewGuid(), TimeProvider.System, default));
        await Assert.ThrowsAsync<ArgumentException>(() => store.RevokeAsync(Guid.Empty, "AAAAAAAAAAA=", Guid.NewGuid(), TimeProvider.System, default));
        await Assert.ThrowsAsync<ArgumentException>(() => store.RevokeAsync(Guid.NewGuid(), "invalid", Guid.NewGuid(), TimeProvider.System, default));
        await Assert.ThrowsAsync<ArgumentException>(() => store.ReactivateAsync(Guid.Empty, Identity, Issuer, "AAAAAAAAAAA=", Guid.NewGuid(), TimeProvider.System, default));
        await Assert.ThrowsAsync<ArgumentException>(() => store.ReactivateAsync(Guid.NewGuid(), Identity with { SubjectId = " " }, Issuer, "AAAAAAAAAAA=", Guid.NewGuid(), TimeProvider.System, default));
        await Assert.ThrowsAsync<ArgumentException>(() => store.ReactivateAsync(Guid.NewGuid(), Identity, Issuer + "/wrong", "AAAAAAAAAAA=", Guid.NewGuid(), TimeProvider.System, default));
        await Assert.ThrowsAsync<ArgumentException>(() => store.ReactivateAsync(Guid.NewGuid(), Identity, Issuer, "", Guid.NewGuid(), TimeProvider.System, default));
        await Assert.ThrowsAsync<ArgumentException>(() => store.GrantAsync(Identity, Issuer, (PlatformPermission)999, Guid.NewGuid(), TimeProvider.System, default));
        await Assert.ThrowsAsync<ArgumentException>(() => store.ReactivateAsync(Guid.NewGuid(), Identity, Issuer, (PlatformPermission)999, "AAAAAAAAAAA=", Guid.NewGuid(), TimeProvider.System, default));
        Assert.Equal(0, factory.Calls);
    }

    private sealed class ThrowingFactory : IDbContextFactory<AutoCare360DbContext>
    {
        public int Calls { get; private set; }
        public AutoCare360DbContext CreateDbContext() { Calls++; throw new InvalidOperationException(); }
        public Task<AutoCare360DbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        { Calls++; throw new InvalidOperationException(); }
    }

    private static AuthenticateResult Session(string issuer = Issuer, string subject = "synthetic-subject")
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim("platform-provider-issuer", issuer), new Claim("sub", subject)], "LocalPlatformSession"));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, "LocalPlatformSession"));
    }

    private static async Task<bool> Check(AuthenticateResult result, Reader reader, Audit audit, ClaimsPrincipal? caller = null, string trustedIssuer = Issuer, bool requireSuperAdministrator = false)
    {
        using var services = new ServiceCollection().AddSingleton<IAuthenticationService>(new Auth(result)).BuildServiceProvider();
        var http = new DefaultHttpContext { RequestServices = services };
        var requirement = new PlatformDirectoryAssignmentRequirement();
        var context = new AuthorizationHandlerContext([requirement], caller ?? new ClaimsPrincipal(), http);
        await new PlatformDirectoryAssignmentAuthorization(trustedIssuer, reader, audit, TimeProvider.System, requireSuperAdministrator).HandleAsync(context);
        return context.HasSucceeded;
    }

    private sealed class Reader : IPlatformAssignmentReader
    {
        public IReadOnlyList<PlatformAccessAssignment> Values { get; set; } = [];
        public bool Failure { get; set; }
        public int Calls { get; private set; }
        public Task<IReadOnlyList<PlatformAccessAssignment>> FindAsync(PlatformIdentityKey identity, PlatformPermission permission, CancellationToken ct)
        {
            Calls++;
            if (Failure) throw new InvalidOperationException("synthetic store error");
            return Task.FromResult(Values);
        }
    }

    private sealed class Audit : IPlatformAuditSink
    {
        public List<PlatformAuditEvent> Events { get; } = [];
        public bool Failure { get; set; }
        public Task RecordAsync(PlatformAuditEvent auditEvent, CancellationToken ct)
        {
            if (Failure) throw new InvalidOperationException("synthetic audit error");
            Events.Add(auditEvent); return Task.CompletedTask;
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
