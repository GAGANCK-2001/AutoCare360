using System.IdentityModel.Tokens.Jwt;
using System.Collections.Concurrent;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using AutoCare360.Api.Security;
using AutoCare360.Application.Users;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class LocalPlatformOpenIdTests
{
    private const string Tenant = "11111111-1111-1111-1111-111111111111";
    private const string Client = "22222222-2222-2222-2222-222222222222";
    private const string ObjectId = "33333333-3333-3333-3333-333333333333";
    private const string Issuer = "https://identity.example.test/v2.0";
    private const string PlatformCookie = "__Host-AutoCare360-Platform";

    [Fact]
    public async Task DatabaseBoundTicketRequiresValidatedCookieAndLiveMatchingState()
    {
        using var host = new Host(keycloak: true, boundSessions: true);
        using var client = host.Browser();
        var callback = await SignIn(client, host.Provider);
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        Assert.Equal(1, host.BoundSessions.Created);
        var cookie = Assert.Single(callback.Headers.GetValues("Set-Cookie"), x => x.StartsWith(PlatformCookie + "="));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/auth/platform/session")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/platform/garages")).StatusCode);
        var csrf = await client.GetAsync("/api/v1/auth/csrf");
        var xsrf = Assert.Single(csrf.Headers.GetValues("Set-Cookie"), x => x.StartsWith("XSRF-TOKEN="))
            .Split(';')[0].Split('=', 2)[1];
        using (var write = new HttpRequestMessage(HttpMethod.Post, "/api/v1/service-requests")
               { Content = new StringContent("{}", Encoding.UTF8, "application/json") })
        {
            write.Headers.Add("X-XSRF-TOKEN", Uri.UnescapeDataString(xsrf));
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(write)).StatusCode);
        }
        using var forged = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost:55643"), HandleCookies = false, AllowAutoRedirect = false });
        forged.DefaultRequestHeaders.Add("X-Platform-Session", host.BoundSessions.FirstId.ToString("D"));
        forged.DefaultRequestHeaders.Add("X-Platform-Subject", ObjectId);
        Assert.Equal(HttpStatusCode.Unauthorized, (await forged.GetAsync("/api/v1/auth/platform/session")).StatusCode);
        host.BoundSessions.RevokeAll();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/platform/session")).StatusCode);
        forged.DefaultRequestHeaders.Add("Cookie", cookie.Split(';')[0]);
        Assert.Equal(HttpStatusCode.Unauthorized, (await forged.GetAsync("/api/v1/auth/platform/session")).StatusCode);
    }

    [Fact]
    public async Task PlatformAntiforgeryRequiresTheSameValidatedServerHeldSession()
    {
        using var host = new Host(keycloak: true, boundSessions: true);
        using var first = host.Browser();
        Assert.Equal(HttpStatusCode.Redirect, (await SignIn(first, host.Provider)).StatusCode);
        var csrf = await first.GetAsync("/api/v1/auth/platform/csrf");
        Assert.Equal(HttpStatusCode.NoContent, csrf.StatusCode);
        Assert.Equal("no-store", csrf.Headers.CacheControl?.ToString());
        var cookies = csrf.Headers.GetValues("Set-Cookie").Select(x => x.Split(';')[0]).ToArray();
        var token = Uri.UnescapeDataString(Assert.Single(cookies, x => x.StartsWith("XSRF-TOKEN=")).Split('=', 2)[1]);
        using var missing = new HttpRequestMessage(HttpMethod.Post, "/fixture/platform-csrf");
        Assert.Equal(HttpStatusCode.BadRequest, (await first.SendAsync(missing)).StatusCode);
        using var valid = new HttpRequestMessage(HttpMethod.Post, "/fixture/platform-csrf");
        valid.Headers.Add("X-XSRF-TOKEN", token);
        Assert.Equal(HttpStatusCode.NoContent, (await first.SendAsync(valid)).StatusCode);

        using var second = host.Browser();
        var secondLogin = await SignIn(second, host.Provider);
        var secondCookie = Assert.Single(secondLogin.Headers.GetValues("Set-Cookie"), x => x.StartsWith(PlatformCookie + "=")).Split(';')[0];
        using var crossSession = host.CreateClient(new WebApplicationFactoryClientOptions
            { BaseAddress = new Uri("https://localhost:55643"), HandleCookies = false, AllowAutoRedirect = false });
        using var replay = new HttpRequestMessage(HttpMethod.Post, "/fixture/platform-csrf");
        replay.Headers.Add("Cookie", secondCookie + "; " + string.Join("; ", cookies));
        replay.Headers.Add("X-XSRF-TOKEN", token);
        Assert.Equal(HttpStatusCode.BadRequest, (await crossSession.SendAsync(replay)).StatusCode);
        host.BoundSessions.RevokeAll();
        using var revoked = new HttpRequestMessage(HttpMethod.Post, "/fixture/platform-csrf");
        revoked.Headers.Add("X-XSRF-TOKEN", token);
        Assert.Equal(HttpStatusCode.BadRequest, (await first.SendAsync(revoked)).StatusCode);
    }

    [Theory]
    [InlineData("issuer")]
    [InlineData("audience")]
    [InlineData("nonce")]
    [InlineData("expired")]
    public async Task InvalidOidcResponsesCannotCreateBoundSessions(string failure)
    {
        using var host = new Host(keycloak: true, boundSessions: true);
        host.Provider.Failure = failure;
        using var client = host.Browser();
        Assert.Equal(HttpStatusCode.Unauthorized, (await SignIn(client, host.Provider)).StatusCode);
        Assert.Equal(0, host.BoundSessions.Created);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BoundTicketFailsClosedWhenStateIsUnavailableOrMismatched(bool unavailable)
    {
        using var host = new Host(keycloak: true, boundSessions: true);
        using var client = host.Browser();
        Assert.Equal(HttpStatusCode.Redirect, (await SignIn(client, host.Provider)).StatusCode);
        if (unavailable) host.BoundSessions.Unavailable = true; else host.BoundSessions.ChangeSubject();
        var response = await client.GetAsync("/api/v1/auth/platform/session");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.DoesNotContain("sensitive backend error", await response.Content.ReadAsStringAsync());
        Assert.DoesNotContain(host.Logs.Messages, x => x.Contains("sensitive backend error", StringComparison.Ordinal));
    }

    [Fact]
    public async Task UnavailableSessionStateCannotIssueACookieOrLeakBackendDetails()
    {
        using var host = new Host(keycloak: true, boundSessions: true);
        host.BoundSessions.Unavailable = true;
        using var client = host.Browser();
        var response = await SignIn(client, host.Provider);
        Assert.True(response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.InternalServerError);
        Assert.False(response.Headers.TryGetValues("Set-Cookie", out var values) && values.Any(x => x.StartsWith(PlatformCookie + "=", StringComparison.Ordinal)));
        Assert.Equal(0, host.BoundSessions.Created);
        Assert.DoesNotContain("sensitive backend error", await response.Content.ReadAsStringAsync());
        Assert.DoesNotContain(host.Logs.Messages, x => x.Contains("sensitive backend error", StringComparison.Ordinal));
    }

    [Fact]
    public async Task BoundTicketLogoutRevokesStateAndDeniesCookieReplay()
    {
        using var host = new Host(keycloak: true, boundSessions: true);
        using var client = host.Browser();
        var callback = await SignIn(client, host.Provider);
        var cookie = Assert.Single(callback.Headers.GetValues("Set-Cookie"), x => x.StartsWith(PlatformCookie + "="));
        var csrf = await client.GetAsync("/api/v1/auth/platform/csrf");
        var xsrf = Assert.Single(csrf.Headers.GetValues("Set-Cookie"), x => x.StartsWith("XSRF-TOKEN="))
            .Split(';')[0].Split('=', 2)[1];
        using var logout = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/platform/logout");
        logout.Headers.Add("X-XSRF-TOKEN", Uri.UnescapeDataString(xsrf));
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(logout)).StatusCode);
        Assert.Equal(1, host.BoundSessions.Revoked);
        using var replay = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost:55643"), HandleCookies = false, AllowAutoRedirect = false });
        replay.DefaultRequestHeaders.Add("Cookie", cookie.Split(';')[0]);
        Assert.Equal(HttpStatusCode.Unauthorized, (await replay.GetAsync("/api/v1/auth/platform/session")).StatusCode);
    }

    [Fact]
    public async Task ForgedTicketAndIdentityWithoutValidatedCallbackCannotCreateSessionState()
    {
        var state = new SyntheticTicketSessionState();
        var store = new DatabaseBoundPlatformTicketStore(new LocalPlatformTicketStore(TimeProvider.System), state, TimeProvider.System);
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim("platform-provider-issuer", PlatformAuthentication.KeycloakIssuer),
            new Claim("sub", ObjectId)], PlatformAuthentication.CookieScheme));
        var ticket = new AuthenticationTicket(principal, new AuthenticationProperties { ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(5) }, PlatformAuthentication.CookieScheme);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.StoreAsync(ticket, new Microsoft.AspNetCore.Http.DefaultHttpContext(), default));
        Assert.Equal(0, state.Created);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TicketCapacityFailureFailsClosedAndAttemptsSessionCleanup(bool cleanupUnavailable)
    {
        var clock = TimeProvider.System;
        var tickets = new LocalPlatformTicketStore(clock);
        var expiry = clock.GetUtcNow().AddMinutes(5);
        for (var i = 0; i < 100; i++)
        {
            var placeholder = new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity()),
                new AuthenticationProperties { ExpiresUtc = expiry }, PlatformAuthentication.CookieScheme);
            await tickets.StoreAsync(placeholder);
        }

        var state = new SyntheticTicketSessionState { FailRevocation = cleanupUnavailable };
        var store = new DatabaseBoundPlatformTicketStore(tickets, state, clock);
        var identity = new PlatformIdentityKey(PlatformAuthentication.KeycloakIssuer, ObjectId);
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("platform-provider-issuer", identity.Issuer), new Claim("sub", identity.SubjectId)],
            PlatformAuthentication.CookieScheme));
        var ticket = new AuthenticationTicket(principal, new AuthenticationProperties { ExpiresUtc = expiry },
            PlatformAuthentication.CookieScheme);
        var context = new DefaultHttpContext();
        context.Items[PlatformAuthentication.ValidatedKeycloakIdentity] = identity;

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => store.StoreAsync(ticket, context, default));
        Assert.Equal("Platform session is unavailable.", failure.Message);
        Assert.Equal(1, state.Created);
        Assert.Equal(cleanupUnavailable ? 0 : 1, state.Revoked);
        var live = await state.FindLiveAsync(state.FirstId, identity, clock, default);
        if (cleanupUnavailable) Assert.NotNull(live); else Assert.Null(live);
    }

    [Fact]
    public async Task KeycloakIdentitySignsInButRealPolicyStillDeniesPlatformAccess()
    {
        using var host = new Host(keycloak: true);
        using var client = host.Browser();
        Assert.Equal(HttpStatusCode.Redirect, (await SignIn(client, host.Provider)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/auth/platform/session")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/platform/garages")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/me")).StatusCode);
        using var employee = host.Browser();
        employee.DefaultRequestHeaders.Add("X-Synthetic-Employee", "yes");
        Assert.Equal(HttpStatusCode.Unauthorized, (await employee.GetAsync("/api/v1/auth/platform/session")).StatusCode);
        var csrf = await client.GetAsync("/api/v1/auth/csrf");
        var xsrf = Assert.Single(csrf.Headers.GetValues("Set-Cookie"), x => x.StartsWith("XSRF-TOKEN="))
            .Split(';')[0].Split('=', 2)[1];
        using var logout = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/platform/logout");
        logout.Headers.Add("X-XSRF-TOKEN", Uri.UnescapeDataString(xsrf));
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(logout)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/platform/session")).StatusCode);
        Assert.DoesNotContain(host.Logs.Messages, message => message.Contains("synthetic-secret", StringComparison.Ordinal) ||
            message.Contains(ObjectId, StringComparison.Ordinal) || message.Contains(host.Provider.IdToken, StringComparison.Ordinal));
    }

    [Fact]
    public async Task StalePlatformCookieFromPreviousHostDoesNotBreakNewSignIn()
    {
        using var previous = new Host(keycloak: true);
        using var oldBrowser = previous.Browser();
        var oldResponse = await SignIn(oldBrowser, previous.Provider);
        var oldCookie = Assert.Single(oldResponse.Headers.GetValues("Set-Cookie"),
            x => x.StartsWith(PlatformCookie + "=", StringComparison.Ordinal)).Split(';')[0];

        using var restarted = new Host(keycloak: true);
        using var browser = restarted.Browser();
        browser.DefaultRequestHeaders.Add("Cookie", oldCookie);
        var response = await SignIn(browser, restarted.Provider);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/api/v1/auth/platform/session", response.Headers.Location?.OriginalString);
    }

    [Theory]
    [InlineData("issuer")]
    [InlineData("audience")]
    [InlineData("expired")]
    [InlineData("signature")]
    [InlineData("nonce")]
    [InlineData("missing-sub")]
    [InlineData("bad-sub")]
    [InlineData("duplicate-sub")]
    public async Task InvalidKeycloakResponsesAreDenied(string failure)
    {
        using var host = new Host(keycloak: true);
        host.Provider.Failure = failure;
        using var client = host.Browser();
        Assert.Equal(HttpStatusCode.Unauthorized, (await SignIn(client, host.Provider)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/platform/session")).StatusCode);
    }

    [Fact]
    public async Task KeycloakSyntheticAssignmentIsSeparateFromTheRealPolicy()
    {
        using var host = new Host(syntheticAuthorization: true, keycloak: true);
        using var client = host.Browser();
        Assert.Equal(HttpStatusCode.Redirect, (await SignIn(client, host.Provider)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/v1/platform/garages")).StatusCode);
        host.Assigned = true;
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/platform/garages")).StatusCode);
        host.Assigned = false;
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/v1/platform/garages")).StatusCode);
    }

    [Fact]
    public async Task KeycloakRejectsUntrustedDiscoveryEndpointsAndRedirects()
    {
        using var host = new Host(keycloak: true);
        host.Provider.BadAuthorizationEndpoint = true;
        using var browser = host.Browser();
        var start = await browser.GetAsync("/api/v1/auth/platform/sign-in");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, start.StatusCode);
        Assert.Null(start.Headers.Location);
        using var handler = new LocalKeycloakBackchannel();
        var sockets = Assert.IsType<SocketsHttpHandler>(handler.InnerHandler);
        Assert.False(sockets.AllowAutoRedirect);
        Assert.False(sockets.UseProxy);
        Assert.NotNull(sockets.ConnectCallback);
        Assert.Null(sockets.SslOptions.RemoteCertificateValidationCallback);
        using var backchannel = new HttpClient(handler, disposeHandler: false);
        foreach (var url in new[] { "http://localhost:8443/realms/autocare360/protocol/openid-connect/token",
            "https://example.test:8443/realms/autocare360/protocol/openid-connect/token",
            "https://localhost.evil.test:8443/realms/autocare360/protocol/openid-connect/token",
            "https://user@localhost:8443/realms/autocare360/protocol/openid-connect/token",
            "https://localhost:8444/realms/autocare360/protocol/openid-connect/token",
            "https://localhost:8443/elsewhere", "https://localhost:8443/realms/autocare360/protocol/openid-connect/token?extra=1" })
            await Assert.ThrowsAsync<HttpRequestException>(() => backchannel.GetAsync(url));
        Assert.True(LocalKeycloakBackchannel.IsAllowed(new Uri(PlatformAuthentication.KeycloakIssuer + "/.well-known/openid-configuration")));
        Assert.True(LocalKeycloakBackchannel.IsAllowed(new Uri(PlatformAuthentication.KeycloakIssuer + "/protocol/openid-connect/certs")));
        Assert.True(LocalKeycloakBackchannel.IsAllowed(new Uri(PlatformAuthentication.KeycloakIssuer + "/protocol/openid-connect/token")));
    }

    [Fact]
    public async Task SignInCallbackSessionLogoutAndReplayUseOnlyThePlatformScheme()
    {
        using var host = new Host();
        using var client = host.Browser();
        var callback = await SignIn(client, host.Provider);
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        Assert.True(host.Provider.ObservedCodeVerifier);
        Assert.Equal("/api/v1/auth/platform/session", callback.Headers.Location!.OriginalString);
        var cookie = Assert.Single(callback.Headers.GetValues("Set-Cookie"), x => x.StartsWith(PlatformCookie + "="));
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/auth/platform/session")).StatusCode);
        var replayedCallback = await client.GetAsync("/api/v1/auth/platform/callback?code=synthetic-code&state=" + Uri.EscapeDataString(host.Provider.State));
        Assert.Equal(HttpStatusCode.Unauthorized, replayedCallback.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/auth/platform/session")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/platform/garages")).StatusCode);
        using var employee = host.Browser();
        employee.DefaultRequestHeaders.Add("X-Synthetic-Employee", "yes");
        Assert.Equal(HttpStatusCode.Forbidden, (await employee.GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await employee.GetAsync("/api/v1/platform/garages")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await employee.GetAsync("/api/v1/auth/platform/session")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/api/v1/auth/platform/logout", null)).StatusCode);
        var csrf = await client.GetAsync("/api/v1/auth/csrf");
        var xsrf = Assert.Single(csrf.Headers.GetValues("Set-Cookie"), x => x.StartsWith("XSRF-TOKEN="))
            .Split(';')[0].Split('=', 2)[1];
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/platform/logout");
        request.Headers.Add("X-XSRF-TOKEN", Uri.UnescapeDataString(xsrf));
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(request)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/platform/session")).StatusCode);
        using var replay = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost:55643"), HandleCookies = false, AllowAutoRedirect = false });
        replay.DefaultRequestHeaders.Add("Cookie", cookie.Split(';')[0]);
        Assert.Equal(HttpStatusCode.Unauthorized, (await replay.GetAsync("/api/v1/auth/platform/session")).StatusCode);
        Assert.DoesNotContain(host.Logs.Messages, message => message.Contains("synthetic-code", StringComparison.Ordinal) ||
            message.Contains("synthetic-access-token", StringComparison.Ordinal) || message.Contains("synthetic-secret", StringComparison.Ordinal) ||
            (!string.IsNullOrEmpty(host.Provider.State) && message.Contains(host.Provider.State, StringComparison.Ordinal)) ||
            (!string.IsNullOrEmpty(host.Provider.Nonce) && message.Contains(host.Provider.Nonce, StringComparison.Ordinal)) ||
            (!string.IsNullOrEmpty(host.Provider.IdToken) && message.Contains(host.Provider.IdToken, StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("issuer")]
    [InlineData("audience")]
    [InlineData("expired")]
    [InlineData("rejected")]
    [InlineData("nonce")]
    [InlineData("signature")]
    [InlineData("tenant")]
    [InlineData("object")]
    public async Task InvalidProviderResponsesNeverCreateASession(string failure)
    {
        using var host = new Host();
        host.Provider.Failure = failure;
        using var client = host.Browser();
        var response = await SignIn(client, host.Provider);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False(response.Headers.TryGetValues("Set-Cookie", out var values) &&
            values.Any(x => x.StartsWith(PlatformCookie + "=", StringComparison.Ordinal)));
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("synthetic-code", body);
        Assert.DoesNotContain("synthetic-secret", body);
        Assert.DoesNotContain(host.Logs.Messages, message => message.Contains("synthetic-code", StringComparison.Ordinal) ||
            message.Contains("synthetic-secret", StringComparison.Ordinal) ||
            (!string.IsNullOrEmpty(host.Provider.State) && message.Contains(host.Provider.State, StringComparison.Ordinal)) ||
            (!string.IsNullOrEmpty(host.Provider.Nonce) && message.Contains(host.Provider.Nonce, StringComparison.Ordinal)) ||
            (!string.IsNullOrEmpty(host.Provider.IdToken) && message.Contains(host.Provider.IdToken, StringComparison.Ordinal)));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/platform/session")).StatusCode);
    }

    [Fact]
    public async Task SyntheticAssignmentIsRequiredInATestOnlyPolicy()
    {
        using var host = new Host(syntheticAuthorization: true);
        using var client = host.Browser();
        Assert.Equal(HttpStatusCode.Redirect, (await SignIn(client, host.Provider)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/v1/platform/garages")).StatusCode);
        host.Assigned = true;
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/platform/garages")).StatusCode);
        host.Assigned = false;
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/v1/platform/garages")).StatusCode);
    }

    [Fact]
    public async Task CallbackAndSignInRejectNonlocalOrInsecureRequests()
    {
        using var host = new Host();
        using var client = host.Browser();
        using var nonlocal = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/platform/sign-in");
        nonlocal.Headers.Host = "remote.example";
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(nonlocal)).StatusCode);
        using var alias = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/platform/sign-in");
        alias.Headers.Host = "127.0.0.1:55643";
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(alias)).StatusCode);
        using var wrongPort = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/platform/callback?code=x&state=x");
        wrongPort.Headers.Host = "localhost:444";
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(wrongPort)).StatusCode);
        using var insecure = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("http://localhost"), AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Forbidden, (await insecure.GetAsync("/api/v1/auth/platform/callback?code=x&state=x")).StatusCode);
        using var remoteHost = new Host(remote: true);
        using var remote = remoteHost.Browser();
        Assert.Equal(HttpStatusCode.Forbidden, (await remote.GetAsync("/api/v1/auth/platform/sign-in")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await remote.GetAsync("/api/v1/auth/platform/callback?code=x&state=x")).StatusCode);
    }

    [Fact]
    public void SignInConfigurationCannotEnableOutsideGuardedLocalMode()
    {
        using var host = new Host(local: false);
        Assert.Throws<InvalidOperationException>(() => host.Browser());
        using var keycloak = new Host(local: false, keycloak: true);
        Assert.Throws<InvalidOperationException>(() => keycloak.Browser());
    }

    [Fact]
    public void KeycloakRejectsUnknownProviderAndClientConfiguration()
    {
        using var wrongClient = new Host(keycloak: true, clientOverride: "other-client");
        Assert.Throws<InvalidOperationException>(() => wrongClient.Browser());
        using var unknownProvider = new Host(keycloak: true, providerOverride: "unknown");
        Assert.Throws<InvalidOperationException>(() => unknownProvider.Browser());
    }

    [Fact]
    public void KeycloakRuntimeOptionsKeepFixedIssuerHttpsAndClient()
    {
        using var host = new Host(keycloak: true, useSyntheticMetadata: false);
        var options = host.Services.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>().Get("LocalPlatformOidc");
        Assert.Equal(PlatformAuthentication.KeycloakIssuer, options.Authority);
        Assert.Equal(PlatformAuthentication.KeycloakIssuer, options.TokenValidationParameters.ValidIssuer);
        Assert.Equal(PlatformAuthentication.KeycloakClientId, options.ClientId);
        Assert.Equal(PlatformAuthentication.KeycloakClientId, options.TokenValidationParameters.ValidAudience);
        Assert.True(options.RequireHttpsMetadata);
        Assert.True(options.UsePkce);
        Assert.False(options.SaveTokens);
        Assert.Equal(PushedAuthorizationBehavior.Disable, options.PushedAuthorizationBehavior);
    }

    [Fact]
    public async Task SessionStoreEnforcesCapacityExpiryAndRestartIsolation()
    {
        var clock = new MutableClock();
        var store = new LocalPlatformTicketStore(clock);
        AuthenticationTicket Ticket(DateTimeOffset? expires) => new(new ClaimsPrincipal(new ClaimsIdentity("platform-test")),
            new AuthenticationProperties { ExpiresUtc = expires }, "platform-test");
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.StoreAsync(Ticket(null)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.StoreAsync(Ticket(clock.GetUtcNow())));
        var first = await store.StoreAsync(Ticket(clock.GetUtcNow().AddMinutes(1)));
        for (var i = 1; i < 100; i++) await store.StoreAsync(Ticket(clock.GetUtcNow().AddMinutes(1)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.StoreAsync(Ticket(clock.GetUtcNow().AddMinutes(1))));
        Assert.NotNull(await store.RetrieveAsync(first));
        Assert.Null(await new LocalPlatformTicketStore(clock).RetrieveAsync(first));
        clock.Now = clock.Now.AddMinutes(1);
        Assert.Null(await store.RetrieveAsync(first));
        Assert.NotNull(await store.StoreAsync(Ticket(clock.GetUtcNow().AddMinutes(1))));
    }

    [Fact]
    public async Task MissingOrAlteredStateCannotCreateASession()
    {
        using var host = new Host();
        using var client = host.Browser();
        var start = await client.GetAsync("/api/v1/auth/platform/sign-in");
        Assert.Equal(HttpStatusCode.Redirect, start.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/platform/callback?code=synthetic-code&state=invalid")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/platform/session")).StatusCode);
        Assert.False(host.Provider.ObservedCodeVerifier);
    }

    private static async Task<HttpResponseMessage> SignIn(HttpClient client, Provider provider)
    {
        var start = await client.GetAsync("/api/v1/auth/platform/sign-in");
        Assert.Equal(HttpStatusCode.Redirect, start.StatusCode);
        var query = QueryHelpers.ParseQuery(start.Headers.Location!.Query);
        Assert.Equal("code", query["response_type"].ToString());
        Assert.Equal("S256", query["code_challenge_method"].ToString());
        Assert.Equal("https://localhost:55643/api/v1/auth/platform/callback", query["redirect_uri"].ToString());
        provider.Nonce = query["nonce"].ToString();
        provider.Challenge = query["code_challenge"].ToString();
        provider.State = query["state"].ToString();
        var state = Uri.EscapeDataString(provider.State);
        return await client.GetAsync("/api/v1/auth/platform/callback?code=synthetic-code&state=" + state);
    }

    private sealed class Host : WebApplicationFactory<Program>
    {
        private readonly string root = Directory.CreateTempSubdirectory("platform-oidc-tests-").FullName;
        private readonly bool syntheticAuthorization;
        private readonly bool local;
        private readonly bool remote;
        private readonly bool keycloak;
        private readonly string? clientOverride;
        private readonly string? providerOverride;
        private readonly bool useSyntheticMetadata;
        private readonly bool boundSessions;
        public Provider Provider { get; }
        public SyntheticTicketSessionState BoundSessions { get; } = new();
        public CaptureLogs Logs { get; } = new();
        public bool Assigned { get; set; }
        public Host(bool syntheticAuthorization = false, bool local = true, bool remote = false, bool keycloak = false,
            string? clientOverride = null, string? providerOverride = null, bool useSyntheticMetadata = true, bool boundSessions = false)
        {
            this.syntheticAuthorization = syntheticAuthorization;
            this.local = local;
            this.remote = remote;
            this.keycloak = keycloak;
            this.clientOverride = clientOverride;
            this.providerOverride = providerOverride;
            this.useSyntheticMetadata = useSyntheticMetadata;
            this.boundSessions = boundSessions;
            Provider = new Provider(keycloak);
            File.WriteAllText(Path.Combine(root, "blocklist.txt"), "synthetic-blocked-value");
        }
        public HttpClient Browser() => CreateClient(new WebApplicationFactoryClientOptions
        { BaseAddress = new Uri("https://localhost:55643"), AllowAutoRedirect = false, HandleCookies = true });

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            foreach (var (key, value) in new Dictionary<string, string?>
            {
                ["LocalDevelopment:Enabled"] = local.ToString(), ["AuthenticationTesting:Enabled"] = "false",
                ["AuthenticationTesting:KeyDirectory"] = root,
                ["AuthenticationTesting:PasswordBlocklist"] = Path.Combine(root, "blocklist.txt"),
                ["ConnectionStrings:AutoCare360"] = @"Server=localhost\SQLEXPRESS;Database=AutoCare360;Integrated Security=true",
                ["PlatformIdentity:LocalSignInEnabled"] = "true", ["PlatformIdentity:TenantId"] = Tenant,
                ["PlatformIdentity:Provider"] = providerOverride ?? (keycloak ? "Keycloak" : "Entra"),
                ["PlatformIdentity:ClientId"] = clientOverride ?? (keycloak ? PlatformAuthentication.KeycloakClientId : Client),
                ["PlatformIdentity:ClientSecret"] = "synthetic-secret"
            }) builder.UseSetting(key, value);
            builder.ConfigureTestServices(services =>
            {
                services.AddLogging(logging => logging.AddProvider(Logs));
                services.AddSingleton<IStartupFilter>(new Loopback(remote));
                services.AddSingleton<IStartupFilter>(new PlatformCsrfProbe());
                if (boundSessions)
                    services.PostConfigure<CookieAuthenticationOptions>(PlatformAuthentication.CookieScheme, options =>
                        options.SessionStore = new DatabaseBoundPlatformTicketStore(new LocalPlatformTicketStore(TimeProvider.System), BoundSessions, TimeProvider.System));
                services.PostConfigure<OpenIdConnectOptions>("LocalPlatformOidc", options =>
                {
                    if (!useSyntheticMetadata) return;
                    options.Authority = null;
                    options.Configuration = new OpenIdConnectConfiguration
                    {
                        Issuer = Provider.ExpectedIssuer, AuthorizationEndpoint = Provider.AuthorizationEndpoint,
                        TokenEndpoint = "https://identity.example.test/token", SigningKeys = { Provider.Key }
                    };
                    options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(options.Configuration);
                    options.TokenValidationParameters.ValidIssuer = Provider.ExpectedIssuer;
                    options.Backchannel = new HttpClient(Provider, disposeHandler: false);
                    options.PushedAuthorizationBehavior = PushedAuthorizationBehavior.Disable;
                });
                services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, EmployeeHandler>("SyntheticEmployee", _ => { });
                services.PostConfigure<AuthenticationOptions>(options => options.Schemes.Single(s => s.Name == "EmployeeSession").HandlerType = typeof(EmployeeHandler));
                if (syntheticAuthorization)
                {
                    services.AddSingleton<IPlatformGarageDirectory, EmptyDirectory>();
                    services.PostConfigure<AuthorizationOptions>(options => options.AddPolicy("platform.garages.read", policy =>
                        policy.AddAuthenticationSchemes("LocalPlatformSession").RequireAuthenticatedUser()
                            .RequireAssertion(c => Assigned && (keycloak
                                ? c.User.FindFirstValue("platform-provider-issuer") == PlatformAuthentication.KeycloakIssuer && c.User.FindFirstValue("sub") == ObjectId
                                : c.User.FindFirstValue("tid") == Tenant && c.User.FindFirstValue("oid") == ObjectId))));
                }
            });
        }
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) { Provider.Dispose(); if (Directory.Exists(root)) Directory.Delete(root, true); }
        }
    }

    private sealed class PlatformCsrfProbe : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, following) =>
            {
                if (context.Request.Path == "/fixture/platform-csrf" && context.Request.Method == "POST")
                {
                    var antiforgery = context.RequestServices.GetRequiredService<IAntiforgery>();
                    context.Response.StatusCode = await PlatformAntiforgery.ValidateAsync(context, antiforgery) ? 204 : 400;
                    return;
                }
                await following(context);
            });
            next(app);
        };
    }

    private sealed class SyntheticTicketSessionState : IPlatformTicketSessionState
    {
        private readonly Dictionary<Guid, (PlatformIdentityKey Identity, DateTimeOffset Expires, bool Revoked)> rows = [];
        public bool Unavailable { get; set; }
        public bool FailRevocation { get; set; }
        public int Created { get; private set; }
        public int Revoked { get; private set; }
        public Guid FirstId => rows.Keys.Single();
        public void RevokeAll() { foreach (var id in rows.Keys.ToArray()) { var row = rows[id]; rows[id] = (row.Identity, row.Expires, true); } }
        public void ChangeSubject() { foreach (var id in rows.Keys.ToArray()) { var row = rows[id]; rows[id] = (row.Identity with { SubjectId = "other" }, row.Expires, row.Revoked); } }
        public Task<(Guid Id, string Revision)> CreateForTicketAsync(PlatformIdentityKey identity, string trustedIssuer,
            DateTimeOffset ticketExpiresAt, Guid correlationId, TimeProvider clock, CancellationToken ct)
        {
            if (Unavailable) throw new InvalidOperationException("synthetic sensitive backend error");
            if (identity.Issuer != trustedIssuer || correlationId == Guid.Empty) throw new InvalidOperationException();
            var id = Guid.NewGuid(); rows.Add(id, (identity, ticketExpiresAt, false)); Created++;
            return Task.FromResult((id, "AAAAAAAAAAA="));
        }
        public Task<(string Revision, DateTimeOffset ExpiresAt)?> FindLiveAsync(Guid id, PlatformIdentityKey identity, TimeProvider clock, CancellationToken ct)
        {
            if (Unavailable) throw new InvalidOperationException("synthetic sensitive backend error");
            return Task.FromResult<(string, DateTimeOffset)?>(rows.TryGetValue(id, out var row) && row.Identity == identity && !row.Revoked && row.Expires > clock.GetUtcNow()
                ? ("AAAAAAAAAAA=", row.Expires) : null);
        }
        public Task<bool> RevokeAsync(Guid id, string expectedRevision, Guid correlationId, TimeProvider clock, CancellationToken ct)
        {
            if (FailRevocation) throw new InvalidOperationException("synthetic sensitive backend error");
            if (Unavailable) throw new InvalidOperationException("synthetic sensitive backend error");
            if (!rows.TryGetValue(id, out var row) || row.Revoked || expectedRevision != "AAAAAAAAAAA=") return Task.FromResult(false);
            rows[id] = (row.Identity, row.Expires, true); Revoked++; return Task.FromResult(true);
        }
    }

    private sealed class Loopback(bool remote) : IStartupFilter
    {
        public Action<Microsoft.AspNetCore.Builder.IApplicationBuilder> Configure(Action<Microsoft.AspNetCore.Builder.IApplicationBuilder> next) => app =>
        {
            app.Use(nextMiddleware => context =>
            {
                context.Connection.RemoteIpAddress = remote ? IPAddress.Parse("192.0.2.10") : IPAddress.Loopback;
                context.Connection.LocalIpAddress = IPAddress.Loopback;
                return nextMiddleware(context);
            });
            next(app);
        };
    }

    private sealed class EmployeeHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (Request.Headers["X-Synthetic-Employee"] != "yes") return Task.FromResult(AuthenticateResult.NoResult());
            var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim("role", "administrator")], Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }

    private sealed class EmptyDirectory : IPlatformGarageDirectory
    {
        public Task<PlatformGaragePage> ListAsync(int pageNumber, int pageSize, CancellationToken ct) => Task.FromResult(new PlatformGaragePage([], pageNumber, pageSize, 0));
        public Task<PlatformGarageDetail?> FindAsync(Guid garageId, int pageNumber, int pageSize, CancellationToken ct) => Task.FromResult<PlatformGarageDetail?>(null);
    }

    private sealed class Provider(bool keycloak) : HttpMessageHandler
    {
        private readonly RSA rsa = RSA.Create(2048);
        public RsaSecurityKey Key => new(rsa) { KeyId = "synthetic-test-key" };
        public string ExpectedIssuer => keycloak ? PlatformAuthentication.KeycloakIssuer : Issuer;
        public bool BadAuthorizationEndpoint { get; set; }
        public string AuthorizationEndpoint => BadAuthorizationEndpoint ? "https://untrusted.example/authorize" :
            keycloak ? PlatformAuthentication.KeycloakIssuer + "/protocol/openid-connect/auth" : "https://identity.example.test/authorize";
        public string Nonce { get; set; } = "";
        public string Challenge { get; set; } = "";
        public string State { get; set; } = "";
        public string Failure { get; set; } = "";
        public string IdToken { get; private set; } = "";
        public bool ObservedCodeVerifier { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var form = QueryHelpers.ParseQuery("?" + await request.Content!.ReadAsStringAsync(cancellationToken));
            var verifier = form["code_verifier"].ToString();
            ObservedCodeVerifier = !string.IsNullOrWhiteSpace(verifier) &&
                Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))) == Challenge;
            if (Failure == "rejected" || !ObservedCodeVerifier) return new HttpResponseMessage(HttpStatusCode.BadRequest)
            { Content = new StringContent("{\"error\":\"invalid_grant\"}", Encoding.UTF8, "application/json") };
            var now = DateTime.UtcNow;
            using var wrongRsa = Failure == "signature" ? RSA.Create(2048) : null;
            var signingKey = wrongRsa is null ? Key : new RsaSecurityKey(wrongRsa) { KeyId = "synthetic-test-key" };
            var claims = new List<Claim>
            {
                new(JwtRegisteredClaimNames.Iat, EpochTime.GetIntDate(now).ToString(System.Globalization.CultureInfo.InvariantCulture), ClaimValueTypes.Integer64),
                new("nonce", Failure == "nonce" ? "wrong" : Nonce)
            };
            if (Failure != "missing-sub") claims.Add(new Claim("sub", Failure == "bad-sub" ? "  " : ObjectId));
            if (Failure == "duplicate-sub") claims.Add(new Claim("sub", "other-synthetic-subject"));
            if (!keycloak)
            {
                claims.Add(new Claim("oid", Failure == "object" ? Guid.Empty.ToString("D") : ObjectId));
                claims.Add(new Claim("tid", Failure == "tenant" ? Client : Tenant));
            }
            var token = new JwtSecurityToken(Failure == "issuer" ? "https://wrong.example.test" : ExpectedIssuer,
                Failure == "audience" ? "wrong-client" : keycloak ? PlatformAuthentication.KeycloakClientId : Client,
                claims,
                now.AddMinutes(-10), Failure == "expired" ? now.AddMinutes(-5) : now.AddMinutes(5),
                new SigningCredentials(signingKey, SecurityAlgorithms.RsaSha256));
            IdToken = new JwtSecurityTokenHandler().WriteToken(token);
            var body = JsonSerializer.Serialize(new { access_token = "synthetic-access-token", id_token = IdToken, token_type = "Bearer", expires_in = 300 });
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
        protected override void Dispose(bool disposing) { if (disposing) rsa.Dispose(); base.Dispose(disposing); }
    }

    private sealed class CaptureLogs : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Messages { get; } = new();
        public ILogger CreateLogger(string categoryName) => this;
        public void Dispose() { }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel level, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Enqueue(formatter(state, exception) + " " + exception);
    }

    private sealed class MutableClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

}
