using AutoCare360.Api.Controllers;
using AutoCare360.Api.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class PlatformUiSignInTests
{
    [Fact]
    public void UiSignInUsesFixedLocalDestinationAndPlatformScheme()
    {
        using var services = new ServiceCollection().AddSingleton(new PlatformLocalMode(true)).BuildServiceProvider();
        var controller = new LocalPlatformAuthenticationController(null!, services);
        var challenge = Assert.IsType<ChallengeResult>(controller.SignInUi());
        Assert.Equal("/platform", challenge.Properties!.RedirectUri);
        Assert.Equal(new[] { PlatformAuthentication.OidcScheme }, challenge.AuthenticationSchemes);
    }

    [Fact]
    public void UiSignInIsUnavailableWhenLocalModeIsDisabled()
    {
        using var services = new ServiceCollection().AddSingleton(new PlatformLocalMode(false)).BuildServiceProvider();
        Assert.IsType<NotFoundResult>(new LocalPlatformAuthenticationController(null!, services).SignInUi());
    }
}
