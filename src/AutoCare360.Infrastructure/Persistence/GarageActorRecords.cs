using AutoCare360.Domain.Common;

namespace AutoCare360.Infrastructure.Persistence;

// These database records are attribution only. Their presence never authenticates
// a caller or authorizes an operation. Runtime paths do not yet use them.
public sealed class GarageActorRecord : ITenantOwned
{
    public Guid? TenantId { get; set; }
    public Guid Id { get; set; }
    public int Kind { get; set; } // 1 = employee, 2 = platform assignment
    public Guid? EmployeeId { get; set; }
    public Guid? PlatformAssignmentId { get; set; }
}

public sealed class PlatformOperationAuditRecord : ITenantOwned
{
    public Guid? TenantId { get; set; }
    public Guid Id { get; set; }
    public Guid ActorId { get; set; }
    public int ActorKind { get; set; } = 2;
    public Guid? SessionId { get; set; }
    public Guid? TargetId { get; set; }
    public long? RelatedWorkSequence { get; set; }
    public Guid CorrelationId { get; set; }
    public int Operation { get; set; }
    public int Outcome { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
}
