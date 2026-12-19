using AutoCare360.Api.Security;
using AutoCare360.Application.Claims;
using AutoCare360.Domain.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AutoCare360.Api.Controllers;

public sealed record ClaimChange(string? Version, ClaimIntake? Intake);
public sealed record ClaimSubmissionBody(string? Version, Guid RevisionId, DisclosureConsent? Consent);
public sealed record ClaimDecisionBody(string? Version, Guid SubmissionId, string? Outcome, string? EvidenceReference, string? Reason);
public sealed record ClaimVersionBody(string? Version, string? Reason);

[ApiController]
[Route("api/v1")]
[ProducesResponseType<ProblemDetails>(401)]
[ProducesResponseType<ProblemDetails>(403)]
[ProducesResponseType<ProblemDetails>(500)]
public sealed class ClaimsController(ClaimService service) : ControllerBase
{
    [Authorize(Policy="claims.create")]
    [HttpGet("claims/eligible-orders")]
    public async Task<ActionResult<IReadOnlyList<EligibleClaimOrder>>> Eligible([FromQuery] int pageNumber=1, [FromQuery] int pageSize=10, CancellationToken ct=default)
        => Ok(await service.EligibleAsync(pageNumber, pageSize, ct));

    [OperationalWrite("claims.create")]
    [HttpPost("repair-orders/{id:guid}/claims")]
    [ProducesResponseType<ClaimDto>(201)]
    [ProducesResponseType<ValidationProblemDetails>(400)]
    [ProducesResponseType<ProblemDetails>(404)]
    [ProducesResponseType<ProblemDetails>(409)]
    public async Task<ActionResult<ClaimDto>> Create(Guid id, ClaimIntake body, [FromHeader(Name="Idempotency-Key")] string? key, CancellationToken ct)
    {
        var result = await service.ExecuteAsync(new("create", id, Intake: body, Key: key), ct);
        return CreatedAtAction(nameof(Get), new { id = result.Id }, result);
    }
    [Authorize(Policy="claims.read")]
    [HttpGet("claims")]
    public async Task<ActionResult<ClaimPage>> List([FromQuery] int pageNumber=1, [FromQuery] int pageSize=10, CancellationToken ct=default)
        => Ok(await service.ListAsync(pageNumber, pageSize, ct));
    [Authorize(Policy="claims.read")]
    [HttpGet("claims/{id:guid}")]
    [ProducesResponseType<ProblemDetails>(404)]
    public async Task<ActionResult<ClaimDto>> Get(Guid id, CancellationToken ct) => Ok(await service.GetAsync(id, ct));

    [Authorize(Policy="claims.amend")]
    [HttpGet("claims/{id:guid}/approved-revision")]
    [ProducesResponseType<EligibleClaimOrder>(200)]
    [ProducesResponseType<ProblemDetails>(404)]
    public async Task<ActionResult<EligibleClaimOrder>> ApprovedRevision(Guid id, CancellationToken ct)
        => Ok(await service.ApprovedRevisionAsync(id, ct));

    [OperationalWrite("claims.write")]
    [HttpPut("claims/{id:guid}/draft")]
    [ProducesResponseType<ValidationProblemDetails>(400)]
    [ProducesResponseType<ProblemDetails>(404)]
    [ProducesResponseType<ProblemDetails>(409)]
    public async Task<ActionResult<ClaimDto>> Draft(Guid id, ClaimChange body, CancellationToken ct)
        => Ok(await service.ExecuteAsync(new("draft", id, body.Version, body.Intake), ct));

    [OperationalWrite("claims.submit")]
    [HttpPost("claims/{id:guid}/submit")]
    [ProducesResponseType<ValidationProblemDetails>(400)]
    [ProducesResponseType<ProblemDetails>(404)]
    [ProducesResponseType<ProblemDetails>(409)]
    public async Task<ActionResult<ClaimDto>> Submit(Guid id, ClaimSubmissionBody body, CancellationToken ct)
        => Ok(await service.ExecuteAsync(new("submit", id, body.Version, Consent: body.Consent, RevisionId: body.RevisionId), ct));

    [OperationalWrite("claims.amend")]
    [HttpPost("claims/{id:guid}/submissions")]
    [ProducesResponseType<ClaimDto>(201)]
    [ProducesResponseType<ValidationProblemDetails>(400)]
    [ProducesResponseType<ProblemDetails>(404)]
    [ProducesResponseType<ProblemDetails>(409)]
    public async Task<ActionResult<ClaimDto>> Amend(Guid id, ClaimSubmissionBody body, [FromHeader(Name="Idempotency-Key")] string? key, CancellationToken ct)
        => StatusCode(201, await service.ExecuteAsync(new("amend", id, body.Version, Consent: body.Consent, RevisionId: body.RevisionId, Key: key), ct));

    [OperationalWrite("claims.review")]
    [HttpPost("claims/{id:guid}/review")]
    [ProducesResponseType<ProblemDetails>(409)]
    public async Task<ActionResult<ClaimDto>> Review(Guid id, ClaimVersionBody body, CancellationToken ct)
        => Ok(await service.ExecuteAsync(new("review", id, body.Version), ct));

    [OperationalWrite("claims.decide")]
    [HttpPost("claims/{id:guid}/decisions")]
    [ProducesResponseType<ValidationProblemDetails>(400)]
    [ProducesResponseType<ProblemDetails>(409)]
    public async Task<ActionResult<ClaimDto>> Decide(Guid id, ClaimDecisionBody body, CancellationToken ct)
        => Ok(await service.ExecuteAsync(new("decide", id, body.Version, SubmissionId: body.SubmissionId,
            Outcome: body.Outcome, EvidenceReference: body.EvidenceReference, Reason: body.Reason), ct));

    [OperationalWrite("claims.close")]
    [HttpPost("claims/{id:guid}/close")]
    [ProducesResponseType<ValidationProblemDetails>(400)]
    [ProducesResponseType<ProblemDetails>(409)]
    public async Task<ActionResult<ClaimDto>> Close(Guid id, ClaimVersionBody body, CancellationToken ct)
        => Ok(await service.ExecuteAsync(new("close", id, body.Version, Reason: body.Reason), ct));
}
