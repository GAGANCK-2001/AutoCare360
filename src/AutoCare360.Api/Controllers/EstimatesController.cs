using AutoCare360.Api.Security;
using AutoCare360.Application.Estimates;
using AutoCare360.Domain.Estimates;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AutoCare360.Api.Controllers;

public sealed record EstimateChangeBody(string? Version, EstimateDraft? Draft);
public sealed record EstimateDecisionBody(string? Version, Guid RevisionId, string? Reason, ConsentEvidence? Evidence);

[ApiController]
[Route("api/v1")]
[ProducesResponseType<ProblemDetails>(401)]
[ProducesResponseType<ProblemDetails>(403)]
[ProducesResponseType<ProblemDetails>(500)]
public sealed class EstimatesController(EstimateService service) : ControllerBase
{
    [OperationalWrite("estimates.draft")]
    [HttpPost("repair-orders/{id:guid}/estimates")]
    [ProducesResponseType<EstimateDto>(201)]
    [ProducesResponseType<ValidationProblemDetails>(400)]
    [ProducesResponseType<ProblemDetails>(404)]
    [ProducesResponseType<ProblemDetails>(409)]
    [ProducesResponseType<ProblemDetails>(503)]
    public async Task<ActionResult<EstimateDto>> Create(Guid id, EstimateDraft body, [FromHeader(Name="Idempotency-Key")] string? key, CancellationToken ct)
    {
        var result = await service.ExecuteAsync(new("create", id, null, body, Key: key), ct);
        return CreatedAtAction(nameof(Get), new { id = result.Id }, result);
    }
    [Authorize(Policy="estimates.read")]
    [HttpGet("estimates")]
    [ProducesResponseType<EstimatePage>(200)]
    [ProducesResponseType<ValidationProblemDetails>(400)]
    public async Task<ActionResult<EstimatePage>> List([FromQuery] int pageNumber=1, [FromQuery] int pageSize=10, CancellationToken ct=default)
        => Ok(await service.ListAsync(pageNumber, pageSize, ct));
    [Authorize(Policy="estimates.read")]
    [HttpGet("estimates/{id:guid}")]
    [ProducesResponseType<EstimateDto>(200)]
    [ProducesResponseType<ProblemDetails>(404)]
    public async Task<ActionResult<EstimateDto>> Get(Guid id, CancellationToken ct) => Ok(await service.GetAsync(id, ct));

    [OperationalWrite("estimates.draft")]
    [HttpPut("estimates/{id:guid}/draft")]
    [ProducesResponseType<EstimateDto>(200)]
    [ProducesResponseType<ValidationProblemDetails>(400)]
    [ProducesResponseType<ProblemDetails>(404)]
    [ProducesResponseType<ProblemDetails>(409)]
    [ProducesResponseType<ProblemDetails>(503)]
    public async Task<ActionResult<EstimateDto>> Draft(Guid id, EstimateChangeBody body, CancellationToken ct)
        => Ok(await service.ExecuteAsync(new("draft", id, body.Version, body.Draft), ct));

    [OperationalWrite("estimates.draft")]
    [HttpPost("estimates/{id:guid}/revise")]
    [ProducesResponseType<EstimateDto>(201)]
    [ProducesResponseType<ValidationProblemDetails>(400)]
    [ProducesResponseType<ProblemDetails>(404)]
    [ProducesResponseType<ProblemDetails>(409)]
    [ProducesResponseType<ProblemDetails>(503)]
    public async Task<ActionResult<EstimateDto>> Revise(Guid id, EstimateChangeBody body, [FromHeader(Name="Idempotency-Key")] string? key, CancellationToken ct)
        => StatusCode(201, await service.ExecuteAsync(new("revise", id, body.Version, body.Draft, Key: key), ct));

    [OperationalWrite("estimates.submit")]
    [HttpPost("estimates/{id:guid}/submit")]
    [ProducesResponseType<EstimateDto>(200)]
    [ProducesResponseType<ValidationProblemDetails>(400)]
    [ProducesResponseType<ProblemDetails>(404)]
    [ProducesResponseType<ProblemDetails>(409)]
    [ProducesResponseType<ProblemDetails>(503)]
    public async Task<ActionResult<EstimateDto>> Submit(Guid id, ConvertRequestBody body, CancellationToken ct)
        => Ok(await service.ExecuteAsync(new("submit", id, body.Version, null), ct));

    [OperationalWrite("estimates.decide")]
    [HttpPost("estimates/{id:guid}/approve")]
    [ProducesResponseType<EstimateDto>(200)]
    [ProducesResponseType<ValidationProblemDetails>(400)]
    [ProducesResponseType<ProblemDetails>(404)]
    [ProducesResponseType<ProblemDetails>(409)]
    public async Task<ActionResult<EstimateDto>> Approve(Guid id, EstimateDecisionBody body, CancellationToken ct)
        => Ok(await service.ExecuteAsync(new("approve", id, body.Version, null, body.RevisionId, Evidence: body.Evidence), ct));

    [OperationalWrite("estimates.decide")]
    [HttpPost("estimates/{id:guid}/decline")]
    [ProducesResponseType<EstimateDto>(200)]
    [ProducesResponseType<ValidationProblemDetails>(400)]
    [ProducesResponseType<ProblemDetails>(404)]
    [ProducesResponseType<ProblemDetails>(409)]
    public async Task<ActionResult<EstimateDto>> Decline(Guid id, EstimateDecisionBody body, CancellationToken ct)
        => Ok(await service.ExecuteAsync(new("decline", id, body.Version, null, body.RevisionId, body.Reason, body.Evidence), ct));

    [OperationalWrite("estimates.cancel")]
    [HttpPost("estimates/{id:guid}/cancel")]
    [ProducesResponseType<EstimateDto>(200)]
    [ProducesResponseType<ValidationProblemDetails>(400)]
    [ProducesResponseType<ProblemDetails>(404)]
    [ProducesResponseType<ProblemDetails>(409)]
    public async Task<ActionResult<EstimateDto>> Cancel(Guid id, EstimateDecisionBody body, CancellationToken ct)
        => Ok(await service.ExecuteAsync(new("cancel", id, body.Version, null, Reason: body.Reason), ct));
}
