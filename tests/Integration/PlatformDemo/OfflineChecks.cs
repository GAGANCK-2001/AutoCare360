using System.Net;
using AutoCare360.Application.Users;
using AutoCare360.Infrastructure.Persistence;
using AutoCare360.Infrastructure.Persistence.Repositories;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.PlatformDemoValidation;

internal static class OfflineChecks
{
    internal static async Task<int> RunAsync()
    {
        var factory = new NoDatabaseFactory();
        var identity = new PlatformIdentityKey("https://localhost:8443/realms/autocare360", "synthetic-offline");
        await using var app = await TestHttp.StartAsync(factory, new PlatformAssignmentStore(factory), identity);
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add("X-Synthetic-Identity", "platform");
        Program.Check((await client.GetAsync("/api/v1/platform/garages")).StatusCode == HttpStatusCode.Forbidden, "store unavailable denies");
        Program.Check(factory.Attempts > 0, "store was actually consulted");
        client.DefaultRequestHeaders.Remove("X-Synthetic-Identity");
        client.DefaultRequestHeaders.Add("X-Synthetic-Identity", "employee");
        Program.Check((await client.GetAsync("/fixture/employee")).StatusCode == HttpStatusCode.NoContent, "synthetic employee authenticated");
        Program.Check((await client.GetAsync("/api/v1/platform/garages")).StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden, "employee denial");
        Console.WriteLine("OFFLINE_STORE_UNAVAILABLE_DENIAL=PASS");
        Console.WriteLine("OFFLINE_AUTHENTICATED_EMPLOYEE_DENIAL=PASS");
        Console.WriteLine("DATABASE_CONNECTIONS=0");
        return 0;
    }

    private sealed class NoDatabaseFactory : IDbContextFactory<AutoCare360DbContext>
    {
        internal int Attempts { get; private set; }
        public AutoCare360DbContext CreateDbContext() { Attempts++; throw new InvalidOperationException("Synthetic database unavailable."); }
        public Task<AutoCare360DbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        { Attempts++; throw new InvalidOperationException("Synthetic database unavailable."); }
    }
}
