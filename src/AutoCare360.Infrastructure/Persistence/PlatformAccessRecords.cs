namespace AutoCare360.Infrastructure.Persistence;

// Global platform records: deliberately independent of garage tenants and employee roles.
public sealed class PlatformAssignmentRecord
{
    public Guid Id { get; set; }
    public string Issuer { get; set; } = "";
    public string SubjectId { get; set; } = "";
    public int Permission { get; set; }
    public bool IsActive { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class PlatformAuditRecord
{
    public Guid Id { get; set; }
    public int Action { get; set; }
    public int Outcome { get; set; }
    public Guid CorrelationId { get; set; }
    public Guid? AssignmentId { get; set; }
    public Guid? SessionId { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
}

// This row is session state, not proof of authentication. The cookie handler
// must establish the server-issued session ID from an authenticated ticket.
public sealed class PlatformSessionRecord
{
    public Guid Id { get; set; }
    public string Issuer { get; set; } = "";
    public string SubjectId { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
