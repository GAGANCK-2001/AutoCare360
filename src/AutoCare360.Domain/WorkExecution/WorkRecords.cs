using AutoCare360.Domain.Common;

namespace AutoCare360.Domain.WorkExecution;

public sealed class WorkRecord : Entity, ITenantOwned
{
    private WorkRecord() { }
    public WorkRecord(Guid tenant, Guid execution, Guid authorization, Guid actor, string kind, string text,
        DateTime now, Guid? original = null, decimal? quantity = null)
    {
        TenantId = tenant; ExecutionId = execution; AuthorizationId = authorization; ActorId = actor;
        Kind = WorkRules.Text(kind, "kind", 32); Text = WorkRules.Text(text, "text", 500);
        AtUtc = now; OriginalId = original; Quantity = quantity;
    }
    public Guid? TenantId { get; private set; }
    public Guid ExecutionId { get; private set; }
    public Guid AuthorizationId { get; private set; }
    public Guid ActorId { get; private set; }
    public string Kind { get; private set; } = "";
    public string Text { get; private set; } = "";
    public DateTime AtUtc { get; private set; }
    public Guid? OriginalId { get; private set; }
    public decimal? Quantity { get; private set; }
}
public sealed class WorkAssignment : Entity, ITenantOwned
{
    private WorkAssignment() { }
    public WorkAssignment(Guid tenant, Guid execution, Guid technician, Guid actor, DateTime now, string reason)
    {
        TenantId = tenant; ExecutionId = execution; TechnicianId = technician; ActorId = actor;
        AtUtc = now; Reason = WorkRules.Text(reason, "reason", 500);
    }
    public Guid? TenantId { get; private set; }
    public Guid ExecutionId { get; private set; }
    public Guid TechnicianId { get; private set; }
    public Guid ActorId { get; private set; }
    public DateTime AtUtc { get; private set; }
    public string Reason { get; private set; } = "";
}
public sealed class WorkStockEntry : Entity, ITenantOwned
{
    private WorkStockEntry() { }
    public WorkStockEntry(Guid tenant, Guid execution, Guid authorization, Guid reservation, Guid movement,
        Guid actor, string kind, decimal quantity, DateTime now, Guid? issue = null, Guid? task = null)
    {
        TenantId = tenant; ExecutionId = execution; AuthorizationId = authorization; ReservationId = reservation;
        MovementId = movement; ActorId = actor; Kind = kind; Quantity = WorkRules.Quantity(quantity); AtUtc = now; IssueId = issue; TaskId = task;
    }
    public Guid? TenantId { get; private set; }
    public Guid ExecutionId { get; private set; }
    public Guid AuthorizationId { get; private set; }
    public Guid ReservationId { get; private set; }
    public Guid MovementId { get; private set; }
    public Guid ActorId { get; private set; }
    public string Kind { get; private set; } = "";
    public decimal Quantity { get; private set; }
    public DateTime AtUtc { get; private set; }
    public Guid? IssueId { get; private set; }
    public Guid? TaskId { get; private set; }
}
public sealed class WorkReplay : Entity, ITenantOwned
{
    private WorkReplay() { }
    public WorkReplay(Guid tenant, Guid actor, string key, string fingerprint, Guid execution, string response)
        => (TenantId, ActorId, Key, Fingerprint, ExecutionId, Response) = (tenant, actor, key, fingerprint, execution, response);
    public Guid? TenantId { get; private set; }
    public Guid ActorId { get; private set; }
    public string Key { get; private set; } = "";
    public string Fingerprint { get; private set; } = "";
    public Guid ExecutionId { get; private set; }
    public string Response { get; private set; } = "";
}
