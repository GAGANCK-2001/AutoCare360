using AutoCare360.Domain.WorkExecution;

namespace AutoCare360.Application.WorkExecution;

public sealed record WorkCommand(string Action, Guid Id, string? Version, string? Key,
    Guid? TechnicianId = null, Guid? RevisionId = null, string? Reference = null, string? Method = null,
    DateTime? VerifiedAtUtc = null, string? Reason = null, string? Text = null, string? Kind = null,
    Guid? TaskId = null, Guid? ReservationId = null, Guid? IssueId = null, Guid? OriginalId = null,
    decimal? Quantity = null, int? EstimateLineIndex = null, Guid? PartId = null);
public sealed record WorkRow(Guid Id, Guid OrderId, string OrderNumber, ExecutionState State,
    Guid? TechnicianId, Guid? AuthorizationId, string Version);
public sealed record WorkTaskDto(Guid Id, Guid AuthorizationId, string Description, bool Completed, int EstimateLineIndex, Guid? PartId);
public sealed record WorkRecordDto(Guid Id, Guid ActorId, string Kind, string Text, decimal? Quantity, Guid? OriginalId, DateTime AtUtc);
public sealed record WorkEventDto(long Sequence, Guid ActorId, string Action, string? Reason, DateTime AtUtc);
public sealed record WorkStockDto(Guid Id, Guid ReservationId, string Kind, decimal Quantity, Guid? IssueId);
public sealed record WorkDetail(WorkRow Execution, IReadOnlyList<WorkTaskDto> Tasks,
    IReadOnlyList<WorkRecordDto> Records, IReadOnlyList<WorkEventDto> History, IReadOnlyList<WorkStockDto> Stock);
public sealed record WorkPage(IReadOnlyList<WorkRow> Items, int PageNumber, int PageSize, int TotalCount);
public sealed record TechnicianOption(Guid Id, string DisplayName);
public sealed record WorkAuthorizationHistory(Guid Id, Guid EstimateId, Guid RevisionId, Guid ActorId, string Method, DateTime VerifiedAtUtc, DateTime RecordedAtUtc);
public sealed record TechnicianPage(IReadOnlyList<TechnicianOption> Items, int PageNumber, int PageSize, int TotalCount);
public interface IWorkRepository
{
    Task<TechnicianPage> TechniciansAsync(string? search, int page, int size, CancellationToken ct);
    Task<IReadOnlyList<WorkAuthorizationHistory>?> AuthorizationHistoryAsync(Guid id, Guid actor, bool manager, CancellationToken ct);
    Task<WorkDetail> ExecuteAsync(WorkCommand command, Guid actor, CancellationToken ct);
    Task<WorkDetail?> GetAsync(Guid id, Guid actor, bool manager, CancellationToken ct);
    Task<WorkPage> ListAsync(int page, int size, Guid actor, bool manager, CancellationToken ct);
}
public sealed class WorkService(IWorkRepository repository, AutoCare360.Application.ServiceRequests.ICurrentActor actor)
{
    public Task<TechnicianPage> TechniciansAsync(string? search, int page, int size, CancellationToken ct)
    {
        if (page < 1 || size is < 1 or > 100 || (search?.Trim().Length ?? 0) > 100)
            throw new WorkValidationException("query", "Use a positive page, size 1–100 and search up to 100 characters.");
        return repository.TechniciansAsync(search?.Trim(), page, size, ct);
    }
    public async Task<IReadOnlyList<WorkAuthorizationHistory>> AuthorizationHistoryAsync(Guid id, bool manager, CancellationToken ct) =>
        await repository.AuthorizationHistoryAsync(id, actor.EmployeeId, manager, ct) ?? throw new WorkNotFoundException();
    public Task<WorkDetail> ExecuteAsync(WorkCommand c, CancellationToken ct)
    {
        ValidateCommand(c);
        return repository.ExecuteAsync(c, actor.EmployeeId, ct);
    }
    public static void ValidateCommand(WorkCommand c)
    {
        ArgumentNullException.ThrowIfNull(c);
        if (c.Action is not ("create" or "assign" or "authorize" or "revoke" or "start" or "pause" or "resume" or "task" or "complete-task" or "record" or "request-correction" or "correct" or "request-completion" or "inspect-approve" or "inspect-reject" or "close" or "cancel" or "issue" or "return" or "release")) throw new WorkValidationException("action","Unsupported operation.");
        if (c.Id == Guid.Empty) throw new WorkValidationException("id", "An ID is required.");
        if (c.Key is null || c.Key.Length is < 16 or > 128 || c.Key.Any(x => !char.IsAsciiLetterOrDigit(x) && x is not ('-' or '_')))
            throw new WorkValidationException("idempotencyKey", "Provide a URL-safe key of 16 to 128 characters.");
        if (c.Action != "create")
        {
            byte[] v;
            try { v = Convert.FromBase64String(c.Version ?? ""); } catch (FormatException) { v = []; }
            if (v.Length != 8) throw new WorkValidationException("version", "A valid execution version is required.");
        }
        if (c.Reason is not null) WorkRules.Text(c.Reason, "reason", 500);
        if (c.Action is "assign" or "pause" or "correct" or "request-correction" or "cancel" or "close" or "revoke" or "inspect-reject")
            WorkRules.Text(c.Reason, "reason", 500);
        if (c.Action == "authorize" && (c.RevisionId is null || c.RevisionId == Guid.Empty))
            throw new WorkValidationException("revisionId", "An exact approved revision is required.");
        if (c.Action is "task" or "record") WorkRules.Text(c.Text, "text", c.Action == "task" ? 200 : 500);
        if (c.Action == "task" && (c.EstimateLineIndex is null or < 0 or > 99)) throw new WorkValidationException("estimateLineIndex","Select an approved estimate line.");
        if (c.Action == "record" && c.Kind is not ("labor" or "inspection-note" or "odometer" or "note")) throw new WorkValidationException("kind","Unsupported record kind.");
        if (c.Action == "record" && c.Kind is "labor" or "odometer" && (c.Quantity is null || c.Quantity < 0 || c.Quantity > 1000000 || decimal.Round(c.Quantity.Value, 4) != c.Quantity)) throw new WorkValidationException("quantity","Provide a bounded nonnegative reading or duration.");
        if (c.Action is "issue" or "return" or "release") WorkRules.Quantity(c.Quantity ?? 0);
    }
    public Task<WorkDetail> GetAsync(Guid id, bool manager, CancellationToken ct) =>
        GetCore(id, manager, ct);
    private async Task<WorkDetail> GetCore(Guid id, bool manager, CancellationToken ct) =>
        await repository.GetAsync(id, actor.EmployeeId, manager, ct) ?? throw new WorkNotFoundException();
    public Task<WorkPage> ListAsync(int page, int size, bool manager, CancellationToken ct)
    {
        if (page < 1 || size is < 1 or > 100) throw new WorkValidationException("pagination", "Use a positive page and size from 1 to 100.");
        return repository.ListAsync(page, size, actor.EmployeeId, manager, ct);
    }
}
