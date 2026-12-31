using System.Reflection;
using System.Security.Claims;
using AutoCare360.Api.Controllers;
using AutoCare360.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class PlatformWorkspaceTransportTests
{
    [Fact]
    public async Task WorkspaceIsProtectedByTheDenyAllPlatformPolicy()
    {
        var attribute = typeof(PlatformWorkspaceController).GetCustomAttribute<AuthorizeAttribute>();
        Assert.Equal("platform.garages.read", attribute?.Policy);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthorization(OperationalAuthorization.AddPolicies);
        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<AuthorizationOptions>>().Value;
        var policy = options.GetPolicy(attribute!.Policy!);
        Assert.NotNull(policy);
        Assert.Contains(policy!.Requirements, requirement => requirement is Microsoft.AspNetCore.Authorization.Infrastructure.AssertionRequirement);
        var forged = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("platform-provider-issuer", "https://localhost:8443/realms/autocare360"),
             new Claim("sub", "synthetic-subject"), new Claim("platform_admin", "true")], "EmployeeSession"));
        var result = await provider.GetRequiredService<IAuthorizationService>()
            .AuthorizeAsync(forged, new Microsoft.AspNetCore.Http.DefaultHttpContext(), attribute.Policy!);
        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task UnauthenticatedRequestsFailBeforeWorkspaceServicesAreResolved()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddControllers();
        using var provider = services.BuildServiceProvider();
        var controller = new PlatformWorkspaceController(provider, null!)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { RequestServices = provider } }
        };
        var result = Assert.IsType<ObjectResult>(await controller.SelectGarage(Guid.NewGuid(), default));
        Assert.Equal(400, result.StatusCode);
        var create = Assert.IsType<ObjectResult>(await controller.CreateRequest(null!, "synthetic-key", default));
        Assert.Equal(400, create.StatusCode);
        var checkIn = Assert.IsType<ObjectResult>(await controller.CheckIn(Guid.NewGuid(), new CheckInRequestBody("synthetic"), default));
        Assert.Equal(400, checkIn.StatusCode);
        var schedule = Assert.IsType<ObjectResult>(await controller.ScheduleRequest(Guid.NewGuid(), new ScheduleRequestBody("synthetic", DateTime.UtcNow), default));
        Assert.Equal(400, schedule.StatusCode);
        var cancel = Assert.IsType<ObjectResult>(await controller.CancelRequest(Guid.NewGuid(), new CancelRequestBody("synthetic", null), default));
        Assert.Equal(400, cancel.StatusCode);
    }
}
