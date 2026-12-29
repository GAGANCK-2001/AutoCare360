using System.Security.Claims;
using System.Text.Json;
using AutoCare360.Application.Users;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class PlatformIdentityFoundationTests
{
    private const string Issuer = "https://issuer.example.test/tenant";
    private static readonly Guid DirectoryId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid AssignmentId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid CorrelationId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly PlatformIdentityKey Identity = new(Issuer, "synthetic-subject");

    [Fact]
    public async Task ActiveExactAssignmentAllowsOnlyTheDirectoryPermission()
    {
        var reader = new AssignmentReader([Active()]);
        var audit = new AuditSink();
        Assert.Equal(PlatformAssignmentEligibility.Eligible, await Decision(reader, audit).EvaluateDirectoryAssignmentAsync(Identity, CorrelationId, default));
        Assert.Equal(Identity, reader.LastIdentity);
        Assert.Equal(PlatformPermission.GarageDirectoryRead, reader.LastPermission);
        Assert.Equal(PlatformAuditOutcome.Eligible, Assert.Single(audit.Events).Outcome);
        Assert.Equal(AssignmentId, audit.Events[0].AssignmentId);
    }

    [Fact]
    public async Task MissingInactiveDuplicateOrMismatchedAssignmentsDeny()
    {
        PlatformAccessAssignment[][] cases =
        [
            [], [Active() with { IsActive = false }], [Active(), Active()],
            [Active(), Active() with { IsActive = false }],
            [Active() with { Identity = Identity with { SubjectId = "other" } }],
            [Active() with { Identity = Identity with { Issuer = "https://issuer.example.test/another-tenant" } }],
            [Active() with { Identity = Identity with { Issuer = Issuer + "/wrong" } }],
            [Active() with { Permission = (PlatformPermission)999 }], [Active() with { Id = Guid.Empty }], [null!]
        ];
        foreach (var items in cases)
        {
            var audit = new AuditSink();
            Assert.Equal(PlatformAssignmentEligibility.Ineligible, await Decision(new AssignmentReader(items), audit)
                .EvaluateDirectoryAssignmentAsync(Identity, CorrelationId, default));
            var entry = Assert.Single(audit.Events);
            Assert.Equal(PlatformAuditOutcome.Ineligible, entry.Outcome);
            Assert.Null(entry.AssignmentId);
        }
    }

    [Fact]
    public async Task RemovingOrRevokingAnAssignmentDeniesTheNextDecision()
    {
        var reader = new AssignmentReader([Active()]);
        var decision = Decision(reader, new AuditSink());
        Assert.Equal(PlatformAssignmentEligibility.Eligible, await decision.EvaluateDirectoryAssignmentAsync(Identity, CorrelationId, default));
        reader.Assignments = [Active() with { IsActive = false }];
        Assert.Equal(PlatformAssignmentEligibility.Ineligible, await decision.EvaluateDirectoryAssignmentAsync(Identity, CorrelationId, default));
        reader.Assignments = [];
        Assert.Equal(PlatformAssignmentEligibility.Ineligible, await decision.EvaluateDirectoryAssignmentAsync(Identity, CorrelationId, default));
    }

    [Fact]
    public async Task WrongIssuerDirectoryOrInvalidIdentityNeverQueriesAssignments()
    {
        PlatformIdentityKey?[] identities = [null, Identity with { Issuer = Issuer + "/wrong" },
            Identity with { Issuer = "https://issuer.example.test/another-tenant" }, Identity with { SubjectId = " " },
            Identity with { SubjectId = " synthetic-subject" }, Identity with { SubjectId = "sub\u0000ject" },
            Identity with { SubjectId = new string('x', 257) }];
        foreach (var identity in identities)
        {
            var reader = new AssignmentReader([Active()]);
            Assert.Equal(PlatformAssignmentEligibility.Ineligible, await Decision(reader, new AuditSink()).EvaluateDirectoryAssignmentAsync(identity, CorrelationId, default));
            Assert.Equal(0, reader.Calls);
        }
    }

    [Fact]
    public async Task KeycloakAssignmentUsesIssuerAndSubjectWithoutEntraDirectoryGuid()
    {
        const string keycloakIssuer = "https://localhost:8443/realms/autocare360";
        var key = new PlatformIdentityKey(keycloakIssuer, "keycloak-subject");
        var assignment = new PlatformAccessAssignment(AssignmentId, key, PlatformPermission.GarageDirectoryRead, true);
        var reader = new AssignmentReader([assignment]);
        var evaluator = new PlatformAssignmentEvaluator(keycloakIssuer, reader, new AuditSink(), TimeProvider.System);
        Assert.Equal(PlatformAssignmentEligibility.Eligible, await evaluator.EvaluateDirectoryAssignmentAsync(key, CorrelationId, default));
        Assert.Equal(PlatformAssignmentEligibility.Ineligible, await evaluator.EvaluateDirectoryAssignmentAsync(
            key with { Issuer = "https://localhost:8443/realms/other" }, CorrelationId, default));
        Assert.Equal(PlatformAssignmentEligibility.Ineligible, await evaluator.EvaluateDirectoryAssignmentAsync(
            key with { SubjectId = "other-subject" }, CorrelationId, default));
    }

    [Fact]
    public async Task ClaimDerivedKeyCanMatchButDoesNotProveAuthentication()
    {
        var employee = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("tenant-id", DirectoryId.ToString()), new Claim(ClaimTypes.Role, "administrator"),
             new Claim("platform.garages.read", "true"), new Claim("iss", Issuer),
             new Claim("sub", Identity.SubjectId)], "EmployeeSession"));
        var forgedKey = new PlatformIdentityKey(employee.FindFirstValue("iss")!,
            employee.FindFirstValue("sub")!);
        // Identifiers can be forged; assignment eligibility is not an authorization decision.
        Assert.Equal(PlatformAssignmentEligibility.Eligible, await Decision(new AssignmentReader([Active()]), new AuditSink())
            .EvaluateDirectoryAssignmentAsync(forgedKey, CorrelationId, default));
        // The HTTP tests independently exercise this threat against the real deny-all policy.
    }

    [Fact]
    public async Task StoreOrAuditFailureDeniesAndDoesNotLeakExceptionOrIdentity()
    {
        const string secret = "synthetic-password-token-email@example.test";
        var audit = new AuditSink();
        var reader = new AssignmentReader([]) { Failure = new InvalidOperationException(secret) };
        Assert.Equal(PlatformAssignmentEligibility.Ineligible, await Decision(reader, audit).EvaluateDirectoryAssignmentAsync(Identity, CorrelationId, default));
        var json = JsonSerializer.Serialize(Assert.Single(audit.Events));
        Assert.DoesNotContain(secret, json);
        Assert.DoesNotContain(Identity.SubjectId, json);
        Assert.DoesNotContain(Identity.Issuer, json);
        Assert.DoesNotContain(DirectoryId.ToString(), json, StringComparison.OrdinalIgnoreCase);
        var successAudit = new AuditSink();
        Assert.Equal(PlatformAssignmentEligibility.Eligible, await Decision(new AssignmentReader([Active()]), successAudit)
            .EvaluateDirectoryAssignmentAsync(Identity, CorrelationId, default));
        var successJson = JsonSerializer.Serialize(Assert.Single(successAudit.Events));
        Assert.DoesNotContain(Identity.SubjectId, successJson);
        Assert.DoesNotContain(Identity.Issuer, successJson);
        Assert.DoesNotContain(DirectoryId.ToString(), successJson, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(PlatformAssignmentEligibility.Ineligible, await Decision(new AssignmentReader([Active()]), new AuditSink { Fail = true })
            .EvaluateDirectoryAssignmentAsync(Identity, CorrelationId, default));
    }

    [Fact]
    public async Task EmptyCorrelationOrCancellationCannotGrant()
    {
        var reader = new AssignmentReader([Active()]);
        var decision = Decision(reader, new AuditSink());
        Assert.Equal(PlatformAssignmentEligibility.Ineligible, await decision.EvaluateDirectoryAssignmentAsync(Identity, Guid.Empty, default));
        Assert.Equal(0, reader.Calls);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            decision.EvaluateDirectoryAssignmentAsync(Identity, CorrelationId, cancel.Token));
    }

    private static PlatformAccessAssignment Active() => new(AssignmentId, Identity, PlatformPermission.GarageDirectoryRead, true);
    private static PlatformAssignmentEvaluator Decision(AssignmentReader reader, AuditSink audit) =>
        new(Issuer, reader, audit, TimeProvider.System);

    private sealed class AssignmentReader(IReadOnlyList<PlatformAccessAssignment> initial) : IPlatformAssignmentReader
    {
        public IReadOnlyList<PlatformAccessAssignment> Assignments { get; set; } = initial;
        public Exception? Failure { get; init; }
        public int Calls { get; private set; }
        public PlatformIdentityKey? LastIdentity { get; private set; }
        public PlatformPermission LastPermission { get; private set; }
        public Task<IReadOnlyList<PlatformAccessAssignment>> FindAsync(PlatformIdentityKey identity,
            PlatformPermission permission, CancellationToken ct)
        {
            Calls++;
            LastIdentity = identity;
            LastPermission = permission;
            return Failure is null ? Task.FromResult(Assignments) : Task.FromException<IReadOnlyList<PlatformAccessAssignment>>(Failure);
        }
    }

    private sealed class AuditSink : IPlatformAuditSink
    {
        public List<PlatformAuditEvent> Events { get; } = [];
        public bool Fail { get; init; }
        public Task RecordAsync(PlatformAuditEvent auditEvent, CancellationToken ct)
        {
            if (Fail) throw new InvalidOperationException("synthetic audit failure");
            Events.Add(auditEvent);
            return Task.CompletedTask;
        }
    }
}
