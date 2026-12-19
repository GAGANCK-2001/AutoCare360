
using System.ComponentModel.DataAnnotations;
using System.Text;
using AutoCare360.Api.Security;
using AutoCare360.Application.Users;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AutoCare360.Api.Controllers;

[ApiController]
[Route("api/v1/auth")]
[EnableRateLimiting(AuthenticationSetup.RatePolicy)]
[RequestSizeLimit(4096)]
[Consumes("application/json")]
[ProducesResponseType<ProblemDetails>(403)]
[ProducesResponseType<ProblemDetails>(429)]
[ProducesResponseType<ProblemDetails>(503)]
public sealed class AuthenticationController(EmployeeAuthentication employees, IAntiforgery antiforgery) : ControllerBase
{
    [AllowAnonymous]
    [HttpGet("csrf")]
    [ProducesResponseType(204)]
    public IActionResult Csrf()
    {
        AuthenticationSetup.RenewCsrf(HttpContext, antiforgery);
        return NoContent();
    }

    [AllowAnonymous]
    [HttpPost("login")]
    [ProducesResponseType<CurrentEmployee>(200)]
    [ProducesResponseType<ProblemDetails>(400)]
    [ProducesResponseType<ProblemDetails>(401)]
    public async Task<IActionResult> Login(LoginRequest request, CancellationToken ct)
    {
        if (!await ValidCsrfAsync()) return InvalidCsrf();

        if (request.Password.EnumerateRunes().Count() > 128)
            return Problem(statusCode: 400, title: "The password exceeds the request limit.");

        var pending = await employees.VerifyAsync(request.TenantCode, request.UserLogin, request.Password, ct);
        if (pending is null) return InvalidCredentials();

        // The host gate permits only isolated synthetic accounts. A production MFA adapter
        // must complete a bound factor challenge before entering this issuance path.
        var identity = EmployeeTicketStore.Principal(pending.Employee, Guid.NewGuid().ToString("N"));
        await HttpContext.SignInAsync(AuthenticationSetup.IssuanceScheme, identity);

        HttpContext.User = identity;
        AuthenticationSetup.RenewCsrf(HttpContext, antiforgery);
        return Ok(HttpContext.Items[EmployeeTicketStore.CurrentEmployee]);
    }

    [Authorize(Policy = "account.self")]
    [HttpGet("me")]
    [ProducesResponseType<CurrentEmployee>(200)]
    [ProducesResponseType<ProblemDetails>(401)]
    public IActionResult Me() => Ok(HttpContext.Items[EmployeeTicketStore.CurrentEmployee]);

    [AllowAnonymous]
    [HttpPost("logout")]
    [ProducesResponseType(204)]
    [ProducesResponseType<ProblemDetails>(400)]
    public async Task<IActionResult> Logout()
    {
        if (!await ValidCsrfAsync()) return InvalidCsrf();
        if (User.Identity?.IsAuthenticated == true &&
            HttpContext.Items[EmployeeTicketStore.CurrentEmployee] is CurrentEmployee employee &&
            !employee.Permissions.Contains("account.self", StringComparer.Ordinal))
            return Forbid();
        await EndSessionAsync();
        return NoContent();
    }

    [Authorize(Policy = "account.self")]
    [HttpPost("password/change")]
    [ProducesResponseType(204)]
    [ProducesResponseType<ProblemDetails>(400)]
    [ProducesResponseType<ProblemDetails>(401)]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request, CancellationToken ct)
    {
        if (!await ValidCsrfAsync()) return InvalidCsrf();

        try
        {
            if (request.CurrentPassword.EnumerateRunes().Count() > 128)
                return Problem(statusCode: 400, title: "The password exceeds the request limit.");
            var employee = EmployeeTicketStore.GetEmployee(User);
            if (!await employees.ChangePasswordAsync(employee, request.CurrentPassword, request.NewPassword, ct))
                return Problem(statusCode: 400, title: "The current password could not be verified.");
        }
        catch (PasswordPolicyException)
        {
            return Problem(statusCode: 400, title: "The new password does not meet the password policy.");
        }
        catch (AccountWriteConflictException)
        {
            return InvalidCredentials();
        }

        await EndSessionAsync();
        return NoContent();
    }

    private async Task EndSessionAsync()
    {
        await HttpContext.SignOutAsync(AuthenticationSetup.SessionScheme);
        HttpContext.User = new(new System.Security.Claims.ClaimsIdentity());
        AuthenticationSetup.RenewCsrf(HttpContext, antiforgery);
    }

    private Task<bool> ValidCsrfAsync() => antiforgery.IsRequestValidAsync(HttpContext);
    private ObjectResult InvalidCsrf() => Problem(statusCode: 400, title: "Antiforgery validation failed.");
    private ObjectResult InvalidCredentials() => Problem(statusCode: 401, title: "Authentication could not be completed.");

    public sealed record LoginRequest([Required, StringLength(64)] string TenantCode,
        [Required, StringLength(100)] string UserLogin,
        [Required(AllowEmptyStrings = true), StringLength(256, MinimumLength = 1)] string Password);

    public sealed record ChangePasswordRequest(
        [Required(AllowEmptyStrings = true), StringLength(256, MinimumLength = 1)] string CurrentPassword,
        [Required(AllowEmptyStrings = true), StringLength(256, MinimumLength = 1)] string NewPassword);
}
