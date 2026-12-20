using AutoCare360.Application.ServiceHistory;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AutoCare360.Api.Controllers;

[ApiController]
[Route("api/v1/vehicles/{id:guid}/service-history")]
[Authorize(Policy = "service-history.read")]
[ProducesResponseType<ProblemDetails>(401)]
[ProducesResponseType<ProblemDetails>(403)]
[ProducesResponseType<ProblemDetails>(404)]
[ProducesResponseType<ValidationProblemDetails>(400)]
[ProducesResponseType<ProblemDetails>(503)]
[ProducesResponseType<ProblemDetails>(500)]
public sealed class ServiceHistoryController(ServiceHistoryService service) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<ServiceHistoryPage>(200)]
    public Task<ServiceHistoryPage> Get(Guid id, [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 10, CancellationToken ct = default)
        => service.ReadAsync(id, pageNumber, pageSize, ct);
}