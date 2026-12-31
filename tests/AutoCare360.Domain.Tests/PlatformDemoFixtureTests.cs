using System.Data.Common;
using AutoCare360.Application.Tenancy;
using AutoCare360.Domain.Customers;
using AutoCare360.Infrastructure.Persistence;
using AutoCare360.PlatformDemoValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class PlatformDemoFixtureTests
{
    [Fact]
    public async Task ActualFixtureBatchesPassTenantGuardBeforeAnyConnectionCanOpen()
    {
        var blocker = new BlockOpening();
        var options = new DbContextOptionsBuilder<AutoCare360DbContext>()
            .UseSqlServer("Server=localhost;Database=NeverConnect;Integrated Security=true;Encrypt=true")
            .AddInterceptors(blocker).Options;
        var fixtures = new SyntheticFixtures();
        var batches = new List<Guid?>();

        await fixtures.SeedAsync(options, async db =>
        {
            var customers = db.ChangeTracker.Entries<Customer>().ToArray();
            batches.Add(customers.Length == 0 ? null : Assert.Single(customers).Entity.TenantId);
            await Assert.ThrowsAsync<StoppedBeforeOpen>(() => db.SaveChangesAsync());
        });

        Assert.Equal(new Guid?[] { null, fixtures.North.Id, fixtures.South.Id }, batches);
        Assert.Equal(3, blocker.Attempts);

        await using var wrongScope = new AutoCare360DbContext(options, new FixtureTenantScope(fixtures.North.Id));
        wrongScope.Customers.Add(new Customer(fixtures.South.Id, "Synthetic", "Other", "other@example.test", "555-0103"));
        await Assert.ThrowsAsync<TenantContextUnavailableException>(() => wrongScope.SaveChangesAsync());
        Assert.Equal(3, blocker.Attempts);
    }

    private sealed class StoppedBeforeOpen : Exception;
    private sealed class BlockOpening : DbConnectionInterceptor
    {
        internal int Attempts { get; private set; }
        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection, ConnectionEventData eventData,
            InterceptionResult result, CancellationToken cancellationToken = default)
        {
            Attempts++;
            throw new StoppedBeforeOpen();
        }
    }
}
