using AutoCare360.Application.Tenancy;
using AutoCare360.Domain.Users;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace AutoCare360.Api.Security;

internal sealed class SessionTenant(IHttpContextAccessor accessor) : ICurrentTenant
{
    public Guid TenantId
    {
        get
        {
            var context = accessor.HttpContext;
            if (context?.User.Identity?.AuthenticationType == AuthenticationSetup.SessionScheme &&
                context.Items[EmployeeTicketStore.CurrentEmployee] is Application.Users.CurrentEmployee employee &&
                employee.TenantId != Guid.Empty &&
                context.Items[EmployeeTicketStore.CurrentSession] is string)
                return employee.TenantId;

            throw new TenantContextUnavailableException();
        }
    }
}

internal static class OperationalAuthorization
{
    internal static void AddPolicies(AuthorizationOptions options)
    {
        // Provider selection and verified platform assignment are not implemented. Deny all,
        // including garage administrators and principals containing self-asserted claims.
        options.AddPolicy("platform.garages.read", policy => policy
            .AddAuthenticationSchemes(AuthenticationSetup.SessionScheme)
            .RequireAuthenticatedUser().RequireAssertion(_ => false));
        options.FallbackPolicy = new AuthorizationPolicyBuilder(AuthenticationSetup.SessionScheme)
            .RequireAssertion(context => context.Resource is HttpContext http && http.GetEndpoint() is null).Build();

        foreach (var permission in RoleCatalog.KnownPermissions)
            options.AddPolicy(permission, policy => policy
                .AddAuthenticationSchemes(AuthenticationSetup.SessionScheme)
                .RequireAuthenticatedUser()
                .RequireAssertion(context => context.Resource is HttpContext http &&
                    http.Items[EmployeeTicketStore.CurrentSession] is string &&
                    http.Items[EmployeeTicketStore.CurrentEmployee] is Application.Users.CurrentEmployee employee &&
                    employee.Permissions.Contains(permission, StringComparer.Ordinal)));
    }
}

[AttributeUsage(AttributeTargets.Method)]
internal sealed class OperationalWriteAttribute(string permission) : AuthorizeAttribute(permission), IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var http = context.HttpContext;
        var antiforgery = http.RequestServices.GetRequiredService<IAntiforgery>();
        if (!await antiforgery.IsRequestValidAsync(http))
        {
            context.Result = new ObjectResult(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Antiforgery validation failed."
            }) { StatusCode = StatusCodes.Status400BadRequest };
            return;
        }

        if (http.Items[EmployeeTicketStore.CurrentSession] is not string sessionId)
            throw new Application.Users.AuthenticationRejectedException();

        var boundary = http.RequestServices.GetRequiredService<IOperationalWriteBoundary>();
        await boundary.ExecuteAsync(EmployeeTicketStore.GetEmployee(http.User), sessionId, Policy!, async () =>
        {
            var executed = await next();
            return executed.Exception is null && !executed.Canceled &&
                (executed.Result is not Microsoft.AspNetCore.Mvc.Infrastructure.IStatusCodeActionResult result ||
                 result.StatusCode is null or < 400);
        }, http.RequestAborted);
    }
}
