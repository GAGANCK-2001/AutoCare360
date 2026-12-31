using AutoCare360.Domain.Common;
using System.Text.Json.Serialization;

namespace AutoCare360.Domain.Claims;

[JsonConverter(typeof(JsonStringEnumConverter<InsuranceClaimStatus>))]
public enum InsuranceClaimStatus { Draft, Submitted, UnderReview, Approved, Rejected, Closed }
[JsonConverter(typeof(JsonStringEnumConverter<ClaimOutcome>))]
public enum ClaimOutcome { Approved, Rejected }

public sealed class ClaimValidationException(string field, string message) : Exception(message)
{
    public string Field { get; } = field;
}
public sealed class ClaimConflictException(string message) : Exception(message);
public sealed class ClaimNotFoundException() : Exception("Claim or reference not found.");

public sealed record DisclosureConsent(string Recipient, string Scope, Guid RevisionId, string Method,
    DateTime VerifiedAtUtc, string Reference)
{
    public void Validate(Guid revision, string insurer, DateTime earliest, DateTime now)
    {
        ClaimRules.Reference(Recipient, "recipient");
        ClaimRules.Reference(Reference, "consent.reference");
        if (Recipient != insurer || RevisionId != revision || Scope != "Estimate" ||
            Method is not ("InPerson" or "Phone" or "Written") ||
            VerifiedAtUtc.Kind != DateTimeKind.Utc || VerifiedAtUtc < earliest || VerifiedAtUtc > now)
            throw new ClaimValidationException("consent", "Verified consent for this recipient and revision is required.");
    }
}
public static class ClaimRules
{
    public static void Reference(string? value, string field)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 100 || value is "." or ".." ||
            value.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_' or '.')))
            throw new ClaimValidationException(field, "Use a controlled reference of 1 to 100 ASCII letters, digits, hyphens, underscores or dots.");
    }
    public static void Reason(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim().Length > 500)
            throw new ClaimValidationException("reason", "A reason of at most 500 characters is required.");
    }
    public static void Intake(string? summary, DateOnly incidentDate, string? insurer, DateTime now)
    {
        if (string.IsNullOrWhiteSpace(summary) || summary.Trim().Length > 500)
            throw new ClaimValidationException("summary", "An incident summary of at most 500 characters is required.");
        if (incidentDate == default || incidentDate > DateOnly.FromDateTime(now))
            throw new ClaimValidationException("incidentDate", "A valid non-future incident date is required.");
        Reference(insurer, "insurer");
    }
}

public sealed class InsuranceClaim : Entity, ITenantOwned
{
    private InsuranceClaim() { }
    public InsuranceClaim(Guid tenant, Guid order, long number, string summary, DateOnly incidentDate, string insurer, DateTime now)
    {
        if (tenant == Guid.Empty || order == Guid.Empty || number < 1) throw new ArgumentException();
        ClaimRules.Intake(summary, incidentDate, insurer, now);
        TenantId = tenant; RepairOrderId = order; Number = number;
        Summary = summary.Trim(); IncidentDate = incidentDate; Insurer = insurer;
        Status = InsuranceClaimStatus.Draft; UpdatedAtUtc = now;
    }
    public Guid? TenantId { get; private set; }
    public Guid RepairOrderId { get; private set; }
    public long Number { get; private set; }
    public string ClaimNumber => "CL-" + Number.ToString("D8", System.Globalization.CultureInfo.InvariantCulture);
    public string Summary { get; private set; } = "";
    public DateOnly IncidentDate { get; private set; }
    public string Insurer { get; private set; } = "";
    public InsuranceClaimStatus Status { get; private set; }
    public int CurrentSequence { get; private set; }
    public Guid EstimateId { get; private set; }
    public Guid RevisionId { get; private set; }
    public void Bind(Guid estimate, Guid revision) { if (estimate == Guid.Empty || revision == Guid.Empty) throw new ArgumentException(); EstimateId = estimate; RevisionId = revision; }
    public Guid? SubmittedById { get; private set; }
    public Guid? ReviewedById { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    public void Edit(string summary, DateOnly incidentDate, string insurer, DateTime now)
    {
        if (Status != InsuranceClaimStatus.Draft) throw new ClaimConflictException("Only drafts can be edited.");
        ClaimRules.Intake(summary, incidentDate, insurer, now);
        Summary = summary.Trim(); IncidentDate = incidentDate; Insurer = insurer; UpdatedAtUtc = now;
    }
    public void Submit(Guid actor, bool replacement, DateTime now)
    {
        if (actor == Guid.Empty) throw new ArgumentException();
        if ((!replacement && Status != InsuranceClaimStatus.Draft) ||
            (replacement && Status is not (InsuranceClaimStatus.Submitted or InsuranceClaimStatus.UnderReview or InsuranceClaimStatus.Approved or InsuranceClaimStatus.Rejected)))
            throw new ClaimConflictException("This claim cannot be submitted.");
        CurrentSequence = checked(CurrentSequence + 1);
        SubmittedById = actor; ReviewedById = null; Status = InsuranceClaimStatus.Submitted; UpdatedAtUtc = now;
    }
    public void Review(Guid actor, DateTime now)
    {
        if (Status != InsuranceClaimStatus.Submitted) throw new ClaimConflictException("Only submitted claims can be reviewed.");
        if (actor == Guid.Empty || actor == SubmittedById)
            throw new ClaimConflictException("The reviewer must be different from the submitter.");
        ReviewedById = actor; Status = InsuranceClaimStatus.UnderReview; UpdatedAtUtc = now;
    }
    // This does not authenticate the caller. Only a protected platform write
    // boundary may invoke it after checking the exact actor and assignment.
    internal void ReviewBySamePlatformActor(Guid actor, DateTime now)
    {
        if (Status != InsuranceClaimStatus.Submitted || actor == Guid.Empty || actor != SubmittedById)
            throw new ClaimConflictException("Only the submitting platform actor can use this review path.");
        ReviewedById = actor; Status = InsuranceClaimStatus.UnderReview; UpdatedAtUtc = now;
    }
    public void Decide(ClaimOutcome outcome, string? reason, DateTime now)
    {
        if (Status != InsuranceClaimStatus.UnderReview || !Enum.IsDefined(outcome))
            throw new ClaimConflictException("Only reviewed claims can receive a full decision.");
        if (outcome == ClaimOutcome.Rejected) ClaimRules.Reason(reason);
        Status = outcome == ClaimOutcome.Approved ? InsuranceClaimStatus.Approved : InsuranceClaimStatus.Rejected;
        UpdatedAtUtc = now;
    }
    public void Close(string? reason, DateTime now)
    {
        if (Status is not (InsuranceClaimStatus.Approved or InsuranceClaimStatus.Rejected))
            throw new ClaimConflictException("Only decided claims can be closed.");
        ClaimRules.Reason(reason); Status = InsuranceClaimStatus.Closed; UpdatedAtUtc = now;
    }
}

public sealed class ClaimSubmission : Entity
{
    private ClaimSubmission() { }
    public ClaimSubmission(Guid tenant, Guid claim, Guid order, Guid estimate, Guid revision, int sequence,
        decimal amount, string currency, DisclosureConsent consent, Guid actor, DateTime now)
    {
        TenantId = tenant; ClaimId = claim; RepairOrderId = order; EstimateId = estimate; RevisionId = revision;
        Sequence = sequence; Amount = amount; Currency = currency; Recipient = consent.Recipient;
        Scope = consent.Scope; Method = consent.Method; VerifiedAtUtc = consent.VerifiedAtUtc;
        EvidenceReference = consent.Reference; SubmittedById = actor; SubmittedAtUtc = now;
    }
    public Guid TenantId { get; private set; }
    public Guid ClaimId { get; private set; }
    public Guid RepairOrderId { get; private set; }
    public Guid EstimateId { get; private set; }
    public Guid RevisionId { get; private set; }
    public int Sequence { get; private set; }
    public decimal Amount { get; private set; }
    public string Currency { get; private set; } = "";
    public string Recipient { get; private set; } = "";
    public string Scope { get; private set; } = "";
    public string Method { get; private set; } = "";
    public DateTime VerifiedAtUtc { get; private set; }
    public string EvidenceReference { get; private set; } = "";
    public Guid SubmittedById { get; private set; }
    public DateTime SubmittedAtUtc { get; private set; }
}
public sealed class ClaimDecision : Entity
{
    private ClaimDecision() { }
    public ClaimDecision(Guid tenant, Guid submission, ClaimOutcome outcome, decimal amount, string currency,
        string reference, string? reason, Guid actor, DateTime now)
    {
        TenantId = tenant; SubmissionId = submission; Outcome = outcome; Amount = amount; Currency = currency;
        EvidenceReference = reference; Reason = reason?.Trim(); ActorId = actor; DecidedAtUtc = now;
    }
    public Guid TenantId { get; private set; }
    public Guid SubmissionId { get; private set; }
    public ClaimOutcome Outcome { get; private set; }
    public decimal Amount { get; private set; }
    public string Currency { get; private set; } = "";
    public string EvidenceReference { get; private set; } = "";
    public string? Reason { get; private set; }
    public Guid ActorId { get; private set; }
    public DateTime DecidedAtUtc { get; private set; }
}
public sealed class InsuranceClaimEvent : Entity
{
    private InsuranceClaimEvent() { }
    public InsuranceClaimEvent(Guid tenant, Guid claim, int sequence, string action, Guid actor, DateTime now, string? reason = null)
    {
        TenantId = tenant; ClaimId = claim; Sequence = sequence; Action = action; ActorId = actor;
        AtUtc = now; Reason = reason?.Trim();
    }
    public Guid TenantId { get; private set; }
    public Guid ClaimId { get; private set; }
    public int Sequence { get; private set; }
    public string Action { get; private set; } = "";
    public Guid ActorId { get; private set; }
    public DateTime AtUtc { get; private set; }
    public string? Reason { get; private set; }
}
public sealed class ClaimCounter
{
    private ClaimCounter() { }
    public ClaimCounter(Guid tenant) { TenantId = tenant; NextNumber = 2; }
    public Guid TenantId { get; private set; }
    public long NextNumber { get; private set; }
    public long Allocate() { var value = NextNumber; NextNumber = checked(value + 1); return value; }
}
public sealed class ClaimReplay
{
    private ClaimReplay() { }
    public ClaimReplay(Guid tenant, Guid actor, string key, string fingerprint, string response, DateTime expires)
        => (TenantId, ActorId, Key, Fingerprint, Response, ExpiresAtUtc) = (tenant, actor, key, fingerprint, response, expires);
    public Guid TenantId { get; private set; }
    public Guid ActorId { get; private set; }
    public string Key { get; private set; } = "";
    public string Fingerprint { get; private set; } = "";
    public string Response { get; private set; } = "";
    public DateTime ExpiresAtUtc { get; private set; }
}
