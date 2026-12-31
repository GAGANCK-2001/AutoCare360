namespace AutoCare360.Application.Users;

// An identifier only: constructing or matching this key never proves authentication.
// The exact validated issuer identifies the Entra tenant or Keycloak realm.
public sealed record PlatformIdentityKey(string Issuer, string SubjectId);

public enum PlatformPermission { GarageDirectoryRead = 1, SuperAdministrator = 2 }

public sealed record PlatformAccessAssignment(Guid Id, PlatformIdentityKey Identity,
    PlatformPermission Permission, bool IsActive, string? Revision = null);

// Return all matches, including inactive ones, so duplicates cannot be hidden.
public interface IPlatformAssignmentReader
{
    Task<IReadOnlyList<PlatformAccessAssignment>> FindAsync(PlatformIdentityKey identity,
        PlatformPermission permission, CancellationToken ct);
}

// Session implementation, cookie handling, lifetime enforcement and provider validation
// are intentionally not provided by this foundation.
public sealed record PlatformSession(Guid Id, Guid AssignmentId, PlatformIdentityKey Identity,
    DateTimeOffset IssuedAt, DateTimeOffset ExpiresAt);

public interface IPlatformSessionStore
{
    Task CreateAsync(PlatformSession session, CancellationToken ct);
    Task<PlatformSession?> FindAsync(Guid sessionId, CancellationToken ct);
    Task RevokeAsync(Guid sessionId, CancellationToken ct);
    Task RevokeAssignmentSessionsAsync(Guid assignmentId, CancellationToken ct);
}

public enum PlatformAuditAction { DirectoryAssignmentEvaluation = 1, AssignmentGranted = 2, AssignmentRevoked = 3, AssignmentReactivated = 4, SessionCreated = 5, SessionRevoked = 6 }
public enum PlatformAuditOutcome { Ineligible = 1, Eligible = 2, Succeeded = 3 }

// No tokens, claims, email, raw provider identity, exception messages, or request data.
// AssignmentId is an internal opaque identifier, never a provider subject or session token.
public sealed record PlatformAuditEvent(PlatformAuditAction Action, PlatformAuditOutcome Outcome,
    Guid CorrelationId, Guid? AssignmentId, DateTimeOffset OccurredAt);

public interface IPlatformAuditSink
{
    Task RecordAsync(PlatformAuditEvent auditEvent, CancellationToken ct);
}
