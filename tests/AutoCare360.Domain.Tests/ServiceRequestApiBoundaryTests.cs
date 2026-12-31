using AutoCare360.Api.Errors;
using AutoCare360.Application.ServiceRequests;
using AutoCare360.Domain.Service;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class ServiceRequestApiBoundaryTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("short")]
    [InlineData("synthetic-invalid-key-!")]
    public void InvalidIdempotencyKeyIsRejectedBeforeRepositoryAccess(string? key)
    {
        var input = new CreateServiceRequest(Guid.NewGuid(), Guid.NewGuid(), new IntakeDetails(RequestType.Diagnostic,
            RequestSource.WalkIn, RequestPriority.Normal, "Synthetic", [], null, null, null));
        var error = Assert.Throws<ServiceRequestValidationException>(() => ServiceRequestService.ValidateCreate(input, key));
        Assert.Contains("Idempotency-Key", error.Errors.Keys);
    }

    [Theory]
    [InlineData(false, 400)]
    [InlineData(true, 409)]
    public async Task ServiceRequestErrorsUseExistingApiStatusCodes(bool conflict, int expectedStatus)
    {
        using var services = new ServiceCollection().AddLogging().AddProblemDetails().BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        context.Response.Body = new MemoryStream();
        Exception error = conflict ? new ServiceRequestConflictException("Synthetic conflict") :
            new ServiceRequestValidationException(new Dictionary<string, string[]> { ["Idempotency-Key"] = ["Invalid"] });
        var handler = new ApiExceptionHandler(NullLogger<ApiExceptionHandler>.Instance);
        Assert.True(await handler.TryHandleAsync(context, error, default));
        Assert.Equal(expectedStatus, context.Response.StatusCode);
    }
}
