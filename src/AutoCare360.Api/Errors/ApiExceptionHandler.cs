using AutoCare360.Application.ServiceHistory;
using AutoCare360.Domain.Billing;
using AutoCare360.Domain.Delivery;
using AutoCare360.Domain.WorkExecution;
using AutoCare360.Domain.Claims;
using AutoCare360.Domain.Inventory;
using AutoCare360.Domain.Estimates;
using AutoCare360.Application.Estimates;
using AutoCare360.Application.ServiceRequests;
using AutoCare360.Domain.Service;
using AutoCare360.Application.Customers;
using AutoCare360.Application.Users;
using AutoCare360.Application.Tenancy;
using AutoCare360.Domain.Customers;
using AutoCare360.Application.Vehicles;
using AutoCare360.Domain.Vehicles;
using Microsoft.AspNetCore.Diagnostics;

namespace AutoCare360.Api.Errors;

internal sealed class ApiExceptionHandler(ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext context,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var result = exception switch
        {
            HistoryPagingException => Results.ValidationProblem(new Dictionary<string, string[]> { ["pagination"] = ["Use a positive page and a size from 1 to 100."] }),
            HistoryNotFoundException => Results.Problem(statusCode: 404, title: "Vehicle not found."),
            HistoryConflictException => Results.Problem(statusCode: 409, title: "Service history changed. Retry the request."),
            HistoryUnavailableException => Results.Problem(statusCode: 503, title: "Service history is temporarily unavailable."),
            DeliveryValidationException validation => Results.ValidationProblem(new Dictionary<string, string[]> { [validation.Field] = [validation.Message] }),
            DeliveryNotFoundException => Results.Problem(statusCode: 404, title: "Delivery or source not found."),
            DeliveryConflictException conflict => Results.Problem(statusCode: 409, title: "Delivery conflict", detail: conflict.Message),
            BillingValidationException validation => Results.ValidationProblem(new Dictionary<string, string[]> { [validation.Field] = [validation.Message] }),
            BillingNotFoundException => Results.Problem(statusCode: 404, title: "Billing resource not found."),
            BillingConflictException conflict => Results.Problem(statusCode: 409, title: "Billing conflict", detail: conflict.Message),
            WorkValidationException validation => Results.ValidationProblem(new Dictionary<string, string[]> { [validation.Field] = [validation.Message] }),
            WorkNotFoundException => Results.Problem(statusCode: 404, title: "Work resource not found."),
            WorkConflictException conflict => Results.Problem(statusCode: 409, title: "Work conflict", detail: conflict.Message),
            StockValidationException validation => Results.ValidationProblem(new Dictionary<string, string[]> { [validation.Field] = [validation.Message] }),
            StockNotFoundException => Results.Problem(statusCode: 404, title: "Inventory resource not found."),
            StockConflictException conflict => Results.Problem(statusCode: 409, title: "Inventory conflict", detail: conflict.Message),
            ClaimValidationException validation => Results.ValidationProblem(new Dictionary<string, string[]> { [validation.Field] = [validation.Message] }),
            ClaimNotFoundException => Results.Problem(statusCode: 404, title: "Claim or reference not found."),
            ClaimConflictException conflict => Results.Problem(statusCode: 409, title: "Claim conflict", detail: conflict.Message),
            EstimateValidationException validation => Results.ValidationProblem(new Dictionary<string, string[]> { [validation.Field] = [validation.Message] }),
            EstimateNotFoundException => Results.Problem(statusCode: 404, title: "Estimate or reference not found."),
            EstimateConflictException conflict => Results.Problem(statusCode: 409, title: "Estimate conflict", detail: conflict.Message),
            EstimatePolicyUnavailableException => Results.Problem(statusCode: 503, title: "Tenant estimate pricing is not configured."),
            ServiceRequestValidationException validation => Results.ValidationProblem(validation.Errors.ToDictionary()),
            ServiceRequestNotFoundException => Results.Problem(statusCode: 404, title: "Service request or reference not found."),
            ServiceRequestStateException => Results.Problem(statusCode: 409, title: "Invalid service request state."),
            ServiceRequestConflictException conflict => Results.Problem(statusCode: 409, title: "Service request conflict", detail: conflict.Message),
            CustomerValidationException validation => Results.ValidationProblem(validation.Errors.ToDictionary()),
            CustomerListQueryException query => Results.ValidationProblem(query.Errors.ToDictionary()),
            CustomerNotFoundException notFound => Results.Problem(
                statusCode: StatusCodes.Status404NotFound,
                detail: notFound.Message),
            CustomerDeletionConflictException deletion => Results.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Customer deletion conflict",
                detail: deletion.Message),
            CustomerEmailConflictException conflict => Results.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Customer email conflict",
                detail: conflict.Message),
            VehicleValidationException validation => Results.ValidationProblem(validation.Errors.ToDictionary()),
            VehicleListQueryException query => Results.ValidationProblem(query.Errors.ToDictionary()),
            VehicleNotFoundException notFound => Results.Problem(
                statusCode: StatusCodes.Status404NotFound,
                detail: notFound.Message),
            VehicleRegistrationConflictException conflict => Results.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Vehicle registration conflict",
                detail: conflict.Message),
            TenantContextUnavailableException => Results.Problem(statusCode: 401),
            OperationalPermissionDeniedException => Results.Problem(statusCode: 403),
            AuthenticationRejectedException => Results.Problem(statusCode: 401, title: "Authentication could not be completed."),
            AuthenticationUnavailableException => Results.Problem(statusCode: 503, title: "Authentication is temporarily unavailable."),
            _ => Unexpected(context, exception)
        };

        await result.ExecuteAsync(context);
        return true;
    }

    private IResult Unexpected(HttpContext context, Exception exception)
    {
        logger.LogError(
            "Unhandled {ExceptionType} processing request {TraceIdentifier}",
            exception.GetType().FullName,
            context.TraceIdentifier);

        return Results.Problem(
            statusCode: StatusCodes.Status500InternalServerError,
            title: "An unexpected error occurred.",
            detail: "The request could not be completed.",
            extensions: new Dictionary<string, object?> { ["traceId"] = context.TraceIdentifier });
    }
}
