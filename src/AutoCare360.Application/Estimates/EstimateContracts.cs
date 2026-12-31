using AutoCare360.Domain.Estimates;
using AutoCare360.Application.ServiceRequests;

namespace AutoCare360.Application.Estimates;

public sealed record EstimateDraft(IReadOnlyList<EstimateLineInput>? Lines);
public sealed record EstimateRevisionDto(Guid Id, int Sequence, PriceSnapshot Pricing, DateTime? SubmittedAtUtc, DateTime? ExpiresAtUtc);
public sealed record EstimateHistoryDto(string Action, Guid RevisionId, Guid ActorId, DateTime AtUtc, string? Reason, string? EvidenceMethod, DateTime? VerifiedAtUtc);
public sealed record EstimateDto(Guid Id, Guid RepairOrderId, string EstimateNumber, EstimateStatus Status,
    string Version, EstimateRevisionDto CurrentRevision, IReadOnlyList<EstimateRevisionDto> Revisions, IReadOnlyList<EstimateHistoryDto> History);
public sealed record EstimatePage(IReadOnlyList<EstimateDto> Items, int PageNumber, int PageSize, int TotalCount)
{
    public int TotalPages => TotalCount / PageSize + (TotalCount % PageSize == 0 ? 0 : 1);
}
public sealed record EstimateCommand(string Action, Guid Id, string? Version, EstimateDraft? Draft,
    Guid? RevisionId = null, string? Reason = null, ConsentEvidence? Evidence = null, string? Key = null);
public interface IEstimateRepository
{
    Task<EstimateDto> ExecuteAsync(EstimateCommand command, Guid actor, CancellationToken ct);
    Task<EstimateDto?> GetAsync(Guid id, CancellationToken ct);
    Task<EstimatePage> ListAsync(int page, int size, CancellationToken ct);
}
public sealed class EstimateService(IEstimateRepository repository, ICurrentActor actor)
{
    public Task<EstimateDto> ExecuteAsync(EstimateCommand command, CancellationToken ct)
    {
        ValidateCommand(command);
        return repository.ExecuteAsync(command, actor.EmployeeId, ct);
    }

    internal static void ValidateCommand(EstimateCommand command)
    {
        if (command.Id == Guid.Empty) throw new EstimateValidationException("id", "An ID is required.");
        if (command.Action is not ("create" or "draft" or "submit" or "approve" or "decline" or "revise" or "cancel"))
            throw new EstimateValidationException("action", "Invalid operation.");
        if (command.Action is "create" or "revise" && (command.Key is null || command.Key.Length is < 16 or > 128 ||
            command.Key.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_'))))
            throw new EstimateValidationException("Idempotency-Key", "A URL-safe key of 16 to 128 characters is required.");
        if (command.Action != "create")
        {
            byte[] version;
            try { version = Convert.FromBase64String(command.Version ?? ""); }
            catch (FormatException) { throw new EstimateValidationException("version", "A valid version is required."); }
            if (version.Length != 8) throw new EstimateValidationException("version", "A valid version is required.");
        }
        if (command.Action is "create" or "draft" or "revise" && command.Draft is null)
            throw new EstimateValidationException("lines", "Draft content is required.");
        if (command.Action is "approve" or "decline" && (command.RevisionId is null || command.RevisionId == Guid.Empty))
            throw new EstimateValidationException("revisionId", "A revision is required.");
        if (command.Action is "approve" or "decline" && command.Evidence is null)
            throw new EstimateValidationException("evidence", "Verified consent evidence is required.");
        if (command.Action is "decline" or "cancel" && (string.IsNullOrWhiteSpace(command.Reason) || command.Reason.Trim().Length > 500))
            throw new EstimateValidationException("reason", "A reason of at most 500 characters is required.");
    }
    public async Task<EstimateDto> GetAsync(Guid id, CancellationToken ct) =>
        await repository.GetAsync(id, ct) ?? throw new EstimateNotFoundException();
    public Task<EstimatePage> ListAsync(int page, int size, CancellationToken ct)
    {
        if (page < 1 || size is < 1 or > 100) throw new EstimateValidationException("pagination", "Use a positive page and size from 1 to 100.");
        return repository.ListAsync(page, size, ct);
    }
}
public sealed class EstimateNotFoundException() : Exception("Estimate or reference not found.");
