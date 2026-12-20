using AutoCare360.Domain.Common;
using AutoCare360.Domain.Estimates;
using System.Text.Json;

namespace AutoCare360.Domain.Billing;

public sealed class BillingValidationException(string field, string message) : Exception(message)
{ public string Field { get; } = field; }
public sealed class BillingConflictException(string message) : Exception(message);
public sealed class BillingNotFoundException() : Exception("Billing resource not found.");
public enum InvoiceState { Draft, Issued }
public sealed record BillSource(int LineIndex, Guid TaskId, Guid? LaborRecordId, IReadOnlyList<Guid> IssueIds,
    IReadOnlyList<Guid> ReturnIds, decimal Quantity, PricedLine Price);
public sealed record InvoiceSnapshot(Guid OrderId, Guid ExecutionId, Guid AuthorizationId, Guid EstimateId,
    Guid RevisionId, long InspectionSequence, PricingPolicy Policy, IReadOnlyList<BillSource> Lines,
    decimal Net, decimal Tax, decimal Total);

public static class BillingRules
{
    public static string Reference(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 100 || value is "." or ".." ||
            value.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_' or '.')))
            throw new BillingValidationException("reference", "Use a controlled reference of at most 100 characters.");
        return value;
    }
    public static string Reason(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim().Length > 500 || value.Any(char.IsControl))
            throw new BillingValidationException("reason", "A reason up to 500 characters is required.");
        return value.Trim();
    }
    public static decimal Amount(decimal amount, PricingPolicy policy)
    {
        policy.Validate();
        if (amount <= 0 || amount > 100000000000000m || decimal.Round(amount, policy.MinorUnits) != amount)
            throw new BillingValidationException("amount", "Use a positive amount in currency minor units.");
        return amount;
    }
    public static InvoiceSnapshot Snapshot(Guid order, Guid execution, Guid authorization, Guid estimate,
        Guid revision, long inspection, PriceSnapshot pricing, IReadOnlyList<BillSource> lines)
    {
        pricing.Policy.Validate();
        if (lines.Count != pricing.Lines.Count || lines.Count == 0 ||
            lines.Select(x => x.LineIndex).Distinct().Count() != lines.Count ||
            lines.Any(x => x.LineIndex < 0 || x.LineIndex >= pricing.Lines.Count ||
                x.TaskId == Guid.Empty || x.Quantity != pricing.Lines[x.LineIndex].Quantity ||
                x.Price != pricing.Lines[x.LineIndex] ||
                (x.Price.Type == EstimateLineType.Labor && (x.LaborRecordId is null || x.IssueIds.Count != 0)) ||
                (x.Price.Type == EstimateLineType.Part && (x.IssueIds.Count == 0 || x.LaborRecordId is not null)) ||
                x.Price.Type == EstimateLineType.Fee))
            throw new BillingConflictException("Approved lines require complete, unambiguous work or stock sources.");
        if (pricing.Lines.Sum(x => x.Net) != pricing.Net || pricing.Lines.Sum(x => x.Tax) != pricing.Tax ||
            pricing.Lines.Sum(x => x.Total) != pricing.Total || pricing.Total <= 0)
            throw new BillingConflictException("The approved totals cannot be reconciled.");
        return new(order, execution, authorization, estimate, revision, inspection, pricing.Policy, lines,
            pricing.Net, pricing.Tax, pricing.Total);
    }
}

public sealed class Invoice : Entity, ITenantOwned
{
    private Invoice() { }
    public Invoice(Guid tenant, InvoiceSnapshot snapshot, Guid actor, DateTime now)
    {
        TenantId = tenant; OrderId = snapshot.OrderId; EstimateId = snapshot.EstimateId;
        RevisionId = snapshot.RevisionId; ExecutionId = snapshot.ExecutionId;
        AuthorizationId = snapshot.AuthorizationId; CreatedBy = actor; CreatedAtUtc = now;
        SetSnapshot(snapshot);
    }
    public Guid? TenantId { get; private set; }
    public Guid OrderId { get; private set; }
    public Guid EstimateId { get; private set; }
    public Guid RevisionId { get; private set; }
    public Guid ExecutionId { get; private set; }
    public Guid AuthorizationId { get; private set; }
    public Guid CreatedBy { get; private set; }
    public long? Number { get; private set; }
    public string? InvoiceNumber => Number is long n ? "INV-" + n.ToString("D8", System.Globalization.CultureInfo.InvariantCulture) : null;
    public InvoiceState State { get; private set; }
    public string SnapshotJson { get; private set; } = "";
    public string Currency { get; private set; } = "";
    public decimal Total { get; private set; }
    public decimal Allocated { get; private set; }
    public decimal Outstanding => Total - Allocated;
    public DateTime? IssuedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
    public InvoiceSnapshot Snapshot() => JsonSerializer.Deserialize<InvoiceSnapshot>(SnapshotJson)!;
    private void SetSnapshot(InvoiceSnapshot s)
    { SnapshotJson = JsonSerializer.Serialize(s); Currency = s.Policy.Currency; Total = s.Total; }
    public void RefreshDraft(InvoiceSnapshot s)
    {
        if (State != InvoiceState.Draft || s.OrderId != OrderId || s.RevisionId != RevisionId ||
            s.ExecutionId != ExecutionId || s.AuthorizationId != AuthorizationId)
            throw new BillingConflictException("The draft source changed.");
        SetSnapshot(s); Touch();
    }
    public void Issue(long number, DateTime now)
    {
        if (State != InvoiceState.Draft || number < 1) throw new BillingConflictException("Invoice cannot be issued.");
        Number = number; State = InvoiceState.Issued; IssuedAtUtc = now; Touch();
    }
    public void Allocate(decimal amount)
    {
        if (State != InvoiceState.Issued || amount <= 0 || amount > Outstanding)
            throw new BillingConflictException("Payment exceeds the outstanding balance or invoice is not issued.");
        Allocated += amount; Touch();
    }
    public void Reverse(decimal amount)
    {
        if (State != InvoiceState.Issued || amount <= 0 || amount > Allocated)
            throw new BillingConflictException("Invalid allocation reversal.");
        Allocated -= amount; Touch();
    }
}
public sealed class InvoiceCounter
{
    private InvoiceCounter() { }
    public InvoiceCounter(Guid tenant) { TenantId = tenant; Next = 2; }
    public Guid TenantId { get; private set; }
    public long Next { get; private set; }
    public long Allocate() { var n = Next; Next = checked(Next + 1); return n; }
}
public sealed class Payment : Entity, ITenantOwned
{
    private Payment() { }
    public Payment(Guid tenant, Guid invoice, decimal amount, string currency, string reference, string method,
        DateTime received, Guid actor, DateTime now)
    {
        TenantId = tenant; InvoiceId = invoice; Amount = amount; Currency = currency;
        Reference = BillingRules.Reference(reference); Method = method; ReceivedAtUtc = received; ActorId = actor; RecordedAtUtc = now;
    }
    public Guid? TenantId { get; private set; }
    public Guid InvoiceId { get; private set; }
    public decimal Amount { get; private set; }
    public string Currency { get; private set; } = "";
    public string Reference { get; private set; } = "";
    public string Method { get; private set; } = "";
    public DateTime ReceivedAtUtc { get; private set; }
    public Guid ActorId { get; private set; }
    public DateTime RecordedAtUtc { get; private set; }
}
public sealed class PaymentReversal : Entity, ITenantOwned
{
    private PaymentReversal() { }
    public PaymentReversal(Guid tenant, Guid invoice, Guid payment, Guid actor, string reason, DateTime now)
    { TenantId = tenant; InvoiceId = invoice; PaymentId = payment; ActorId = actor; Reason = BillingRules.Reason(reason); AtUtc = now; }
    public Guid? TenantId { get; private set; }
    public Guid InvoiceId { get; private set; }
    public Guid PaymentId { get; private set; }
    public Guid ActorId { get; private set; }
    public string Reason { get; private set; } = "";
    public DateTime AtUtc { get; private set; }
}
public sealed class BillingEvent : Entity, ITenantOwned
{
    private BillingEvent() { }
    public BillingEvent(Guid tenant, Guid invoice, Guid actor, string action, DateTime now, Guid? payment = null)
    { TenantId = tenant; InvoiceId = invoice; ActorId = actor; Action = action; AtUtc = now; PaymentId = payment; }
    public Guid? TenantId { get; private set; }
    public Guid InvoiceId { get; private set; }
    public Guid ActorId { get; private set; }
    public string Action { get; private set; } = "";
    public DateTime AtUtc { get; private set; }
    public Guid? PaymentId { get; private set; }
}
public sealed class BillingReplay : ITenantOwned
{
    private BillingReplay() { }
    public BillingReplay(Guid tenant, Guid actor, string key, string fingerprint, string response)
    { TenantId = tenant; ActorId = actor; Key = key; Fingerprint = fingerprint; Response = response; }
    public Guid? TenantId { get; private set; }
    public Guid ActorId { get; private set; }
    public string Key { get; private set; } = "";
    public string Fingerprint { get; private set; } = "";
    public string Response { get; private set; } = "";
}

public sealed class InvoiceSourceLink : Entity, ITenantOwned
{
    private InvoiceSourceLink() { }
    public InvoiceSourceLink(Guid tenant, Guid invoice, int line, Guid? task, Guid? labor, Guid? stock)
    {
        if ((task.HasValue ? 1 : 0) + (labor.HasValue ? 1 : 0) + (stock.HasValue ? 1 : 0) != 1)
            throw new ArgumentException("Exactly one source is required.");
        TenantId = tenant; InvoiceId = invoice; LineIndex = line; TaskId = task; LaborId = labor; StockEntryId = stock;
    }
    public Guid? TenantId { get; private set; }
    public Guid InvoiceId { get; private set; }
    public int LineIndex { get; private set; }
    public Guid? TaskId { get; private set; }
    public Guid? LaborId { get; private set; }
    public Guid? StockEntryId { get; private set; }
}
