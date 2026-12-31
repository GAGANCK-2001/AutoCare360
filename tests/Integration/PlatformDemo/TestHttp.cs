using System.Security.Claims;
using System.Text.Encodings.Web;
using AutoCare360.Api.Controllers;
using AutoCare360.Api.Security;
using AutoCare360.Application.Users;
using AutoCare360.Infrastructure.Persistence.Repositories;
using AutoCare360.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AutoCare360.PlatformDemoValidation;

// In-memory TestServer only: synthetic authentication and policy cannot be used by the API host.
internal static class TestHttp
{
    internal static async Task<WebApplication> StartAsync(IDbContextFactory<AutoCare360DbContext> factory, PlatformAssignmentStore store, PlatformIdentityKey identity)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Test" });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddControllers().AddApplicationPart(typeof(PlatformGaragesController).Assembly);
        builder.Services.AddSingleton(identity);
        builder.Services.AddSingleton<IPlatformGarageDirectory>(new PlatformGarageDirectory(factory));
        builder.Services.AddAuthentication("LocalPlatformSession")
            .AddScheme<AuthenticationSchemeOptions, SyntheticPlatformHandler>("LocalPlatformSession", _ => { })
            .AddScheme<AuthenticationSchemeOptions, SyntheticEmployeeHandler>("SyntheticEmployee", _ => { });
        builder.Services.AddAuthorization(options =>
        {
            options.AddPolicy("platform.garages.read", p => p.AddAuthenticationSchemes("LocalPlatformSession")
                .RequireAuthenticatedUser().AddRequirements(new PlatformDirectoryAssignmentRequirement()));
            options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAssertion(_ => false).Build();
        });
        builder.Services.AddSingleton<IAuthorizationHandler>(new PlatformDirectoryAssignmentAuthorization(identity.Issuer, store, store, TimeProvider.System));
        var app = builder.Build();
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapGet("/fixture/employee", async (HttpContext context) =>
            (await context.AuthenticateAsync("SyntheticEmployee")).Succeeded ? Results.NoContent() : Results.Unauthorized()).AllowAnonymous();
        app.MapControllers();
        await app.StartAsync();
        return app;
    }
}

internal sealed class SyntheticEmployeeHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger,
    UrlEncoder encoder, PlatformIdentityKey fixture) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (Request.Headers["X-Synthetic-Identity"] != "employee") return Task.FromResult(AuthenticateResult.NoResult());
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("platform-provider-issuer", fixture.Issuer), new Claim("sub", fixture.SubjectId)], Scheme.Name));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
    }
}

internal sealed class SyntheticPlatformHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger,
    UrlEncoder encoder, PlatformIdentityKey fixture) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var variant = Request.Headers["X-Synthetic-Identity"].ToString();
        if (variant is not ("platform" or "other")) return Task.FromResult(AuthenticateResult.NoResult());
        var subject = variant == "platform" ? fixture.SubjectId : "synthetic-other-subject";
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("platform-provider-issuer", fixture.Issuer), new Claim("sub", subject)], Scheme.Name));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
    }
}
