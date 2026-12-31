using AutoCare360.Domain.Billing;
using AutoCare360.Application.ServiceRequests;

namespace AutoCare360.Application.Billing;

public sealed record BillingCommand(string Action, Guid Id, string? Version, string? Key, decimal? Amount = null,
    string? Currency = null, string? Reference = null, string? Method = null, DateTime? ReceivedAtUtc = null,
    Guid? PaymentId = null, string? Reason = null, Guid? RevisionId = null, string? ExecutionVersion = null);
public sealed record InvoiceDto(Guid Id, string? Number, InvoiceState State, string Currency, decimal Total,
    decimal Allocated, decimal Outstanding, string Version, InvoiceSnapshot Snapshot,
    IReadOnlyList<BillingEventDto> History);
public sealed record PaymentDto(Guid Id, decimal Amount, string Currency, string Method, DateTime ReceivedAtUtc, bool Reversed);
public sealed record BillingEventDto(string Action, Guid ActorId, DateTime AtUtc);
public sealed record InvoicePage(IReadOnlyList<InvoiceDto> Items, int PageNumber, int PageSize, int TotalCount);
public sealed record EligibleOrder(Guid OrderId, Guid ExecutionId, Guid EstimateId, Guid RevisionId, string ExecutionVersion);
public sealed record EligiblePage(IReadOnlyList<EligibleOrder> Items, int PageNumber, int PageSize, int TotalCount);
public interface IBillingRepository
{
    Task<InvoiceDto> ExecuteAsync(BillingCommand command, Guid actor, CancellationToken ct);
    Task<InvoiceDto?> GetAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyList<PaymentDto>> PaymentsAsync(Guid id, CancellationToken ct);
    Task<InvoicePage> ListAsync(int page, int size, CancellationToken ct);
    Task<EligiblePage> EligibleAsync(int page, int size, CancellationToken ct);
}
public sealed class BillingService(IBillingRepository repository, ICurrentActor actor)
{
    public Task<InvoiceDto> ExecuteAsync(BillingCommand c, CancellationToken ct)
    {
        ValidateCommand(c);
        return repository.ExecuteAsync(c, actor.EmployeeId, ct);
    }
    public static void ValidateCommand(BillingCommand c)
    {
        ArgumentNullException.ThrowIfNull(c);
        if (c.Id == Guid.Empty || c.Action is not ("create" or "draft" or "issue" or "payment" or "reverse"))
            throw new BillingValidationException("command", "A valid resource and action are required.");
        if (c.Key is null || c.Key.Length is < 16 or > 128 || c.Key.Any(x => !char.IsAsciiLetterOrDigit(x) && x is not ('-' or '_')))
            throw new BillingValidationException("idempotencyKey", "Use a URL-safe key of 16 to 128 characters.");
        if (c.Action == "create")
        {
            byte[] v;
            try { v = Convert.FromBase64String(c.ExecutionVersion ?? ""); } catch (FormatException) { v = []; }
            if (c.RevisionId is null || c.RevisionId == Guid.Empty || v.Length != 8)
                throw new BillingValidationException("source", "The approved revision and current execution version are required.");
        }
        if (c.Action != "create")
        {
            byte[] v;
            try { v = Convert.FromBase64String(c.Version ?? ""); } catch (FormatException) { v = []; }
            if (v.Length != 8) throw new BillingValidationException("version", "A current version is required.");
        }
        if (c.Action == "payment")
        {
            BillingRules.Reference(c.Reference);
            if (c.Method is not ("Cash" or "BankTransfer" or "Other") || c.Amount is null or <= 0 ||
                c.Currency is null || c.ReceivedAtUtc is not DateTime received || received.Kind != DateTimeKind.Utc)
                throw new BillingValidationException("payment", "Provide amount, currency, method and received UTC time.");
        }
        if (c.Action == "reverse")
        {
            if (c.PaymentId is null || c.PaymentId == Guid.Empty) throw new BillingValidationException("paymentId", "Select a payment.");
            BillingRules.Reason(c.Reason);
        }
    }
    public async Task<InvoiceDto> GetAsync(Guid id, CancellationToken ct) =>
        await repository.GetAsync(id, ct) ?? throw new BillingNotFoundException();
    public static void Page(int page, int size)
    {
        if (page < 1 || size is < 1 or > 100) throw new BillingValidationException("pagination", "Use a positive page and size from 1 to 100.");
    }
}
