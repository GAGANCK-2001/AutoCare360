using AutoCare360.Api.Security;
using AutoCare360.Application.Billing;
using AutoCare360.Domain.Billing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AutoCare360.Api.Controllers;

public sealed record BillingVersion(string? Version);
public sealed record BillingCreate(Guid RevisionId, string? ExecutionVersion);
public sealed record PaymentBody(string? Version, decimal? Amount, string? Currency, string? Reference, string? Method, DateTime? ReceivedAtUtc);
public sealed record ReversalBody(string? Version, Guid PaymentId, string? Reason);

[ApiController]
[Route("api/v1")]
[ProducesResponseType<ProblemDetails>(401)]
[ProducesResponseType<ProblemDetails>(403)]
[ProducesResponseType<ProblemDetails>(404)]
[ProducesResponseType<ProblemDetails>(409)]
[ProducesResponseType<ValidationProblemDetails>(400)]
[ProducesResponseType<ProblemDetails>(500)]
public sealed class BillingController(BillingService service, IBillingRepository repository) : ControllerBase
{
    [Authorize(Policy="billing.read")]
    [HttpGet("billing/eligible-orders")]
    public Task<EligiblePage> Eligible(int pageNumber=1, int pageSize=10, CancellationToken ct=default)
        => repository.EligibleAsync(pageNumber, pageSize, ct);

    [OperationalWrite("billing.draft")]
    [HttpPost("repair-orders/{id:guid}/invoices")]
    public Task<InvoiceDto> Create(Guid id, BillingCreate body, [FromHeader(Name="Idempotency-Key")] string? key, CancellationToken ct)
        => service.ExecuteAsync(new("create", id, null, key, RevisionId:body.RevisionId, ExecutionVersion:body.ExecutionVersion), ct);

    [Authorize(Policy="billing.read")]
    [HttpGet("invoices")]
    public Task<InvoicePage> List(int pageNumber=1, int pageSize=10, CancellationToken ct=default)
        => repository.ListAsync(pageNumber, pageSize, ct);

    [Authorize(Policy="billing.read")]
    [HttpGet("invoices/{id:guid}")]
    public Task<InvoiceDto> Get(Guid id, CancellationToken ct) => service.GetAsync(id, ct);

    [OperationalWrite("billing.draft")]
    [HttpPut("invoices/{id:guid}/draft")]
    public Task<InvoiceDto> Draft(Guid id, BillingVersion body, [FromHeader(Name="Idempotency-Key")] string? key, CancellationToken ct)
        => service.ExecuteAsync(new("draft", id, body.Version, key), ct);

    [OperationalWrite("billing.issue")]
    [HttpPost("invoices/{id:guid}/issue")]
    public Task<InvoiceDto> Issue(Guid id, BillingVersion body, [FromHeader(Name="Idempotency-Key")] string? key, CancellationToken ct)
        => service.ExecuteAsync(new("issue", id, body.Version, key), ct);

    [OperationalWrite("payments.record")]
    [HttpPost("invoices/{id:guid}/payments")]
    public Task<InvoiceDto> Record(Guid id, PaymentBody body, [FromHeader(Name="Idempotency-Key")] string? key, CancellationToken ct)
        => service.ExecuteAsync(new("payment", id, body.Version, key, body.Amount, body.Currency, body.Reference, body.Method, body.ReceivedAtUtc), ct);

    [Authorize(Policy="payments.read")]
    [HttpGet("invoices/{id:guid}/payments")]
    public Task<IReadOnlyList<PaymentDto>> Payments(Guid id, CancellationToken ct)
        => repository.PaymentsAsync(id, ct);

    [OperationalWrite("payments.reverse")]
    [HttpPost("invoices/{id:guid}/payments/reverse")]
    public Task<InvoiceDto> Reverse(Guid id, ReversalBody body, [FromHeader(Name="Idempotency-Key")] string? key, CancellationToken ct)
        => service.ExecuteAsync(new("reverse", id, body.Version, key, PaymentId:body.PaymentId, Reason:body.Reason), ct);
}
