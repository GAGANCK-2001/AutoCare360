using AutoCare360.Api.Security;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AutoCare360.Api.Controllers;

[ApiController]
[Route("api/v1/auth/platform")]
[EnableRateLimiting(AuthenticationSetup.RatePolicy)]
public sealed class LocalPlatformAuthenticationController(IAntiforgery antiforgery, IServiceProvider services) : ControllerBase
{
    private bool Enabled => services.GetRequiredService<PlatformLocalMode>().Enabled;

    [AllowAnonymous, HttpGet("sign-in")]
    public IActionResult SignInLocal() => !Enabled ? NotFound() : Challenge(
        new AuthenticationProperties { RedirectUri = "/api/v1/auth/platform/session" }, PlatformAuthentication.OidcScheme);

    // A fixed same-origin destination for the platform UI; callers cannot
    // supply a redirect target. The local host guard also covers this route.
    [AllowAnonymous, HttpGet("sign-in-ui")]
    public IActionResult SignInUi() => !Enabled ? NotFound() : Challenge(
        new AuthenticationProperties { RedirectUri = "/platform" }, PlatformAuthentication.OidcScheme);

    [AllowAnonymous, HttpGet("session")]
    public async Task<IActionResult> Session()
    {
        if (!Enabled) return NotFound();
        var result = await HttpContext.AuthenticateAsync(PlatformAuthentication.CookieScheme);
        return result.Succeeded ? Ok(new { authenticated = true }) : Unauthorized();
    }

    [AllowAnonymous, HttpGet("csrf")]
    public async Task<IActionResult> Csrf()
    {
        if (!Enabled) return NotFound();
        return await PlatformAntiforgery.IssueAsync(HttpContext, antiforgery) ? NoContent() : Unauthorized();
    }

    [AllowAnonymous, HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        if (!Enabled) return NotFound();
        var authenticated = await HttpContext.AuthenticateAsync(PlatformAuthentication.CookieScheme);
        var bound = authenticated.Succeeded && HttpContext.Items[DatabaseBoundPlatformTicketStore.Current] is DatabaseBoundPlatformTicketStore.BoundSession;
        var valid = bound ? await PlatformAntiforgery.ValidateAsync(HttpContext, antiforgery) : await antiforgery.IsRequestValidAsync(HttpContext);
        if (!valid) return Problem(statusCode: 400, title: "Antiforgery validation failed.");
        await HttpContext.SignOutAsync(PlatformAuthentication.CookieScheme);
        return NoContent();
    }
}
