using AutoCare360.Application.ServiceRequests;
using AutoCare360.Domain.Claims;

namespace AutoCare360.Application.Claims;

public sealed record ClaimIntake(Guid RevisionId, string? Summary, DateOnly IncidentDate, string? Insurer);
public sealed record ClaimCommand(string Action, Guid Id, string? Version = null, ClaimIntake? Intake = null,
    DisclosureConsent? Consent = null, Guid? RevisionId = null, Guid? SubmissionId = null,
    string? Outcome = null, string? EvidenceReference = null, string? Reason = null, string? Key = null);
public sealed record ClaimSubmissionDto(Guid Id, int Sequence, Guid EstimateId, Guid RevisionId, decimal Amount,
    string Currency, string Recipient, string Scope, string Method, DateTime VerifiedAtUtc, Guid SubmittedById, DateTime SubmittedAtUtc);
public sealed record ClaimDecisionDto(Guid SubmissionId, ClaimOutcome Outcome, decimal Amount, string Currency, string? Reason, Guid ActorId, DateTime DecidedAtUtc);
public sealed record ClaimEventDto(int Sequence, string Action, Guid ActorId, DateTime AtUtc, string? Reason);
public sealed record ClaimDto(Guid Id, Guid RepairOrderId, Guid EstimateId, Guid RevisionId, long Number, string ClaimNumber, InsuranceClaimStatus Status,
    string Summary, DateOnly IncidentDate, string Insurer, Guid? SubmittedById, Guid? ReviewedById, string Version,
    IReadOnlyList<ClaimSubmissionDto> Submissions, IReadOnlyList<ClaimDecisionDto> Decisions, IReadOnlyList<ClaimEventDto> History);
public sealed record ClaimPage(IReadOnlyList<ClaimDto> Items, int PageNumber, int PageSize, int TotalCount)
{
    public int TotalPages => TotalCount / PageSize + (TotalCount % PageSize == 0 ? 0 : 1);
}
public sealed record EligibleClaimOrder(Guid RepairOrderId, string OrderNumber, Guid EstimateId, Guid RevisionId, decimal Amount, string Currency);
public interface IClaimRepository
{
    Task<ClaimDto> ExecuteAsync(ClaimCommand command, Guid actor, CancellationToken ct);
    Task<ClaimDto?> GetAsync(Guid id, CancellationToken ct);
    Task<EligibleClaimOrder?> ApprovedRevisionAsync(Guid claimId, CancellationToken ct);
    Task<ClaimPage> ListAsync(int page, int size, CancellationToken ct);
    Task<IReadOnlyList<EligibleClaimOrder>> EligibleAsync(int page, int size, CancellationToken ct);
}
public sealed class ClaimService(IClaimRepository repository, ICurrentActor actor)
{
    public Task<ClaimDto> ExecuteAsync(ClaimCommand c, CancellationToken ct)
    {
        ValidateCommand(c);
        return repository.ExecuteAsync(c, actor.EmployeeId, ct);
    }
    public static void ValidateCommand(ClaimCommand c)
    {
        ArgumentNullException.ThrowIfNull(c);
        if (c.Id == Guid.Empty) throw new ClaimValidationException("id", "An ID is required.");
        if (c.Action is not ("create" or "draft" or "submit" or "amend" or "review" or "decide" or "close"))
            throw new ClaimValidationException("action", "Invalid operation.");
        if (c.Action is "create" or "amend" && (c.Key is null || c.Key.Length is < 16 or > 128 ||
            c.Key.Any(x => !char.IsAsciiLetterOrDigit(x) && x is not ('-' or '_'))))
            throw new ClaimValidationException("Idempotency-Key", "A URL-safe key of 16 to 128 characters is required.");
        if (c.Action != "create")
        {
            byte[] version;
            try { version = Convert.FromBase64String(c.Version ?? ""); }
            catch (FormatException) { throw new ClaimValidationException("version", "A valid version is required."); }
            if (version.Length != 8) throw new ClaimValidationException("version", "A valid version is required.");
        }
        if (c.Action is "create" or "draft" && (c.Intake is null || c.Intake.RevisionId == Guid.Empty))
            throw new ClaimValidationException("intake", "An estimate revision and intake are required.");
        if (c.Action is "submit" or "amend" && (c.RevisionId is null || c.RevisionId == Guid.Empty || c.Consent is null))
            throw new ClaimValidationException("consent", "An exact revision and verified consent are required.");
        if (c.Action == "decide")
        {
            if (c.SubmissionId is null || c.SubmissionId == Guid.Empty || c.Outcome is not ("Approved" or "Rejected"))
                throw new ClaimValidationException("outcome", "A submission and full approval or rejection are required.");
            ClaimRules.Reference(c.EvidenceReference, "evidenceReference");
            if (c.Outcome == "Rejected") ClaimRules.Reason(c.Reason);
        }
        if (c.Action == "close") ClaimRules.Reason(c.Reason);
    }
    public async Task<ClaimDto> GetAsync(Guid id, CancellationToken ct) =>
        await repository.GetAsync(id, ct) ?? throw new ClaimNotFoundException();
    public async Task<EligibleClaimOrder> ApprovedRevisionAsync(Guid id, CancellationToken ct) =>
        await repository.ApprovedRevisionAsync(id, ct) ?? throw new ClaimNotFoundException();
    public Task<ClaimPage> ListAsync(int page, int size, CancellationToken ct)
    {
        ValidatePage(page, size); return repository.ListAsync(page, size, ct);
    }
    public Task<IReadOnlyList<EligibleClaimOrder>> EligibleAsync(int page, int size, CancellationToken ct)
    {
        ValidatePage(page, size); return repository.EligibleAsync(page, size, ct);
    }
    private static void ValidatePage(int page, int size)
    {
        if (page < 1 || size is < 1 or > 100) throw new ClaimValidationException("pagination", "Use a positive page and size from 1 to 100.");
    }
}
