
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using AutoCare360.Application.Users;
using AutoCare360.Application.ServiceHistory;
using AutoCare360.Domain.Users;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class AuthenticationHttpTests
{
    private const string Prefix = "/api/v1/auth/";
    private const string AuthCookie = "__Host-AutoCare360";
    private const string RequestCookie = "XSRF-TOKEN";
    private const string FrameworkCookie = "__Host-AutoCare360-Antiforgery";
    private const string Tenant = "synthetic-garage";
    private const string Login = "test-employee";

    [Fact]
    public async Task LoginSetsIsolatedCookiesAndReturnsOnlySafeCurrentUser()
    {
        using var host = new Host();
        using var browser = host.Browser();
        using var csrf = await browser.GetAsync("csrf");
        Assert.Equal(HttpStatusCode.NoContent, csrf.StatusCode);
        AssertCookie(csrf, FrameworkCookie, httpOnly: true, "strict");
        AssertCookie(csrf, RequestCookie, httpOnly: false, "strict");
        var anonymousToken = browser[RequestCookie];

        using var login = await browser.PostAsync("login", host.ValidLogin);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        AssertCookie(login, AuthCookie, httpOnly: true, "lax");
        Assert.NotEqual(anonymousToken, browser[RequestCookie]);
        Assert.Null(login.Headers.Location);
        using var body = System.Text.Json.JsonDocument.Parse(await login.Content.ReadAsStringAsync());
        Assert.Equal(new[] { "displayName", "permissions", "roles", "tenantCode", "tenantId", "userId" },
            body.RootElement.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(host.Data.Employee.Id, body.RootElement.GetProperty("userId").GetGuid());
        Assert.Contains(body.RootElement.GetProperty("permissions").EnumerateArray(), x => x.GetString() == "vehicles.write");
        Assert.NotNull(host.Data.LastSession);
        Assert.NotEqual(host.Data.LastSession!.Id, browser[AuthCookie]);
        Assert.DoesNotContain(host.Data.Employee.Id.ToString(),
            System.Text.Encoding.UTF8.GetString(host.Data.LastSession.ProtectedTicket));

        using var me = await browser.GetAsync("me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        Assert.Equal("no-store", me.Headers.CacheControl?.ToString());
        Assert.Equal(await login.Content.ReadAsStringAsync(), await me.Content.ReadAsStringAsync());
        using var operational = await browser.GetRawAsync("/api/v1/customers");
        Assert.Equal(HttpStatusCode.NotFound, operational.StatusCode);
    }

    [Fact]
    public async Task SignInReplacesSessionAndRejectsOldCookieAndOldCsrf()
    {
        using var host = new Host();
        using var browser = host.Browser();
        await browser.LoginAsync(host);
        var oldCookie = browser[AuthCookie];
        var oldToken = browser[RequestCookie];
        using var replaced = await browser.PostAsync("login", host.ValidLogin);
        Assert.Equal(HttpStatusCode.OK, replaced.StatusCode);
        Assert.NotEqual(oldCookie, browser[AuthCookie]);
        using var stale = await browser.PostAsync("logout", token: oldToken);
        await AssertProblem(stale, HttpStatusCode.BadRequest);
        using var replay = host.Browser();
        replay[AuthCookie] = oldCookie;
        using var me = await replay.GetAsync("me");
        await AssertProblem(me, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task LoginFailuresAreGenericForUnknownTenantUnknownEmployeeAndUnusableAccounts()
    {
        using var host = new Host();
        using var browser = host.Browser();
        await browser.BootstrapAsync();
        using var invalid = await browser.PostAsync("login", new { tenantCode = Tenant, userLogin = Login, password = "wrong" });
        await AssertProblem(invalid, HttpStatusCode.Unauthorized);
        var title = await Title(invalid);
        foreach (var request in new[]
        {
            new { tenantCode = "unknown", userLogin = Login, password = host.Password },
            new { tenantCode = Tenant, userLogin = "unknown", password = host.Password }
        })
        {
            using var response = await browser.PostAsync("login", request);
            await AssertProblem(response, HttpStatusCode.Unauthorized);
            Assert.Equal(title, await Title(response));
        }

        host.Data.UsePendingAccount();
        using var pending = await browser.PostAsync("login", host.ValidLogin);
        await AssertProblem(pending, HttpStatusCode.Unauthorized);
        host.Data.Employee.Activate(host.Data.Hash(host.Password));
        for (var i = 0; i < 5; i++) host.Data.Employee.RecordFailure(host.Clock.GetUtcNow().UtcDateTime);
        using var locked = await browser.PostAsync("login", host.ValidLogin);
        await AssertProblem(locked, HttpStatusCode.Unauthorized);
        host.Data.Employee.Deactivate();
        using var inactive = await browser.PostAsync("login", host.ValidLogin);
        await AssertProblem(inactive, HttpStatusCode.Unauthorized);
        Assert.Equal(title, await Title(pending));
        Assert.Equal(title, await Title(locked));
        Assert.Equal(title, await Title(inactive));
        Assert.Empty(browser[AuthCookie]);
    }

    [Fact]
    public async Task LogoutIsRepeatableAndRejectsCookieReplay()
    {
        using var host = new Host();
        using var browser = host.Browser();
        await browser.LoginAsync(host);
        var old = browser[AuthCookie];
        using var logout = await browser.PostAsync("logout");
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Empty(browser[AuthCookie]);
        using var repeated = await browser.PostAsync("logout");
        Assert.Equal(HttpStatusCode.NoContent, repeated.StatusCode);
        browser[AuthCookie] = old;
        using var replay = await browser.GetAsync("me");
        await AssertProblem(replay, HttpStatusCode.Unauthorized);
        Assert.NotNull(host.Data.LastSession!.RevokedAtUtc);
    }

    [Fact]
    public async Task PasswordChangeChecksPolicyAndInvalidatesEveryPriorSession()
    {
        using var host = new Host();
        using var first = host.Browser();
        using var second = host.Browser();
        await first.LoginAsync(host);
        await second.LoginAsync(host);

        using var wrong = await first.PostAsync("password/change", new { currentPassword = "wrong", newPassword = Guid.NewGuid().ToString("N") });
        await AssertProblem(wrong, HttpStatusCode.BadRequest);
        using var blocked = await first.PostAsync("password/change", new { currentPassword = host.Password, newPassword = host.Blocked });
        await AssertProblem(blocked, HttpStatusCode.BadRequest);
        var newPassword = Guid.NewGuid().ToString("N");
        using var changed = await first.PostAsync("password/change", new { currentPassword = host.Password, newPassword });
        Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);
        Assert.Empty(first[AuthCookie]);
        using var secondMe = await second.GetAsync("me");
        await AssertProblem(secondMe, HttpStatusCode.Unauthorized);
        using var oldLogin = await first.PostAsync("login", host.ValidLogin);
        await AssertProblem(oldLogin, HttpStatusCode.Unauthorized);
        using var newLogin = await first.PostAsync("login", new { tenantCode = Tenant, userLogin = Login, password = newPassword });
        Assert.Equal(HttpStatusCode.OK, newLogin.StatusCode);
    }

    [Theory]
    [InlineData("role")]
    [InlineData("account")]
    [InlineData("tenant")]
    public async Task ChangedSecurityStateRejectsExistingTickets(string change)
    {
        using var host = new Host();
        using var browser = host.Browser();
        await browser.LoginAsync(host);
        host.Data.ChangeState(change);
        using var me = await browser.GetAsync("me");
        await AssertProblem(me, HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("role")]
    [InlineData("account")]
    [InlineData("tenant")]
    public async Task SessionCreationRechecksIdentityAfterPasswordVerification(string change)
    {
        using var host = new Host();
        using var browser = host.Browser();
        await browser.BootstrapAsync();
        host.Data.BeforeCreate = () => host.Data.ChangeState(change);
        using var result = await browser.PostAsync("login", host.ValidLogin);
        await AssertProblem(result, HttpStatusCode.Unauthorized);
        Assert.Empty(browser[AuthCookie]);
        Assert.Null(host.Data.LastSession);
    }

    [Fact]
    public async Task RetrievedSessionsRenewUntilTheAbsoluteDeadline()
    {
        using var host = new Host();
        using var browser = host.Browser();
        await browser.LoginAsync(host);
        for (var step = 0; step < 23; step++)
        {
            host.Clock.Advance(TimeSpan.FromMinutes(20));
            using var me = await browser.GetAsync("me");
            Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        }

        host.Clock.Advance(TimeSpan.FromMinutes(20));
        using var expired = await browser.GetAsync("me");
        await AssertProblem(expired, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task UnusedSessionExpiresAtIdleDeadline()
    {
        using var host = new Host();
        using var browser = host.Browser();
        await browser.LoginAsync(host);
        host.Clock.Advance(TimeSpan.FromMinutes(30));
        using var response = await browser.GetAsync("me");
        await AssertProblem(response, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ConcurrentRenewalCannotReviveRevokedSession()
    {
        using var host = new Host();
        using var browser = host.Browser();
        await browser.LoginAsync(host);
        using var parallel = host.Browser();
        parallel[AuthCookie] = browser[AuthCookie];
        host.Clock.Advance(TimeSpan.FromMinutes(1));
        var renewalEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseRenewal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Data.RetrievalHook = async () =>
        {
            renewalEntered.TrySetResult();
            await releaseRenewal.Task.WaitAsync(TimeSpan.FromSeconds(10));
        };
        var inFlight = parallel.GetAsync("me");
        try
        {
            await renewalEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            using var logout = await browser.PostAsync("logout");
            Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        }
        finally { releaseRenewal.TrySetResult(); }
        using var response = await inFlight;
        await AssertProblem(response, HttpStatusCode.Unauthorized);
        Assert.NotNull(host.Data.LastSession!.RevokedAtUtc);
    }

    [Fact]
    public async Task AntiforgeryRejectsMissingMalformedMismatchedAndStaleTokens()
    {
        using var host = new Host();
        using var browser = host.Browser();
        using var another = host.Browser();
        await browser.BootstrapAsync();
        await another.BootstrapAsync();
        using var missing = await browser.PostAsync("login", host.ValidLogin, token: "");
        await AssertProblem(missing, HttpStatusCode.BadRequest);
        using var malformed = await browser.PostAsync("login", host.ValidLogin, token: "invalid");
        await AssertProblem(malformed, HttpStatusCode.BadRequest);
        using var mismatch = await browser.PostAsync("login", host.ValidLogin, token: another[RequestCookie]);
        await AssertProblem(mismatch, HttpStatusCode.BadRequest);
        var anonymous = browser[RequestCookie];
        await browser.LoginAsync(host);
        using var stale = await browser.PostAsync("logout", token: anonymous);
        await AssertProblem(stale, HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData(2, 100)]
    [InlineData(100, 2)]
    public async Task AuthRateLimitsReturnStructured429(int source, int global)
    {
        using var host = new Host(sourceLimit: source, globalLimit: global);
        using var browser = host.Browser();
        await browser.BootstrapAsync();
        using var login = await browser.PostAsync("login", host.ValidLogin);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        using var limited = await browser.GetAsync("me");
        await AssertProblem(limited, HttpStatusCode.TooManyRequests);
        Assert.NotNull(limited.Headers.RetryAfter);
    }

    [Fact]
    public async Task SessionInfrastructureOutageReturns503WithoutLeakingSensitiveValues()
    {
        using var host = new Host();
        using var browser = host.Browser();
        await browser.LoginAsync(host);
        host.Data.Unavailable = true;
        using var me = await browser.GetAsync("me");
        await AssertProblem(me, HttpStatusCode.ServiceUnavailable);
        Assert.DoesNotContain(host.Password, await me.Content.ReadAsStringAsync());
        Assert.DoesNotContain(browser[AuthCookie], await me.Content.ReadAsStringAsync());
        Assert.DoesNotContain(host.Data.LastSession!.Id, await me.Content.ReadAsStringAsync());
        using var logout = await browser.PostAsync("logout");
        await AssertProblem(logout, HttpStatusCode.ServiceUnavailable);
        var logs = string.Join('\n', host.Logs.Messages);
        Assert.DoesNotContain(host.Password, logs);
        Assert.DoesNotContain(browser[AuthCookie], logs);
        Assert.DoesNotContain(host.Data.LastSession.Id, logs);
    }

    [Theory]
    [InlineData("Production", true)]
    [InlineData("Production", false)]
    [InlineData("Test", false)]
    public async Task AuthAndPreviewAreUnavailableOutsideTheirExplicitMode(string environment, bool enabled)
    {
        using var host = new Host(environment, enabled);
        using var browser = host.Browser();
        using var csrf = await browser.GetAsync("csrf");
        await AssertProblem(csrf, HttpStatusCode.NotFound);
        using var operation = await browser.GetRawAsync("/api/v1/vehicles");
        await AssertProblem(operation, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task RealAuthCannotBeReachedOverHttpOrFromAnExternalOrigin()
    {
        using var host = new Host();
        using var browser = host.Browser(secure: false);
        using var csrf = await browser.GetAsync("csrf");
        await AssertProblem(csrf, HttpStatusCode.Forbidden);
        using var secure = host.Browser();
        await secure.BootstrapAsync();
        using var invalid = await secure.PostAsync("login", host.ValidLogin, origin: "https://external.example.test");
        await AssertProblem(invalid, HttpStatusCode.Forbidden);
        using var valid = await secure.PostAsync("login", host.ValidLogin, origin: "https://localhost");
        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
    }

    [Fact]
    public async Task LocalDevelopmentPreviewRejectsANonLoopbackHost()
    {
        using var host = new Host("Development", false);
        using var client = host.CreateDefaultClient(new Uri("https://example.test"));
        using var response = await client.GetAsync("/api/v1/customers");
        await AssertProblem(response, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task EnabledModeRejectsAnUnapprovedDatabaseAtStartup()
    {
        using var host = new Host(database: "AutoCare360");
        var error = await Record.ExceptionAsync(async () =>
        {
            using var browser = host.Browser();
            using var response = await browser.GetAsync("csrf");
        });
        Assert.Contains("dedicated local SQL Express catalog", error?.ToString());
    }

    [Theory]
    [InlineData("Test", true)]
    [InlineData("Development", false)]
    public async Task RerunCatalogSwitchIsHonoredOnlyInTestEnvironment(string environment, bool accepted)
    {
        using var host = new Host(environment: environment, operational: true,
            database: HarnessTarget.Rerun, tenantIsolationRerun: true);
        if (accepted)
        {
            using var browser = host.Browser();
            using var csrf = await browser.GetAsync("csrf");
            Assert.Equal(HttpStatusCode.NoContent, csrf.StatusCode);
        }
        else
        {
            var error = await Record.ExceptionAsync(async () =>
            {
                using var browser = host.Browser();
                using var response = await browser.GetAsync("csrf");
            });
            Assert.Contains("dedicated local SQL Express catalog", error?.ToString());
        }
    }

    [Fact]
    public async Task InvalidFieldsReturn400AndMissingSessionReturns401WithoutRedirect()
    {
        using var host = new Host();
        using var browser = host.Browser();
        await browser.BootstrapAsync();
        var oversized = new string('r', 257);
        using var invalid = await browser.PostAsync("login", new { tenantCode = Tenant, userLogin = Login, password = oversized });
        await AssertProblem(invalid, HttpStatusCode.BadRequest);
        Assert.DoesNotContain(oversized, await invalid.Content.ReadAsStringAsync());
        using var me = await browser.GetAsync("me");
        await AssertProblem(me, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task SecuredOperationsRequireSessionAndServerSidePermission()
    {
        using var host = new Host(operational: true, role: "technician");
        using var browser = host.Browser();
        using var anonymous = await browser.GetRawAsync("/api/v1/customers");
        await AssertProblem(anonymous, HttpStatusCode.Unauthorized);
        await browser.LoginAsync(host);
        using var read = await browser.GetRawAsync("/api/v1/customers");
        await AssertProblem(read, HttpStatusCode.Forbidden);
        using var health = await browser.GetRawAsync("/api/v1/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        host.Data.ChangeState("role");
        using var stale = await browser.GetRawAsync("/api/v1/customers");
        await AssertProblem(stale, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task SecuredMutationRequiresAntiforgeryBeforeOpeningSql()
    {
        using var host = new Host(operational: true);
        using var browser = host.Browser();
        await browser.LoginAsync(host);
        using var response = await browser.PostRawAsync("/api/v1/customers",
            new { firstName = "Synthetic", lastName = "Test", email = "test@example.test", phoneNumber = "555-0101" }, "");
        await AssertProblem(response, HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task DevelopmentPreviewDoesNotExposeUnprotectedOperationalEndpoints()
    {
        using var host = new Host("Development", false);
        using var browser = host.Browser();
        using var response = await browser.GetRawAsync("/api/v1/vehicles");
        await AssertProblem(response, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ServiceRequestsRequirePermissionAndAntiforgery()
    {
        using var host = new Host(operational: true);
        using var browser = host.Browser();
        using var anonymous = await browser.GetRawAsync("/api/v1/service-requests");
        await AssertProblem(anonymous, HttpStatusCode.Unauthorized);
        await browser.LoginAsync(host);
        using var invalid = await browser.PostRawAsync("/api/v1/service-requests", new { }, "");
        await AssertProblem(invalid, HttpStatusCode.BadRequest);

    }

    [Fact]
    public async Task ServiceRequestsDenyUnassignedRoles()
    {
        using var host = new Host(operational: true, role: "technician");
        using var browser = host.Browser();
        await browser.LoginAsync(host);
        using var denied = await browser.GetRawAsync("/api/v1/service-requests");
        await AssertProblem(denied, HttpStatusCode.Forbidden);
        using var write = await browser.PostRawAsync("/api/v1/service-requests", new { }, null);
        await AssertProblem(write, HttpStatusCode.Forbidden);
    }
    [Fact]
    public async Task SensitiveApiResponsesCarryNoStoreAndDefensiveHeadersEvenOnFailure()
    {
        using var host = new Host(operational: true);
        using var browser = host.Browser();
        using var missing = await browser.GetRawAsync("/api/v1/customers");
        await AssertProblem(missing, HttpStatusCode.Unauthorized);
        AssertHeaders(missing);

        await browser.LoginAsync(host);
        host.Data.Unavailable = true;
        using var unavailable = await browser.GetAsync("me");
        await AssertProblem(unavailable, HttpStatusCode.ServiceUnavailable);
        AssertHeaders(unavailable);

        static void AssertHeaders(HttpResponseMessage response)
        {
            Assert.True(response.Headers.CacheControl?.NoStore);
            Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
            Assert.Equal("DENY", Assert.Single(response.Headers.GetValues("X-Frame-Options")));
            Assert.Equal("no-referrer", Assert.Single(response.Headers.GetValues("Referrer-Policy")));
        }
    }

    [Theory]
    [InlineData("GET", "/api/v1/estimates", false)]
    [InlineData("GET", "/api/v1/estimates/00000000-0000-4000-8000-000000000001", false)]
    [InlineData("POST", "/api/v1/repair-orders/00000000-0000-4000-8000-000000000001/estimates", true)]
    [InlineData("PUT", "/api/v1/estimates/00000000-0000-4000-8000-000000000001/draft", true)]
    [InlineData("POST", "/api/v1/estimates/00000000-0000-4000-8000-000000000001/revise", true)]
    [InlineData("POST", "/api/v1/estimates/00000000-0000-4000-8000-000000000001/submit", true)]
    [InlineData("POST", "/api/v1/estimates/00000000-0000-4000-8000-000000000001/approve", true)]
    [InlineData("POST", "/api/v1/estimates/00000000-0000-4000-8000-000000000001/decline", true)]
    [InlineData("POST", "/api/v1/estimates/00000000-0000-4000-8000-000000000001/cancel", true)]
    public async Task EstimateRoutesDenyUnassignedRoles(string method, string path, bool write)
    {
        using var host = new Host(operational: true, role: "technician");
        using var browser = host.Browser();
        await browser.LoginAsync(host);
        using var response = write ? await browser.PostRawAsync(path, new { }, null, method: new HttpMethod(method)) : await browser.GetRawAsync(path);
        await AssertProblem(response, HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData("/api/v1/estimates/00000000-0000-4000-8000-000000000001/submit")]
    [InlineData("/api/v1/estimates/00000000-0000-4000-8000-000000000001/approve")]
    [InlineData("/api/v1/estimates/00000000-0000-4000-8000-000000000001/decline")]
    public async Task EstimateWritesRequireAntiforgery(string path)
    {
        using var host = new Host(operational: true, role: "administrator");
        using var browser = host.Browser();
        await browser.LoginAsync(host);
        using var response = await browser.PostRawAsync(path, new { }, "");
        await AssertProblem(response, HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task AdvisorCannotRecordCustomerDecisions()
    {
        using var host = new Host(operational: true, role: "service-advisor");
        using var browser = host.Browser();
        await browser.LoginAsync(host);
        foreach (var action in new[] { "approve", "decline", "cancel" })
        {
            using var response = await browser.PostRawAsync("/api/v1/estimates/00000000-0000-4000-8000-000000000001/" + action, new { }, null);
            await AssertProblem(response, HttpStatusCode.Forbidden);
        }
    }

    [Theory]
    [InlineData("administrator")]
    [InlineData("service-advisor")]
    [InlineData("technician")]
    [InlineData("claims-officer")]
    [InlineData("inventory-manager")]
    [InlineData("accountant")]
    public async Task HistoryDeniesOtherRolesBeforeReading(string role)
    {
        var reader = new HistoryReader();
        using var host = new Host(operational: true, role: role, history: reader);
        using var browser = host.Browser();
        await browser.LoginAsync(host);
        using var response = await browser.GetRawAsync("/api/v1/vehicles/" + Guid.NewGuid() + "/service-history");
        await AssertProblem(response, HttpStatusCode.Forbidden);
        Assert.Equal(0, reader.Calls);
    }

    [Fact]
    public async Task HistoryRequiresSessionAndValidatesPagingBeforeReading()
    {
        var reader = new HistoryReader();
        using var host = new Host(operational: true, role: "workshop-manager", history: reader);
        using var browser = host.Browser();
        var path = "/api/v1/vehicles/" + Guid.NewGuid() + "/service-history";
        using var anonymous = await browser.GetRawAsync(path);
        await AssertProblem(anonymous, HttpStatusCode.Unauthorized);
        await browser.LoginAsync(host);
        foreach (var query in new[] { "?pageNumber=0", "?pageSize=0", "?pageSize=101", "?pageNumber=2147483648", "?pageSize=bad" })
        {
            using var response = await browser.GetRawAsync(path + query);
            await AssertProblem(response, HttpStatusCode.BadRequest);
        }
        Assert.Equal(0, reader.Calls);
    }

    [Theory]
    [InlineData("missing", 404)]
    [InlineData("foreign", 404)]
    [InlineData("conflict", 409)]
    [InlineData("unavailable", 503)]
    [InlineData("unexpected", 500)]
    public async Task HistoryMapsReadFailuresToSafeProblemDetails(string scenario, int status)
    {
        var reader = new HistoryReader { Failure = scenario };
        using var host = new Host(operational: true, role: "workshop-manager", history: reader);
        using var browser = host.Browser();
        await browser.LoginAsync(host);
        using var response = await browser.GetRawAsync("/api/v1/vehicles/" + Guid.NewGuid() + "/service-history");
        await AssertProblem(response, (HttpStatusCode)status);
        Assert.DoesNotContain("private diagnostic", await response.Content.ReadAsStringAsync());
        Assert.Equal(1, reader.Calls);
    }

    [Fact]
    public async Task HistoryReturnsOnlyMinimalPageAndForwardsLargePaging()
    {
        var reader = new HistoryReader();
        using var host = new Host(operational: true, role: "workshop-manager", history: reader);
        using var browser = host.Browser();
        await browser.LoginAsync(host);
        var vehicle = Guid.NewGuid();
        using var response = await browser.GetRawAsync("/api/v1/vehicles/" + vehicle + "/service-history?pageNumber=2147483647&pageSize=100");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(new[] { "items", "pageNumber", "pageSize", "totalCount" },
            json.RootElement.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(int.MaxValue, json.RootElement.GetProperty("pageNumber").GetInt32());
        Assert.Equal(100, json.RootElement.GetProperty("pageSize").GetInt32());
        Assert.Equal(vehicle, reader.Vehicle);
    }

    private sealed class HistoryReader : IServiceHistoryReader
    {
        public int Calls;
        public Guid Vehicle;
        public string? Failure;
        public Task<ServiceHistoryPage> ReadAsync(Guid vehicleId, int page, int size, CancellationToken ct)
        {
            Calls++; Vehicle = vehicleId;
            if (Failure is "missing" or "foreign") throw new HistoryNotFoundException();
            if (Failure == "conflict") throw new HistoryConflictException();
            if (Failure == "unavailable") throw new HistoryUnavailableException();
            if (Failure == "unexpected") throw new InvalidOperationException("private diagnostic");
            return Task.FromResult(new ServiceHistoryPage([], page, size, 0));
        }
    }
    private static void AssertCookie(HttpResponseMessage response, string name, bool httpOnly, string sameSite)
    {
        var header = Assert.Single(response.Headers.GetValues("Set-Cookie"),
            value => value.StartsWith(name + "=", StringComparison.Ordinal));
        Assert.Contains("; secure", header, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("; path=/", header, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("; samesite=" + sameSite, header, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(httpOnly, header.Contains("; httponly", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain("; domain=", header, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task AssertProblem(HttpResponseMessage response, HttpStatusCode status)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(status == response.StatusCode, $"Expected {(int)status}, got {(int)response.StatusCode}: {body}");
        Assert.Null(response.Headers.Location);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain("<html", body, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<string?> Title(HttpResponseMessage response)
    {
        using var document = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty("title").GetString();
    }

    [Fact]
    public async Task BillingDeniesUnlistedRolesAndRequiresCsrfForWrites()
    {
        using var technician = new Host(operational: true, role: "technician");
        using var denied = technician.Browser();
        await denied.LoginAsync(technician);
        using var read = await denied.GetRawAsync("/api/v1/invoices");
        await AssertProblem(read, HttpStatusCode.Forbidden);
        using var write = await denied.PostRawAsync("/api/v1/repair-orders/00000000-0000-4000-8000-000000000001/invoices", null, null);
        await AssertProblem(write, HttpStatusCode.Forbidden);

        using var manager = new Host(operational: true, role: "workshop-manager");
        using var browser = manager.Browser();
        await browser.LoginAsync(manager);
        using var csrf = await browser.PostRawAsync("/api/v1/repair-orders/00000000-0000-4000-8000-000000000001/invoices", new { }, "");
        await AssertProblem(csrf, HttpStatusCode.BadRequest);
        using var payment = await browser.GetRawAsync("/api/v1/invoices/00000000-0000-4000-8000-000000000001/payments");
        await AssertProblem(payment, HttpStatusCode.Forbidden);
    }
    [Fact]
    public async Task GarageDirectoryRequiresAdministratorAndUsesVerifiedTenant()
    {
        const string endpoint = "/api/v1/garage-administration";
        using var north = new Host(operational: true, role: RoleCatalog.Administrator, garageDirectory: true);
        using var south = new Host(operational: true, role: RoleCatalog.Administrator, garageDirectory: true);
        using var technician = new Host(operational: true, role: "technician", garageDirectory: true);
        using var a = north.Browser();
        using var b = south.Browser();
        using var t = technician.Browser();
        using var anonymous = north.Browser();
        using var missing = await anonymous.GetRawAsync(endpoint + "/garage");
        await AssertProblem(missing, HttpStatusCode.Unauthorized);
        using var missingPage = await anonymous.GetRawAsync(endpoint + "/garage?pageNumber=2&pageSize=1");
        await AssertProblem(missingPage, HttpStatusCode.Unauthorized);
        await a.LoginAsync(north);
        await b.LoginAsync(south);
        await t.LoginAsync(technician);
        using var denied = await t.GetRawAsync(endpoint + "/employees");
        await AssertProblem(denied, HttpStatusCode.Forbidden);
        using var deniedPage = await t.GetRawAsync(endpoint + "/garage?pageNumber=2&pageSize=1");
        await AssertProblem(deniedPage, HttpStatusCode.Forbidden);

        // Separate synthetic tenant identities; a supplied ID cannot change the verified context.
        using var own = await a.GetRawAsync(endpoint + "/garage?pageNumber=1&pageSize=2&tenantId=" + south.Data.Employee.TenantId);
        Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        var overview = await own.Content.ReadFromJsonAsync<GarageOverview>();
        Assert.Equal(north.Data.Employee.TenantId, overview!.Id);
        Assert.NotEqual(south.Data.Employee.TenantId, overview.Id);
        Assert.Equal(3, overview.Workshops.TotalCount);
        Assert.Equal(1, overview.Workshops.PageNumber);
        Assert.Equal(2, overview.Workshops.PageSize);
        Assert.Equal(new[] { "OWN-1", "OWN-2" }, overview.Workshops.Items.Select(x => x.Code));
        using var next = await a.GetRawAsync(endpoint + "/garage?pageNumber=2&pageSize=2");
        var nextGarage = await next.Content.ReadFromJsonAsync<GarageOverview>();
        Assert.Equal(HttpStatusCode.OK, next.StatusCode);
        Assert.Equal(3, nextGarage!.Workshops.TotalCount);
        Assert.Equal("OWN-3", Assert.Single(nextGarage.Workshops.Items).Code);
        using var past = await a.GetRawAsync(endpoint + "/garage?pageNumber=3&pageSize=2");
        Assert.Equal(HttpStatusCode.OK, past.StatusCode);
        var pastGarage = await past.Content.ReadFromJsonAsync<GarageOverview>();
        Assert.Empty(pastGarage!.Workshops.Items);
        Assert.Equal(3, pastGarage.Workshops.TotalCount);
        Assert.DoesNotContain("FOREIGN", await next.Content.ReadAsStringAsync());
        foreach (var query in new[] { "?pageNumber=0", "?pageNumber=1000001", "?pageSize=0", "?pageSize=101", "?pageSize=bad", "?pageNumber=2147483648" })
        {
            using var invalidGarage = await a.GetRawAsync(endpoint + "/garage" + query);
            await AssertProblem(invalidGarage, HttpStatusCode.BadRequest);
        }
        using var boundary = await a.GetRawAsync(endpoint + "/garage?pageNumber=1000000&pageSize=100");
        Assert.Equal(HttpStatusCode.OK, boundary.StatusCode);
        using var other = await b.GetRawAsync(endpoint + "/garage");
        Assert.Equal(south.Data.Employee.TenantId, (await other.Content.ReadFromJsonAsync<GarageOverview>())!.Id);
        using var invalid = await a.GetRawAsync(endpoint + "/employees?pageSize=101");
        await AssertProblem(invalid, HttpStatusCode.BadRequest);
        using var valid = await a.GetRawAsync(endpoint + "/employees?state=Active&sortBy=name&pageSize=1");
        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
        Assert.Equal("no-store", valid.Headers.CacheControl?.ToString());
        Assert.DoesNotContain("passwordHash", await valid.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        north.Data.ChangeState("account");
        using var revoked = await a.GetRawAsync(endpoint + "/employees");
        await AssertProblem(revoked, HttpStatusCode.Unauthorized);
    }

    private sealed class DirectoryStub(AutoCare360.Application.Tenancy.ICurrentTenant tenant) : IGarageAdministrationReader
    {
        public Task<GarageOverview?> ReadGarageAsync(WorkshopDirectoryQuery query, CancellationToken ct)
        {
            var own = tenant.TenantId;
            var rows = new[] { (own, "OWN-1"), (own, "OWN-2"), (own, "OWN-3"), (Guid.Empty, "FOREIGN") };
            var scoped = rows.Where(row => row.Item1 == own).OrderBy(row => row.Item2).ToArray();
            var items = scoped.Skip((query.PageNumber - 1) * query.PageSize).Take(query.PageSize)
                .Select(row => new WorkshopOverview(Guid.NewGuid(), row.Item2, row.Item2, null)).ToArray();
            return Task.FromResult<GarageOverview?>(new(own, "SYNTHETIC", "Fixture", true, DateTime.UtcNow, null,
                new(items, query.PageNumber, query.PageSize, scoped.Length)));
        }

        public Task<EmployeeDirectoryPage> ListEmployeesAsync(EmployeeDirectoryQuery query, CancellationToken ct) =>
            Task.FromResult(new EmployeeDirectoryPage([], query.PageNumber, query.PageSize, 0));
    }

    [Fact]
    public async Task PlatformEndpointsDenyEmployeesAndForgedPlatformClaims()
    {
        using var host = new Host(operational: true, role: RoleCatalog.Administrator);
        using var browser = host.Browser();
        using var anonymous = await browser.GetRawAsync("/api/v1/platform/garages");
        await AssertProblem(anonymous, HttpStatusCode.Unauthorized);
        await browser.LoginAsync(host);
        using var denied = await browser.GetRawAsync("/api/v1/platform/garages?role=super-admin");
        await AssertProblem(denied, HttpStatusCode.Forbidden);
        using var forged = new HttpRequestMessage(HttpMethod.Get, "/api/v1/platform/garages/" + Guid.NewGuid());
        forged.Headers.Add("X-Test-Platform", "assigned");
        using var client = host.CreateDefaultClient(new Uri("https://localhost"));
        forged.Headers.Add("Cookie", AuthCookie + "=" + browser[AuthCookie]);
        using var response = await client.SendAsync(forged);
        await AssertProblem(response, HttpStatusCode.Forbidden);
        Assert.Throws<ArgumentException>(() => RoleCatalog.RequireKnown("super-admin"));
        Assert.False(RoleCatalog.Grants(RoleCatalog.Administrator, "platform.garages.read"));
    }

    [Fact]
    public async Task RealPlatformPolicyDeniesAuthenticatedPrincipalWithForgedClaims()
    {
        using var host = new Host(operational: true, forgedPlatform: true);
        using var client = host.CreateDefaultClient(new Uri("https://localhost"));
        client.DefaultRequestHeaders.Add("X-Test-Platform", "assigned");
        // A 403 rather than a 401 confirms that the test handler authenticated the principal.
        using var list = await client.GetAsync("/api/v1/platform/garages");
        await AssertProblem(list, HttpStatusCode.Forbidden);
        using var detail = await client.GetAsync("/api/v1/platform/garages/" + Guid.NewGuid());
        await AssertProblem(detail, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task AuthorizedSyntheticPlatformIdentityCannotCreateGarages()
    {
        using var host = new Host(operational: true, syntheticPlatform: true, forgedPlatform: true);
        using var client = host.CreateDefaultClient(new Uri("https://localhost"));
        client.DefaultRequestHeaders.Add("X-Test-Platform", "assigned");
        using var read = await client.GetAsync("/api/v1/platform/garages");
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        var routes = host.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText == "api/v1/platform/garages").ToArray();
        var route = Assert.Single(routes);
        Assert.Equal(new[] { "GET" }, route.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods);
        using var create = await client.PostAsync("/api/v1/platform/garages", JsonContent.Create(new { name = "x" }));
        await AssertProblem(create, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task SyntheticPlatformBoundaryExposesOnlyGarageMetadata()
    {
        using var host = new Host(operational: true, syntheticPlatform: true);
        using var client = host.CreateDefaultClient(new Uri("https://localhost"));
        using var denied = await client.GetAsync("/api/v1/platform/garages");
        Assert.NotEqual(HttpStatusCode.OK, denied.StatusCode);
        client.DefaultRequestHeaders.Add("X-Test-Platform", "assigned");
        using var list = await client.GetAsync("/api/v1/platform/garages");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var page = await list.Content.ReadFromJsonAsync<PlatformGaragePage>();
        Assert.Equal(2, page!.TotalCount);
        Assert.Equal(2, page.Items.Count);
        using var listJson = System.Text.Json.JsonDocument.Parse(await list.Content.ReadAsStringAsync());
        Assert.Equal(new[] { "items", "pageNumber", "pageSize", "totalCount" }, listJson.RootElement.EnumerateObject().Select(p => p.Name).Order().ToArray());
        Assert.Equal(new[] { "code", "id", "isActive", "name" }, listJson.RootElement.GetProperty("items")[0].EnumerateObject().Select(p => p.Name).Order().ToArray());
        using var detail = await client.GetAsync("/api/v1/platform/garages/" + PlatformDirectoryStub.North);
        var body = await detail.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        var garage = System.Text.Json.JsonSerializer.Deserialize<PlatformGarageDetail>(body, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        Assert.Equal("NORTH", garage!.Code);
        Assert.Equal(2, garage.Workshops.Items.Count);
        Assert.Equal("NORTH-WORKSHOP", garage.Workshops.Items[0].Code);
        Assert.Equal(2, garage.Workshops.TotalCount);
        Assert.Equal(1, garage.Workshops.PageNumber);
        Assert.Equal(20, garage.Workshops.PageSize);
        using var next = await client.GetAsync("/api/v1/platform/garages/" + PlatformDirectoryStub.North + "?pageNumber=2&pageSize=1");
        var nextPage = await next.Content.ReadFromJsonAsync<PlatformGarageDetail>();
        Assert.Equal(HttpStatusCode.OK, next.StatusCode);
        Assert.Equal("NORTH-WORKSHOP-2", Assert.Single(nextPage!.Workshops.Items).Code);
        Assert.Equal(2, nextPage.Workshops.TotalCount);
        using var json = System.Text.Json.JsonDocument.Parse(body);
        Assert.Equal(new[] { "code", "id", "isActive", "name", "workshops" }, json.RootElement.EnumerateObject().Select(p => p.Name).Order().ToArray());
        Assert.Equal(new[] { "items", "pageNumber", "pageSize", "totalCount" }, json.RootElement.GetProperty("workshops").EnumerateObject().Select(p => p.Name).Order().ToArray());
        Assert.Equal(new[] { "code", "id", "name" }, json.RootElement.GetProperty("workshops").GetProperty("items")[0].EnumerateObject().Select(p => p.Name).Order().ToArray());
        Assert.DoesNotContain("SOUTH-WORKSHOP", body);
        Assert.DoesNotContain("employee", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("customer", body, StringComparison.OrdinalIgnoreCase);
        using var missing = await client.GetAsync("/api/v1/platform/garages/" + Guid.NewGuid());
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        using var invalid = await client.GetAsync("/api/v1/platform/garages?pageSize=101");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        foreach (var query in new[] { "?pageNumber=0", "?pageNumber=1000001", "?pageSize=101", "?pageSize=bad", "?pageNumber=2147483648" })
        {
            using var invalidDetail = await client.GetAsync("/api/v1/platform/garages/" + PlatformDirectoryStub.North + query);
            Assert.Equal(HttpStatusCode.BadRequest, invalidDetail.StatusCode);
        }
        using var operational = await client.GetAsync("/api/v1/garage-administration/garage");
        Assert.Equal(HttpStatusCode.Unauthorized, operational.StatusCode);
        using var create = await client.PostAsync("/api/v1/platform/garages", JsonContent.Create(new { name = "x" }));
        await AssertProblem(create, HttpStatusCode.Unauthorized);
    }

    private sealed class PlatformDirectoryStub : IPlatformGarageDirectory
    {
        public static readonly Guid North = Guid.NewGuid();
        public static readonly Guid South = Guid.NewGuid();
        public Task<PlatformGaragePage> ListAsync(int pageNumber, int pageSize, CancellationToken ct) =>
            Task.FromResult(new PlatformGaragePage([new(North, "NORTH", "North", true), new(South, "SOUTH", "South", false)], pageNumber, pageSize, 2));
        public Task<PlatformGarageDetail?> FindAsync(Guid id, int pageNumber, int pageSize, CancellationToken ct)
        {
            PlatformWorkshopSummary[] workshops = id == North
                ? [new(Guid.NewGuid(), "NORTH-WORKSHOP", "North workshop"), new(Guid.NewGuid(), "NORTH-WORKSHOP-2", "North workshop 2")]
                : [new(Guid.NewGuid(), "SOUTH-WORKSHOP", "South workshop")];
            return Task.FromResult<PlatformGarageDetail?>(id != North && id != South ? null :
                new(id, id == North ? "NORTH" : "SOUTH", id == North ? "North" : "South", id == North,
                    new(workshops.Skip((pageNumber - 1) * pageSize).Take(pageSize).ToArray(), pageNumber, pageSize, workshops.Length)));
        }
    }

    // This handler and the policy override below exist only in the test assembly.
    private sealed class SyntheticPlatformHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (Request.Headers["X-Test-Platform"] != "assigned") return Task.FromResult(AuthenticateResult.NoResult());
            var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "synthetic-platform-operator"),
                new Claim("platform.garages.read", "true"), new Claim(ClaimTypes.Role, "super-admin")], Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
        }
    }

    private sealed class Host : WebApplicationFactory<Program>
    {
        private readonly string environment;
        private readonly bool enabled;
        private readonly int sourceLimit;
        private readonly int globalLimit;
        private readonly string database;
        private readonly bool operational;
        private readonly IServiceHistoryReader? history;
        private readonly bool garageDirectory;
        private readonly bool syntheticPlatform;
        private readonly bool forgedPlatform;
        private readonly bool tenantIsolationRerun;
        private readonly string root = Directory.CreateTempSubdirectory("autocare360-auth-tests-").FullName;
        public string Password { get; } = Guid.NewGuid().ToString("N");
        public string Blocked { get; } = Guid.NewGuid().ToString("N");
        public object ValidLogin => new { tenantCode = Tenant, userLogin = Login, password = Password };
        public TestClock Clock { get; } = new();
        public CapturingLogger Logs { get; } = new();
        public TestStorage Data { get; }

        public Host(string environment = "Test", bool enabled = true, int sourceLimit = 1000, int globalLimit = 1000, string? database = null, bool operational = false, string role = "service-advisor", IServiceHistoryReader? history = null, bool garageDirectory = false, bool syntheticPlatform = false, bool forgedPlatform = false, bool tenantIsolationRerun = false)
        {
            this.environment = environment;
            this.enabled = enabled;
            this.sourceLimit = sourceLimit;
            this.globalLimit = globalLimit;
            this.operational = operational;
            this.database = database ?? (operational ? "AutoCare360_AC004D_Integration" : "AutoCare360_AC004C_Integration");
            Data = new TestStorage(Clock, Password, role);
            this.history = history;
            this.garageDirectory = garageDirectory;
            this.syntheticPlatform = syntheticPlatform;
            this.forgedPlatform = forgedPlatform;
            this.tenantIsolationRerun = tenantIsolationRerun;
            File.WriteAllText(Path.Combine(root, "blocklist.txt"), Blocked);
        }

        public Browser Browser(bool secure = true) => new(CreateDefaultClient(
            new Uri(secure ? "https://localhost" : "http://localhost")));

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(environment);
            foreach (var (key, value) in new Dictionary<string, string?>
            {
                ["LocalDevelopment:Enabled"] = "false",
                ["AuthenticationTesting:Enabled"] = enabled.ToString(),
                ["AuthenticationTesting:EnableOperations"] = operational.ToString(),
                ["AuthenticationTesting:TenantIsolationRerun"] = tenantIsolationRerun.ToString(),
                ["AuthenticationTesting:KeyDirectory"] = root,
                ["AuthenticationTesting:PasswordBlocklist"] = Path.Combine(root, "blocklist.txt"),
                ["AuthenticationTesting:RequestsPerSourcePerMinute"] = sourceLimit.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["AuthenticationTesting:RequestsGloballyPerMinute"] = globalLimit.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["ConnectionStrings:AuthenticationTesting"] = $@"Server=localhost\SQLEXPRESS;Database={database};Integrated Security=true"
            }) builder.UseSetting(key, value);
            builder.ConfigureTestServices(services =>
            {
                services.AddLogging(logging => logging.AddProvider(Logs));
                services.AddSingleton<IStartupFilter, LoopbackAddresses>();
                services.AddSingleton<TimeProvider>(Clock);
                services.AddSingleton<IAccountStore>(Data);
                services.AddSingleton<IEmployeeSessionStore>(Data);
                services.AddSingleton<IAccountPasswords>(Data);
                if (history is not null) services.AddSingleton(history);
                if (garageDirectory) services.AddScoped<IGarageAdministrationReader>(sp =>
                    new DirectoryStub(sp.GetRequiredService<AutoCare360.Application.Tenancy.ICurrentTenant>()));
                if (syntheticPlatform)
                {
                    services.AddSingleton<IPlatformGarageDirectory, PlatformDirectoryStub>();
                    services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, SyntheticPlatformHandler>("SyntheticPlatform", _ => { });
                    services.PostConfigure<AuthorizationOptions>(options => options.AddPolicy("platform.garages.read", policy =>
                        policy.AddAuthenticationSchemes("SyntheticPlatform").RequireAuthenticatedUser()));
                }
                if (forgedPlatform)
                    services.PostConfigure<AuthenticationOptions>(options =>
                        options.Schemes.Single(s => s.Name == "EmployeeSession").HandlerType = typeof(SyntheticPlatformHandler));
            });
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing && Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private sealed class LoopbackAddresses : IStartupFilter
    {
        public Action<Microsoft.AspNetCore.Builder.IApplicationBuilder> Configure(
            Action<Microsoft.AspNetCore.Builder.IApplicationBuilder> next) => app =>
        {
            app.Use(nextMiddleware => context =>
            {
                context.Connection.RemoteIpAddress = IPAddress.Loopback;
                context.Connection.LocalIpAddress = IPAddress.Loopback;
                return nextMiddleware(context);
            });
            next(app);
        };
    }

    private sealed class Browser(HttpClient client) : IDisposable
    {
        private readonly Dictionary<string, string> cookies = new(StringComparer.Ordinal);
        public string this[string key] { get => cookies.GetValueOrDefault(key, ""); set => cookies[key] = value; }

        public Task<HttpResponseMessage> GetAsync(string path) => GetRawAsync(Prefix + path);
        public Task<HttpResponseMessage> GetRawAsync(string path) => SendAsync(new(HttpMethod.Get, path));

        public async Task BootstrapAsync()
        {
            using var response = await GetAsync("csrf");
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }

        public async Task LoginAsync(Host host)
        {
            await BootstrapAsync();
            using var response = await PostAsync("login", host.ValidLogin);
            Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        }

        public Task<HttpResponseMessage> PostAsync(string path, object? body = null, string? token = null, string? origin = null) =>
            PostRawAsync(Prefix + path, body, token, origin);

        public Task<HttpResponseMessage> PostRawAsync(string path, object? body, string? token, string? origin = null, HttpMethod? method = null)
        {
            var request = new HttpRequestMessage(method ?? HttpMethod.Post, path);
            if (body is not null) request.Content = JsonContent.Create(body);
            var xsrf = token ?? this[RequestCookie];
            if (xsrf.Length > 0) request.Headers.Add("X-XSRF-TOKEN", xsrf);
            if (origin is not null) request.Headers.Add("Origin", origin);
            return SendAsync(request);
        }

        private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request)
        {
            using (request)
            {
                request.Headers.TryAddWithoutValidation("Cookie", string.Join("; ",
                    cookies.Where(pair => pair.Value.Length > 0).Select(pair => pair.Key + "=" + pair.Value)));
                var response = await client.SendAsync(request);
                if (response.Headers.TryGetValues("Set-Cookie", out var headers))
                {
                    foreach (var header in headers)
                    {
                        var cookie = header.Split(';', 2)[0].Split('=', 2);
                        cookies[cookie[0]] = cookie[1];
                    }
                }
                return response;
            }
        }

        public void Dispose() => client.Dispose();
    }

    private sealed class CapturingLogger : ILoggerProvider, ILogger
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Messages { get; } = new();
        public ILogger CreateLogger(string categoryName) => this;
        public bool IsEnabled(LogLevel logLevel) => true;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public void Dispose() { }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Messages.Enqueue(formatter(state, exception));
            if (exception is not null) Messages.Enqueue(exception.ToString());
        }
    }

    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan elapsed) => now += elapsed;
    }

    private sealed class TestStorage : IAccountStore, IEmployeeSessionStore, IAccountPasswords
    {
        private readonly TestClock clock;
        private readonly string role;
        private readonly SemaphoreSlim transaction = new(1);
        private readonly object sessionsLock = new();
        private readonly Dictionary<string, EmployeeSession> sessions = new(StringComparer.Ordinal);
        private readonly Tenant tenant = new(AuthenticationHttpTests.Tenant, "Synthetic Workshop");
        private bool tenantEnabled = true;
        public UserAccount Employee { get; private set; }
        public bool Unavailable { get; set; }
        public Action? BeforeCreate { get; set; }
        public EmployeeSession? LastSession { get; private set; }

        public TestStorage(TestClock clock, string password, string role)
        {
            this.clock = clock;
            this.role = role;
            Employee = NewEmployee();
            Employee.Activate(Hash(password));
        }

        public void UsePendingAccount() => Employee = NewEmployee();

        public void ChangeState(string change)
        {
            switch (change)
            {
                case "role": Employee.AssignRole(tenant.Id, RoleCatalog.Administrator); break;
                case "account": Employee.Deactivate(); break;
                case "tenant": tenantEnabled = false; break;
                default: throw new ArgumentOutOfRangeException(nameof(change));
            }
        }

        public Task<CurrentEmployee?> CreateAsync(EmployeeSession session, string? replaces, CancellationToken ct)
        {
            if (Unavailable) throw new AuthenticationUnavailableException();
            BeforeCreate?.Invoke();
            lock (sessionsLock)
            {
                if (!session.IsFor(Employee, tenantEnabled ? tenant : null)) return Task.FromResult<CurrentEmployee?>(null);
                if (replaces is not null && sessions.TryGetValue(replaces, out var old)) old.Revoke(Now);
                sessions.Add(session.Id, session);
                LastSession = session;
                return Task.FromResult<CurrentEmployee?>(Summary());
            }
        }

        public async Task<ActiveEmployeeSession?> RetrieveAsync(string id, TimeSpan idleTimeout, CancellationToken ct)
        {
            if (Unavailable) throw new AuthenticationUnavailableException();
            var hook = Interlocked.Exchange(ref retrieveHook, null);
            if (hook is not null) await hook();
            lock (sessionsLock)
            {
                if (!sessions.TryGetValue(id, out var session) ||
                    !session.IsFor(Employee, tenantEnabled ? tenant : null) || !session.TryRenew(Now, idleTimeout)) return null;
                return new(session.ProtectedTicket, session.SecurityVersion, Summary());
            }
        }

        private Func<Task>? retrieveHook;
        public Func<Task>? RetrievalHook { set => retrieveHook = value; }

        public Task RevokeAsync(string id, CancellationToken ct)
        {
            if (Unavailable) throw new AuthenticationUnavailableException();
            lock (sessionsLock)
            {
                if (sessions.TryGetValue(id, out var session)) session.Revoke(Now);
            }
            return Task.CompletedTask;
        }

        private DateTime Now => clock.GetUtcNow().UtcDateTime;
        private UserAccount NewEmployee()
        {
            var employee = new UserAccount(tenant.Id, Login, "Synthetic Employee");
            employee.AssignRole(tenant.Id, role);
            return employee;
        }

        private CurrentEmployee Summary()
        {
            var roles = Employee.Roles.Select(role => role.RoleCode).ToArray();
            return new(Employee.Id, Employee.DisplayName, tenant.Id, tenant.Code, roles, RoleCatalog.PermissionsFor(roles));
        }

        public async Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken ct)
        {
            await transaction.WaitAsync(ct);
            try { return await work(ct); }
            finally { transaction.Release(); }
        }

        public Task<Tenant?> FindTenantAsync(string code, CancellationToken ct) =>
            Task.FromResult<Tenant?>(tenantEnabled && tenant.Code == code ? tenant : null);
        public Task<Tenant?> FindTenantAsync(Guid id, CancellationToken ct) =>
            Task.FromResult<Tenant?>(tenantEnabled && tenant.Id == id ? tenant : null);
        public Task<UserAccount?> FindAccountAsync(Guid tenantId, Guid id, CancellationToken ct) =>
            Task.FromResult<UserAccount?>(tenant.Id == tenantId && Employee.Id == id ? Employee : null);
        public Task<UserAccount?> FindAccountAsync(Guid tenantId, string login, CancellationToken ct) =>
            Task.FromResult<UserAccount?>(tenant.Id == tenantId && Employee.NormalizedLogin == login ? Employee : null);
        public Task LockTenantAsync(Guid tenantId, CancellationToken ct) => Task.CompletedTask;
        public void Add(SecurityAuditEvent audit) { }
        public Task<int> CountActiveAdministratorsAsync(Guid tenantId, CancellationToken ct) => throw new NotSupportedException();
        public Task<AccountChallenge?> FindChallengeAsync(Guid id, CancellationToken ct) => throw new NotSupportedException();
        public void Add(Tenant value, Workshop workshop) => throw new NotSupportedException();
        public void Add(UserAccount account) => throw new NotSupportedException();
        public void Add(AccountChallenge challenge) => throw new NotSupportedException();

        public string Hash(string password) =>
            Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(password)));
        public string Hash(UserAccount account, string password) => Hash(password);
        public PasswordCheck Verify(UserAccount account, string hash, string password) =>
            Hash(password) == hash ? PasswordCheck.Verified : PasswordCheck.Failed;
        public void VerifyDummy(string password) => _ = Hash(password);
    }
}
