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

    [AllowAnonymous, HttpGet("session")]
    public async Task<IActionResult> Session()
    {
        if (!Enabled) return NotFound();
        var result = await HttpContext.AuthenticateAsync(PlatformAuthentication.CookieScheme);
        return result.Succeeded ? Ok(new { authenticated = true }) : Unauthorized();
    }

    [AllowAnonymous, HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        if (!Enabled) return NotFound();
        if (!await antiforgery.IsRequestValidAsync(HttpContext)) return Problem(statusCode: 400, title: "Antiforgery validation failed.");
        await HttpContext.SignOutAsync(PlatformAuthentication.CookieScheme);
        return NoContent();
    }
}
