using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Data.SqlClient;
using AutoCare360.Api.Security;
using AutoCare360.Application.Users;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class LocalDevelopmentHostTests
{
    [Fact]
    public void LiveConnectionMustMatchExactServerAndDatabase()
    {
        using var target = new SqlConnection(@"Server=localhost\SQLEXPRESS;Database=AutoCare360;Integrated Security=true");
        LocalDevelopmentDatabase.Verify(target, "MSI|SQLEXPRESS|AutoCare360", "MSI");
        Assert.Throws<AuthenticationUnavailableException>(() => LocalDevelopmentDatabase.Verify(target, "OTHER|SQLEXPRESS|AutoCare360", "MSI"));
        Assert.Throws<AuthenticationUnavailableException>(() => LocalDevelopmentDatabase.Verify(target, "MSI|OTHER|AutoCare360", "MSI"));
        Assert.Throws<AuthenticationUnavailableException>(() => LocalDevelopmentDatabase.Verify(target, "MSI|SQLEXPRESS|Other", "MSI"));
        Assert.Throws<AuthenticationUnavailableException>(() => LocalDevelopmentDatabase.Verify(target, "MSI|SQLEXPRESS|AutoCare360", "OTHER"));
    }

    [Theory]
    [InlineData("Production", @"Server=localhost\SQLEXPRESS;Database=AutoCare360;Integrated Security=true")]
    [InlineData("Development", @"Server=remote\SQLEXPRESS;Database=AutoCare360;Integrated Security=true")]
    [InlineData("Development", @"Server=localhost\SQLEXPRESS;Database=Other;Integrated Security=true")]
    [InlineData("Development", @"Server=localhost\SQLEXPRESS;Database=AutoCare360;User ID=test;Password=test")]
    public void RefusesProductionOrUnexpectedDatabase(string environment, string connection)
    {
        using var host = new LocalHost(environment, connection);
        Assert.ThrowsAny<Exception>(() => host.CreateClient());
    }

    [Fact]
    public async Task ValidConfigurationRejectsNonLoopbackAndRequiresSession()
    {
        using var host = new LocalHost("Development", @"Server=localhost\SQLEXPRESS;Database=AutoCare360;Integrated Security=true");
        using var client = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://example.test") });
        using var response = await client.GetAsync("/api/v1/customers");
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task LoopbackHostDoesNotGrantAnonymousAccessToTenantData()
    {
        using var host = new LocalHost("Development", @"Server=localhost\SQLEXPRESS;Database=AutoCare360;Integrated Security=true");
        using var client = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        using var response = await client.GetAsync("/api/v1/customers");
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task LocalModeRejectsNonLoopbackPeer()
    {
        using var host = new LocalHost("Development", @"Server=localhost\SQLEXPRESS;Database=AutoCare360;Integrated Security=true", remote: true);
        using var client = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        using var response = await client.GetAsync("/api/v1/customers");
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, response.StatusCode);
    }

    private sealed class LocalHost(string environment, string connection, bool remote = false) : WebApplicationFactory<Program>
    {
        private readonly string root = Directory.CreateTempSubdirectory("autocare-local-tests-").FullName;

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            File.WriteAllText(Path.Combine(root, "blocklist.txt"), "synthetic-blocked-password");
            builder.UseEnvironment(environment);
            builder.UseSetting("LocalDevelopment:Enabled", "true");
            builder.UseSetting("ConnectionStrings:AutoCare360", connection);
            builder.UseSetting("AuthenticationTesting:KeyDirectory", root);
            builder.UseSetting("AuthenticationTesting:PasswordBlocklist", Path.Combine(root, "blocklist.txt"));
            builder.ConfigureServices(services => services.AddSingleton<IStartupFilter>(new LoopbackAddresses(remote)));
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing && Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private sealed class LoopbackAddresses(bool remote) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(middleware => context =>
            {
                context.Connection.RemoteIpAddress = remote ? System.Net.IPAddress.Parse("192.0.2.1") : System.Net.IPAddress.Loopback;
                context.Connection.LocalIpAddress = System.Net.IPAddress.Loopback;
                return middleware(context);
            });
            next(app);
        };
    }
}
