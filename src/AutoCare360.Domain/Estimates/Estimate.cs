using System.Text.Json;
using System.Text.Json.Serialization;
using AutoCare360.Domain.Common;

namespace AutoCare360.Domain.Estimates;

[JsonConverter(typeof(JsonStringEnumConverter<EstimateLineType>))]
public enum EstimateLineType { Labor, Part, Fee }
[JsonConverter(typeof(JsonStringEnumConverter<EstimateStatus>))]
public enum EstimateStatus { Draft, Submitted, Approved, Declined, Expired, Cancelled }

public sealed class EstimateValidationException(string field, string message) : Exception(message)
{
    public string Field { get; } = field;
}
public sealed class EstimateConflictException(string message) : Exception(message);
public sealed class EstimatePolicyUnavailableException() : Exception("Tenant estimate pricing is not configured.");
public sealed record PricingPolicy(string Currency, int MinorUnits, decimal TaxRate, decimal MaxDiscountRate, string Version, string CalculationRule = "exclusive-line-away-v1")
{
    public void Validate()
    {
        if (Currency is null || Currency.Length != 3 || Currency.Any(c => c is < 'A' or > 'Z') ||
            MinorUnits is < 0 or > 4 || TaxRate is < 0 or > 1 || MaxDiscountRate is < 0 or > 1 ||
            string.IsNullOrWhiteSpace(Version) || Version.Length > 64 || CalculationRule != "exclusive-line-away-v1" ||
            decimal.Round(TaxRate, 6) != TaxRate || decimal.Round(MaxDiscountRate, 6) != MaxDiscountRate)
            throw new EstimatePolicyUnavailableException();
    }
}
public sealed record EstimateLineInput(EstimateLineType Type, string? Description, decimal Quantity, decimal UnitRate, decimal DiscountRate);
public sealed record PricedLine(EstimateLineType Type, string Description, decimal Quantity, decimal UnitRate,
    decimal DiscountRate, decimal TaxRate, decimal Gross, decimal Discount, decimal Net, decimal Tax, decimal Total);
public sealed record PriceSnapshot(PricingPolicy Policy, IReadOnlyList<PricedLine> Lines, decimal Net, decimal Tax, decimal Total);
public static class EstimatePricing
{
    public static PriceSnapshot Calculate(IReadOnlyList<EstimateLineInput>? inputs, PricingPolicy policy)
    {
        policy.Validate();
        if (inputs is null || inputs.Count is < 1 or > 100)
            throw new EstimateValidationException("lines", "Provide 1 to 100 lines.");
        var lines = new List<PricedLine>();
        decimal net = 0, tax = 0, total = 0;
        try
        {
            foreach (var line in inputs)
            {
                if (line is null || !Enum.IsDefined(line.Type) || string.IsNullOrWhiteSpace(line.Description) ||
                    line.Description.Trim().Length > 200 || line.Quantity is <= 0 or > 100000 ||
                    line.UnitRate is < 0 or > 1000000 || line.DiscountRate < 0 || line.DiscountRate > policy.MaxDiscountRate ||
                    decimal.Round(line.Quantity, 4) != line.Quantity || decimal.Round(line.UnitRate, 4) != line.UnitRate ||
                    decimal.Round(line.DiscountRate, 6) != line.DiscountRate)
                    throw new EstimateValidationException("lines", "A line has invalid type, description, quantity, rate or discount.");
                decimal Round(decimal value) => decimal.Round(value, policy.MinorUnits, MidpointRounding.AwayFromZero);
                var gross = Round(line.Quantity * line.UnitRate);
                var discount = Round(gross * line.DiscountRate);
                var basis = gross - discount;
                var lineTax = Round(basis * policy.TaxRate);
                var lineTotal = basis + lineTax;
                lines.Add(new(line.Type, line.Description.Trim(), line.Quantity, line.UnitRate, line.DiscountRate,
                    policy.TaxRate, gross, discount, basis, lineTax, lineTotal));
                net += basis; tax += lineTax; total += lineTotal;
                if (total > 100000000000000m) throw new OverflowException();
            }
        }
        catch (OverflowException) { throw new EstimateValidationException("lines", "The calculated amount exceeds the supported limit."); }
        return new(policy, lines.AsReadOnly(), net, tax, total);
    }
}

public sealed class Estimate : Entity, ITenantOwned
{
    private Estimate() { }
    public Estimate(Guid tenant, Guid order, long number, Guid actor, DateTime now)
    {
        if (tenant == Guid.Empty || order == Guid.Empty || actor == Guid.Empty || number < 1) throw new ArgumentException();
        TenantId = tenant; RepairOrderId = order; Number = number; CurrentSequence = 1; Status = EstimateStatus.Draft;
        CreatedById = actor; UpdatedAtUtc = now;
    }
    public Guid? TenantId { get; private set; }
    public Guid RepairOrderId { get; private set; }
    public long Number { get; private set; }
    public string EstimateNumber => "EST-" + Number.ToString("D8", System.Globalization.CultureInfo.InvariantCulture);
    public Guid CreatedById { get; private set; }
    public int CurrentSequence { get; private set; }
    public EstimateStatus Status { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
    private void Changed(DateTime now) => UpdatedAtUtc = now;
    public void Submit(DateTime now)
    {
        if (Status != EstimateStatus.Draft) throw new EstimateConflictException("Only a draft can be submitted.");
        Status = EstimateStatus.Submitted; Changed(now);
    }
    public void Revise(DateTime now)
    {
        if (Status == EstimateStatus.Draft || Status == EstimateStatus.Cancelled)
            throw new EstimateConflictException("This estimate cannot be revised.");
        CurrentSequence = checked(CurrentSequence + 1); Status = EstimateStatus.Draft; Changed(now);
    }
    public void DraftChanged(DateTime now)
    {
        if (Status != EstimateStatus.Draft) throw new EstimateConflictException("Only a draft can be edited.");
        Changed(now);
    }
    public void Decide(bool approved, DateTime? expires, DateTime now)
    {
        if (Status != EstimateStatus.Submitted || expires is null || now >= expires.Value)
            throw new EstimateConflictException("The revision is not submitted or has expired.");
        Status = approved ? EstimateStatus.Approved : EstimateStatus.Declined; Changed(now);
    }
    public void Cancel(DateTime now)
    {
        if (Status is not (EstimateStatus.Draft or EstimateStatus.Submitted))
            throw new EstimateConflictException("Only a draft or submitted estimate can be cancelled.");
        Status = EstimateStatus.Cancelled; Changed(now);
    }
}
public sealed class EstimateRevision : Entity
{
    private EstimateRevision() { }
    public EstimateRevision(Guid tenant, Guid estimate, int sequence, PriceSnapshot snapshot, Guid actor, DateTime now)
    {
        TenantId = tenant; EstimateId = estimate; Sequence = sequence; CreatedById = actor;
        Replace(snapshot); CreatedAtUtc = now;
    }
    public Guid TenantId { get; private set; }
    public Guid EstimateId { get; private set; }
    public int Sequence { get; private set; }
    public Guid CreatedById { get; private set; }
    public string SnapshotJson { get; private set; } = "";
    public decimal Net { get; private set; }
    public decimal Tax { get; private set; }
    public decimal Total { get; private set; }
    public DateTime? SubmittedAtUtc { get; private set; }
    public DateTime? ExpiresAtUtc { get; private set; }
    public PriceSnapshot Snapshot() => JsonSerializer.Deserialize<PriceSnapshot>(SnapshotJson)!;
    public void Replace(PriceSnapshot snapshot)
    {
        if (SubmittedAtUtc is not null) throw new EstimateConflictException("Submitted revisions are immutable.");
        SnapshotJson = JsonSerializer.Serialize(snapshot); Net = snapshot.Net; Tax = snapshot.Tax; Total = snapshot.Total;
    }
    public void Submit(DateTime now)
    {
        if (SubmittedAtUtc is not null) throw new EstimateConflictException("Revision already submitted.");
        SubmittedAtUtc = now; ExpiresAtUtc = now.AddDays(14);
    }
}
public sealed record ConsentEvidence(string Reference, string Method, DateTime VerifiedAtUtc)
{
    public void Validate(DateTime now)
    {
        if (string.IsNullOrWhiteSpace(Reference) || Reference.Length > 100 ||
            Reference.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_' or '.')) ||
            Method is not ("InPerson" or "Phone" or "Written") ||
            VerifiedAtUtc.Kind != DateTimeKind.Utc || VerifiedAtUtc > now)
            throw new EstimateValidationException("evidence", "A valid controlled reference, method and verified UTC time are required.");
    }
}
public sealed class EstimateEvent : Entity
{
    private EstimateEvent() { }
    public EstimateEvent(Guid tenant, Guid estimate, Guid revision, Guid actor, string action, DateTime now,
        string? reason = null, ConsentEvidence? evidence = null)
    {
        TenantId = tenant; EstimateId = estimate; RevisionId = revision; ActorId = actor; Action = action;
        CreatedAtUtc = now; Reason = reason; EvidenceReference = evidence?.Reference;
        EvidenceMethod = evidence?.Method; VerifiedAtUtc = evidence?.VerifiedAtUtc;
    }
    public Guid TenantId { get; private set; }
    public Guid EstimateId { get; private set; }
    public Guid RevisionId { get; private set; }
    public Guid ActorId { get; private set; }
    public string Action { get; private set; } = "";
    public string? Reason { get; private set; }
    public string? EvidenceReference { get; private set; }
    public string? EvidenceMethod { get; private set; }
    public DateTime? VerifiedAtUtc { get; private set; }
}
public sealed class EstimateCounter
{
    private EstimateCounter() { }
    public EstimateCounter(Guid tenant) { TenantId = tenant; NextNumber = 2; }
    public Guid TenantId { get; private set; }
    public long NextNumber { get; private set; }
    public long Allocate() => NextNumber++;
}
public sealed class EstimateReplay
{
    private EstimateReplay() { }
    public EstimateReplay(Guid tenant, Guid actor, string key, string fingerprint, string response, DateTime expires)
        => (TenantId, ActorId, Key, Fingerprint, Response, ExpiresAtUtc) = (tenant, actor, key, fingerprint, response, expires);
    public Guid TenantId { get; private set; }
    public Guid ActorId { get; private set; }
    public string Key { get; private set; } = "";
    public string Fingerprint { get; private set; } = "";
    public string Response { get; private set; } = "";
    public DateTime ExpiresAtUtc { get; private set; }
}
