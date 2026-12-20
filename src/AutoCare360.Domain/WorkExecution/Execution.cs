using AutoCare360.Domain.Common;
using System.Text.Json.Serialization;

namespace AutoCare360.Domain.WorkExecution;

[JsonConverter(typeof(JsonStringEnumConverter<ExecutionState>))]
public enum ExecutionState { Ready, InProgress, Paused, AwaitingInspection, Completed, Closed, Cancelled }
public sealed class WorkConflictException(string message) : Exception(message);
public sealed class WorkNotFoundException() : Exception("Work resource not found.");
public sealed class WorkValidationException(string field, string message) : Exception(message)
{
    public string Field { get; } = field;
}
public static class WorkRules
{
    public static string Text(string? text, string field, int max)
    {
        var s = text?.Trim();
        if (string.IsNullOrWhiteSpace(s) || s.Length > max || s.Any(char.IsControl))
            throw new WorkValidationException(field, $"Provide a nonblank value up to {max} characters.");
        return s;
    }
    public static void Evidence(string? reference, string? method, DateTime? verified, DateTime now)
    {
        if (reference is null || reference.Length is < 1 or > 100 ||
            reference.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_' or '.')) ||
            method is not ("InPerson" or "Phone" or "Written") || verified is null ||
            verified.Value.Kind != DateTimeKind.Utc || verified > now)
            throw new WorkValidationException("evidence", "Provide a controlled reference, method and verified UTC time.");
    }
    public static decimal Quantity(decimal value)
    {
        if (value <= 0 || value > 1000000000m || decimal.Round(value, 4) != value)
            throw new WorkValidationException("quantity", "Use a positive quantity with at most four decimal places.");
        return value;
    }
}
public sealed class WorkExecution : Entity, ITenantOwned
{
    private WorkExecution() { }
    public WorkExecution(Guid tenant, Guid order, Guid workshop)
    {
        if (tenant == Guid.Empty || order == Guid.Empty || workshop == Guid.Empty) throw new ArgumentException();
        TenantId = tenant; OrderId = order; WorkshopId = workshop; State = ExecutionState.Ready;
    }
    public Guid? TenantId { get; private set; }
    public Guid OrderId { get; private set; }
    public Guid WorkshopId { get; private set; }
    public Guid? TechnicianId { get; private set; }
    public Guid? AuthorizationId { get; private set; }
    public ExecutionState State { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
    public long ChangeNumber { get; private set; }
    private void Changed() { ChangeNumber = checked(ChangeNumber + 1); Touch(); }
    public void Assign(Guid technician)
    {
        if (technician == Guid.Empty || State is not (ExecutionState.Ready or ExecutionState.Paused))
            throw new WorkConflictException("Pause work before changing the technician.");
        if (TechnicianId == technician) throw new WorkConflictException("Technician is already assigned.");
        TechnicianId = technician; Changed();
    }
    public void Authorize(Guid authorization)
    {
        if (authorization == Guid.Empty || State is not (ExecutionState.Ready or ExecutionState.Paused))
            throw new WorkConflictException("Pause work before authorizing scope.");
        AuthorizationId = authorization; Changed();
    }
    public void Transition(string action)
    {
        State = (State, action) switch
        {
            (ExecutionState.Ready, "start") when TechnicianId.HasValue && AuthorizationId.HasValue => ExecutionState.InProgress,
            (ExecutionState.InProgress, "pause") => ExecutionState.Paused,
            (ExecutionState.AwaitingInspection, "pause") => ExecutionState.Paused,
            (ExecutionState.Completed, "pause") => ExecutionState.Paused,
            (ExecutionState.Paused, "resume") when TechnicianId.HasValue && AuthorizationId.HasValue => ExecutionState.InProgress,
            (ExecutionState.InProgress, "request-completion") => ExecutionState.AwaitingInspection,
            (ExecutionState.AwaitingInspection, "inspection-rejected") => ExecutionState.InProgress,
            (ExecutionState.AwaitingInspection, "inspection-approved") => ExecutionState.Completed,
            (ExecutionState.Completed, "close") => ExecutionState.Closed,
            (ExecutionState.Ready or ExecutionState.Paused, "cancel") => ExecutionState.Cancelled,
            _ => throw new WorkConflictException("The execution state does not permit this action.")
        };
        Changed();
    }
    public void Revoke()
    {
        if (State is not (ExecutionState.Ready or ExecutionState.Paused)) throw new WorkConflictException("Pause before revoking authorization.");
        AuthorizationId = null; Changed();
    }
    public void StockChanged() => Changed();
    public void RecordCorrection() => Changed();
    public void Record()
    {
        if (State != ExecutionState.InProgress) throw new WorkConflictException("Work must be in progress.");
        Changed();
    }
}
public sealed class WorkAuthorization : Entity, ITenantOwned
{
    private WorkAuthorization() { }
    public WorkAuthorization(Guid tenant, Guid execution, Guid estimate, Guid revision, Guid actor,
        string reference, string method, DateTime verified, DateTime now)
    {
        WorkRules.Evidence(reference, method, verified, now);
        TenantId = tenant; ExecutionId = execution; EstimateId = estimate; RevisionId = revision;
        ActorId = actor; Reference = reference; Method = method; VerifiedAtUtc = verified; RecordedAtUtc = now;
    }
    public Guid? TenantId { get; private set; }
    public Guid ExecutionId { get; private set; }
    public Guid EstimateId { get; private set; }
    public Guid RevisionId { get; private set; }
    public Guid ActorId { get; private set; }
    public string Reference { get; private set; } = "";
    public string Method { get; private set; } = "";
    public DateTime VerifiedAtUtc { get; private set; }
    public DateTime RecordedAtUtc { get; private set; }
}
