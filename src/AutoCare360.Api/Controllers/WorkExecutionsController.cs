using AutoCare360.Api.Security;
using AutoCare360.Application.WorkExecution;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AutoCare360.Api.Controllers;

public sealed record WorkBody(string? Version, Guid? TechnicianId, Guid? RevisionId, string? Reference,
    string? Method, DateTime? VerifiedAtUtc, string? Reason, string? Text, string? Kind, Guid? TaskId,
    Guid? ReservationId, Guid? IssueId, Guid? OriginalId, decimal? Quantity, int? EstimateLineIndex, Guid? PartId)
{
    public WorkCommand Command(string action, Guid id, string? key) => new(action,id,Version,key,TechnicianId,
        RevisionId,Reference,Method,VerifiedAtUtc,Reason,Text,Kind,TaskId,ReservationId,IssueId,OriginalId,Quantity,EstimateLineIndex,PartId);
}
[ApiController]
[Route("api/v1/work-executions")]
[ProducesResponseType<ProblemDetails>(401)]
[ProducesResponseType<ProblemDetails>(403)]
[ProducesResponseType<ProblemDetails>(404)]
[ProducesResponseType<ProblemDetails>(409)]
[ProducesResponseType<ValidationProblemDetails>(400)]
[ProducesResponseType<ProblemDetails>(500)]
public sealed class WorkExecutionsController(WorkService service) : ControllerBase
{
    private bool Manager => HttpContext.Items[EmployeeTicketStore.CurrentEmployee] is AutoCare360.Application.Users.CurrentEmployee e &&
        e.Permissions.Contains("work-execution.assign");

    [Authorize(Policy="work-execution.assign")]
    [HttpGet("technicians")]
    public async Task<ActionResult<TechnicianPage>> Technicians(string? search = null, int pageNumber = 1, int pageSize = 10, CancellationToken ct = default)
        => Ok(await service.TechniciansAsync(search, pageNumber, pageSize, ct));

    [Authorize(Policy="work-execution.read")]
    [HttpGet("{id:guid}/authorization-history")]
    public async Task<ActionResult<IReadOnlyList<WorkAuthorizationHistory>>> AuthorizationHistory(Guid id, CancellationToken ct)
        => Ok(await service.AuthorizationHistoryAsync(id, Manager, ct));
    [Authorize(Policy="work-execution.read")]
    [HttpGet]
    public async Task<ActionResult<WorkPage>> List(int pageNumber=1,int pageSize=10,CancellationToken ct=default)
        => Ok(await service.ListAsync(pageNumber,pageSize,Manager,ct));

    [Authorize(Policy="work-execution.read")]
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<WorkDetail>> Get(Guid id,CancellationToken ct) => Ok(await service.GetAsync(id,Manager,ct));
    [OperationalWrite("work-execution.authorize")]
    [HttpPost("/api/v1/repair-orders/{id:guid}/work-execution")]
    public async Task<ActionResult<WorkDetail>> Create(Guid id, [FromHeader(Name="Idempotency-Key")] string? key,CancellationToken ct)
        => Ok(await service.ExecuteAsync(new("create",id,null,key),ct));

    [OperationalWrite("work-execution.assign")]
    [HttpPost("{id:guid}/assign")]
    public async Task<ActionResult<WorkDetail>> Action0(Guid id, WorkBody body, [FromHeader(Name="Idempotency-Key")] string? key, CancellationToken ct)
        => Ok(await service.ExecuteAsync(body.Command("assign", id, key),ct));

    [OperationalWrite("work-execution.authorize")]
    [HttpPost("{id:guid}/authorize")]
    public async Task<ActionResult<WorkDetail>> Action1(Guid id, WorkBody body, [FromHeader(Name="Idempotency-Key")] string? key, CancellationToken ct)
        => Ok(await service.ExecuteAsync(body.Command("authorize", id, key),ct));

    [OperationalWrite("work-execution.authorize")]
    [HttpPost("{id:guid}/revoke")]
    public async Task<ActionResult<WorkDetail>> Action2(Guid id, WorkBody body, [FromHeader(Name="Idempotency-Key")] string? key, CancellationToken ct)
        => Ok(await service.ExecuteAsync(body.Command("revoke", id, key),ct));

    [OperationalWrite("work-execution.progress")]
    [HttpPost("{id:guid}/start")]
    public async Task<ActionResult<WorkDetail>> Action3(Guid id, WorkBody body, [FromHeader(Name="Idempotency-Key")] string? key, CancellationToken ct)
        => Ok(await service.ExecuteAsync(body.Command("start", id, key),ct));

    [OperationalWrite("work-execution.progress")]
    [HttpPost("{id:guid}/pause")]
    public async Task<ActionResult<WorkDetail>> Action4(Guid id, WorkBody body, [FromHeader(Name="Idempotency-Key")] string? key, CancellationToken ct)
        => Ok(await service.ExecuteAsync(body.Command("pause", id, key),ct));

    [OperationalWrite("work-execution.progress")]
    [HttpPost("{id:guid}/resume")]
    public async Task<ActionResult<WorkDetail>> Action5(Guid id, WorkBody body, [FromHeader(Name="Idempotency-Key")] string? key, CancellationToken ct)
        => Ok(await service.ExecuteAsync(body.Command("resume", id, key),ct));

    [OperationalWrite("work-execution.record")]
    [HttpPost("{id:guid}/task")]
    public async Task<ActionResult<WorkDetail>> Action6(Guid id, WorkBody body, [FromHeader(Name="Idempotency-Key")] string? key, CancellationToken ct)
        => Ok(await service.ExecuteAsync(body.Command("task", id, key),ct));

    [OperationalWrite("work-execution.record")]
    [HttpPost("{id:guid}/complete-task")]
    public async Task<ActionResult<WorkDetail>> Action7(Guid id, WorkBody body, [FromHeader(Name="Idempotency-Key")] string? key, CancellationToken ct)
        => Ok(await service.ExecuteAsync(body.Command("complete-task", id, key),ct));

    [OperationalWrite("work-execution.record")]
    [HttpPost("{id:guid}/record")]
    public async Task<ActionResult<WorkDetail>> Action8(Guid id, WorkBody body, [FromHeader(Name="Idempotency-Key")] string? key, CancellationToken ct)
        => Ok(await service.ExecuteAsync(body.Command("record", id, key),ct));

    [OperationalWrite("work-execution.record")]
    [HttpPost("{id:guid}/request-correction")]
    public async Task<ActionResult<WorkDetail>> Action9(Guid id, WorkBody body, [FromHeader(Name="Idempotency-Key")] string? key, CancellationToken ct)
        => Ok(await service.ExecuteAsync(body.Command("request-correction", id, key),ct));

    [OperationalWrite("work-execution.correct")]
    [HttpPost("{id:guid}/correct")]
    public async Task<ActionResult<WorkDetail>> Action10(Guid id, WorkBody body, [FromHeader(Name="Idempotency-Key")] string? key, CancellationToken ct)
        => Ok(await service.ExecuteAsync(body.Command("correct", id, key),ct));

    [OperationalWrite("work-execution.progress")]
    [HttpPost("{id:guid}/request-completion")]
    public async Task<ActionResult<WorkDetail>> Action11(Guid id, WorkBody body, [FromHeader(Name="Idempotency-Key")] string? key, CancellationToken ct)
        => Ok(await service.ExecuteAsync(body.Command("request-completion", id, key),ct));

    [OperationalWrite("work-execution.inspect")]
    [HttpPost("{id:guid}/inspect-approve")]
    public async Task<ActionResult<WorkDetail>> Action12(Guid id, WorkBody body, [FromHeader(Name="Idempotency-Key")] string? key, CancellationToken ct)
        => Ok(await service.ExecuteAsync(body.Command("inspect-approve", id, key),ct));

    [OperationalWrite("work-execution.inspect")]
    [HttpPost("{id:guid}/inspect-reject")]
    public async Task<ActionResult<WorkDetail>> Action13(Guid id, WorkBody body, [FromHeader(Name="Idempotency-Key")] string? key, CancellationToken ct)
        => Ok(await service.ExecuteAsync(body.Command("inspect-reject", id, key),ct));

    [OperationalWrite("work-execution.close")]
    [HttpPost("{id:guid}/close")]
    public async Task<ActionResult<WorkDetail>> Action14(Guid id, WorkBody body, [FromHeader(Name="Idempotency-Key")] string? key, CancellationToken ct)
        => Ok(await service.ExecuteAsync(body.Command("close", id, key),ct));

    [OperationalWrite("work-execution.cancel")]
    [HttpPost("{id:guid}/cancel")]
    public async Task<ActionResult<WorkDetail>> Action15(Guid id, WorkBody body, [FromHeader(Name="Idempotency-Key")] string? key, CancellationToken ct)
        => Ok(await service.ExecuteAsync(body.Command("cancel", id, key),ct));

    [OperationalWrite("work-execution.issue")]
    [HttpPost("{id:guid}/issue")]
    public async Task<ActionResult<WorkDetail>> Action16(Guid id, WorkBody body, [FromHeader(Name="Idempotency-Key")] string? key, CancellationToken ct)
        => Ok(await service.ExecuteAsync(body.Command("issue", id, key),ct));

    [OperationalWrite("work-execution.return")]
    [HttpPost("{id:guid}/return")]
    public async Task<ActionResult<WorkDetail>> Action17(Guid id, WorkBody body, [FromHeader(Name="Idempotency-Key")] string? key, CancellationToken ct)
        => Ok(await service.ExecuteAsync(body.Command("return", id, key),ct));

    [OperationalWrite("work-execution.return")]
    [HttpPost("{id:guid}/release")]
    public async Task<ActionResult<WorkDetail>> Action18(Guid id, WorkBody body, [FromHeader(Name="Idempotency-Key")] string? key, CancellationToken ct)
        => Ok(await service.ExecuteAsync(body.Command("release", id, key),ct));
}
