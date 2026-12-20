using AutoCare360.Domain.Common;

namespace AutoCare360.Domain.WorkExecution;

public sealed class WorkTask : Entity, ITenantOwned
{
    private WorkTask() { }
    public WorkTask(Guid tenant, Guid execution, Guid authorization, string description, Guid actor, DateTime now, int lineIndex, Guid? partId)
    {
        TenantId = tenant; ExecutionId = execution; AuthorizationId = authorization;
        EstimateLineIndex = lineIndex; PartId = partId; Description = WorkRules.Text(description, "description", 200); CreatedBy = actor; AtUtc = now;
    }
    public Guid? TenantId { get; private set; }
    public Guid ExecutionId { get; private set; }
    public Guid AuthorizationId { get; private set; }
    public string Description { get; private set; } = "";
    public Guid CreatedBy { get; private set; }
    public DateTime AtUtc { get; private set; }
    public int EstimateLineIndex { get; private set; }
    public Guid? PartId { get; private set; }
    public bool Completed { get; private set; }
    public void Complete()
    {
        if (Completed) throw new WorkConflictException("Task is already complete.");
        Completed = true;
    }
}
public sealed class WorkEvent : Entity, ITenantOwned
{
    private WorkEvent() { }
    public WorkEvent(Guid tenant, Guid execution, long sequence, Guid actor, string action, string? reason, DateTime now)
    {
        TenantId = tenant; ExecutionId = execution; Sequence = sequence; ActorId = actor; Action = action;
        Reason = reason; AtUtc = now;
    }
    public Guid? TenantId { get; private set; }
    public Guid ExecutionId { get; private set; }
    public long Sequence { get; private set; }
    public Guid ActorId { get; private set; }
    public string Action { get; private set; } = "";
    public string? Reason { get; private set; }
    public DateTime AtUtc { get; private set; }
}
