using AutoCare360.Application.Users;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.Infrastructure.Persistence.Repositories;

// Not registered in the runtime policy. The internal lifecycle operations are not
// an administrator API: a future bootstrap must independently verify the provider
// identity and authorize its caller before invoking them.
public sealed class PlatformAssignmentStore(IDbContextFactory<AutoCare360DbContext> factory) : IPlatformAssignmentReader, IPlatformAuditSink
{
    public async Task<IReadOnlyList<PlatformAccessAssignment>> FindAsync(PlatformIdentityKey identity,
        PlatformPermission permission, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        // Two rows are enough for the evaluator to deny ambiguity. Include inactive rows.
        var rows = await Query(db, identity, permission).ToListAsync(ct);
        return rows.Select(x => new PlatformAccessAssignment(x.Id, new(x.Issuer, x.SubjectId),
            (PlatformPermission)x.Permission, x.IsActive, Convert.ToBase64String(x.RowVersion))).ToArray();
    }

    internal static IQueryable<PlatformAssignmentRecord> Query(AutoCare360DbContext db, PlatformIdentityKey identity, PlatformPermission permission) =>
        db.Set<PlatformAssignmentRecord>().AsNoTracking()
            .Where(x => x.Issuer == identity.Issuer && x.SubjectId == identity.SubjectId && x.Permission == (int)permission).Take(2);

    public async Task RecordAsync(PlatformAuditEvent auditEvent, CancellationToken ct)
    {
        if (auditEvent.Action != PlatformAuditAction.DirectoryAssignmentEvaluation ||
            auditEvent.Outcome is not (PlatformAuditOutcome.Eligible or PlatformAuditOutcome.Ineligible) ||
            auditEvent.CorrelationId == Guid.Empty || auditEvent.AssignmentId == Guid.Empty ||
            auditEvent.Outcome == PlatformAuditOutcome.Eligible && auditEvent.AssignmentId is null ||
            auditEvent.Outcome == PlatformAuditOutcome.Ineligible && auditEvent.AssignmentId is not null)
            throw new ArgumentException("Invalid platform audit event.", nameof(auditEvent));
        await using var db = await factory.CreateDbContextAsync(ct);
        db.Add(new PlatformAuditRecord { Id = Guid.NewGuid(), Action = (int)auditEvent.Action,
            Outcome = (int)auditEvent.Outcome, CorrelationId = auditEvent.CorrelationId,
            AssignmentId = auditEvent.AssignmentId, OccurredAt = auditEvent.OccurredAt });
        await db.SaveChangesAsync(ct);
    }

    internal Task<Guid> GrantAsync(PlatformIdentityKey identity, string trustedIssuer, Guid correlationId,
        TimeProvider clock, CancellationToken ct) =>
        GrantAsync(identity, trustedIssuer, PlatformPermission.GarageDirectoryRead, correlationId, clock, ct);

    internal async Task<Guid> GrantAsync(PlatformIdentityKey identity, string trustedIssuer, PlatformPermission permission,
        Guid correlationId, TimeProvider clock, CancellationToken ct) =>
        (await GrantVersionedAsync(identity, trustedIssuer, permission, correlationId, clock, ct)).Id;

    internal async Task<PlatformAccessAssignment> GrantVersionedAsync(PlatformIdentityKey identity, string trustedIssuer, PlatformPermission permission,
        Guid correlationId, TimeProvider clock, CancellationToken ct)
    {
        ValidateIdentity(identity, trustedIssuer, correlationId);
        ValidatePermission(permission);
        await using var db = await factory.CreateDbContextAsync(ct);
        var id = Guid.NewGuid();
        var row = new PlatformAssignmentRecord { Id = id, Issuer = identity.Issuer, SubjectId = identity.SubjectId,
            Permission = (int)permission, IsActive = true };
        db.Add(row);
        db.Add(LifecycleAudit(PlatformAuditAction.AssignmentGranted, id, correlationId, clock));
        // Both writes are committed by the same SaveChanges transaction. A unique
        // index rejects a duplicate, including a previously revoked assignment.
        await db.SaveChangesAsync(ct);
        return new(id, identity, permission, true, Convert.ToBase64String(row.RowVersion));
    }

    // The caller must independently authenticate and approve this exact identity.
    // This operation cannot be invoked from an HTTP endpoint or production policy.
    internal Task<bool> ReactivateAsync(Guid assignmentId, PlatformIdentityKey identity, string trustedIssuer, string expectedRevision,
        Guid correlationId, TimeProvider clock, CancellationToken ct) =>
        ReactivateAsync(assignmentId, identity, trustedIssuer, PlatformPermission.GarageDirectoryRead, expectedRevision, correlationId, clock, ct);

    internal async Task<bool> ReactivateAsync(Guid assignmentId, PlatformIdentityKey identity, string trustedIssuer,
        PlatformPermission permission, string expectedRevision, Guid correlationId, TimeProvider clock, CancellationToken ct) =>
        await ReactivateVersionedAsync(assignmentId, identity, trustedIssuer, permission, expectedRevision, correlationId, clock, ct) is not null;

    internal async Task<PlatformAccessAssignment?> ReactivateVersionedAsync(Guid assignmentId, PlatformIdentityKey identity, string trustedIssuer,
        PlatformPermission permission, string expectedRevision, Guid correlationId, TimeProvider clock, CancellationToken ct)
    {
        ValidateIdentity(identity, trustedIssuer, correlationId);
        ValidatePermission(permission);
        ValidateRevision(assignmentId, expectedRevision);
        await using var db = await factory.CreateDbContextAsync(ct);
        var row = await db.Set<PlatformAssignmentRecord>().SingleOrDefaultAsync(x => x.Id == assignmentId, ct);
        if (row is null || row.IsActive || row.Issuer != identity.Issuer || row.SubjectId != identity.SubjectId ||
            row.Permission != (int)permission ||
            !string.Equals(Convert.ToBase64String(row.RowVersion), expectedRevision, StringComparison.Ordinal)) return null;
        row.IsActive = true;
        db.Add(LifecycleAudit(PlatformAuditAction.AssignmentReactivated, row.Id, correlationId, clock));
        // RowVersion detects changes even if the active flag changes and later changes back.
        // The update and audit insertion are saved in one transaction.
        await db.SaveChangesAsync(ct);
        return new(row.Id, identity, permission, true, Convert.ToBase64String(row.RowVersion));
    }

    private static void ValidateIdentity(PlatformIdentityKey identity, string trustedIssuer, Guid correlationId)
    {
        if (correlationId == Guid.Empty || identity is null || trustedIssuer != identity.Issuer ||
            string.IsNullOrWhiteSpace(trustedIssuer) || trustedIssuer.Length > 512 || trustedIssuer != trustedIssuer.Trim() || trustedIssuer.Any(char.IsControl) ||
            !Uri.TryCreate(trustedIssuer, UriKind.Absolute, out var issuer) || issuer.Scheme != Uri.UriSchemeHttps ||
            issuer.UserInfo.Length != 0 || issuer.Query.Length != 0 || issuer.Fragment.Length != 0 ||
            string.IsNullOrWhiteSpace(identity.SubjectId) || identity.SubjectId.Length > 256 ||
            identity.SubjectId != identity.SubjectId.Trim() || identity.SubjectId.Any(char.IsControl))
            throw new ArgumentException("Invalid platform assignment.");
    }

    private static void ValidatePermission(PlatformPermission permission)
    {
        if (permission is not (PlatformPermission.GarageDirectoryRead or PlatformPermission.SuperAdministrator))
            throw new ArgumentException("Invalid platform assignment.");
    }

    internal async Task<bool> RevokeAsync(Guid assignmentId, string expectedRevision, Guid correlationId, TimeProvider clock, CancellationToken ct)
    {
        ValidateRevision(assignmentId, expectedRevision);
        if (correlationId == Guid.Empty) throw new ArgumentException("Invalid platform assignment.");
        await using var db = await factory.CreateDbContextAsync(ct);
        var row = await db.Set<PlatformAssignmentRecord>().SingleOrDefaultAsync(x => x.Id == assignmentId, ct);
        if (row is null || !row.IsActive ||
            !string.Equals(Convert.ToBase64String(row.RowVersion), expectedRevision, StringComparison.Ordinal)) return false;
        row.IsActive = false;
        db.Add(LifecycleAudit(PlatformAuditAction.AssignmentRevoked, row.Id, correlationId, clock));
        await db.SaveChangesAsync(ct);
        return true;
    }

    private static void ValidateRevision(Guid assignmentId, string expectedRevision)
    {
        var version = new byte[8];
        if (assignmentId == Guid.Empty || expectedRevision is not { Length: 12 } ||
            !Convert.TryFromBase64String(expectedRevision, version, out var length) || length != version.Length ||
            Convert.ToBase64String(version) != expectedRevision) throw new ArgumentException("Invalid platform assignment.");
    }

    private static PlatformAuditRecord LifecycleAudit(PlatformAuditAction action, Guid assignmentId, Guid correlationId, TimeProvider clock) =>
        new() { Id = Guid.NewGuid(), Action = (int)action, Outcome = (int)PlatformAuditOutcome.Succeeded,
            CorrelationId = correlationId, AssignmentId = assignmentId, OccurredAt = clock.GetUtcNow() };
}
