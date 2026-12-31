using AutoCare360.Application.Tenancy;
using AutoCare360.Domain.Customers;
using AutoCare360.Domain.Users;
using AutoCare360.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.PlatformDemoValidation;

// Globals are saved separately; each tenant-owned fixture is written only in
// a context carrying that fixture's tenant. The application guard stays active.
internal sealed class SyntheticFixtures
{
    internal Tenant North { get; } = new("PDEMO-NORTH", "Synthetic North");
    internal Tenant South { get; } = new("PDEMO-SOUTH", "Synthetic South");
    internal Customer NorthCustomer { get; }
    internal Customer SouthCustomer { get; }

    internal SyntheticFixtures()
    {
        NorthCustomer = new Customer(North.Id, "Synthetic", "North", "north@example.test", "555-0101");
        SouthCustomer = new Customer(South.Id, "Synthetic", "South", "south@example.test", "555-0102");
    }

    internal async Task SeedAsync(DbContextOptions<AutoCare360DbContext> options,
        Func<AutoCare360DbContext, Task> save, bool tenantsAlreadySeeded = false)
    {
        await using (var globals = new AutoCare360DbContext(options))
        {
            if (!tenantsAlreadySeeded) globals.AddRange(North, South);
            var northWorkshop = new Workshop(North.Id, "NORTH", "Synthetic North Workshop");
            northWorkshop.SetTimeZone("Etc/UTC");
            globals.AddRange(northWorkshop, new Workshop(South.Id, "SOUTH", "Synthetic South Workshop"));
            await save(globals);
        }
        await using (var north = new AutoCare360DbContext(options, new FixtureTenantScope(North.Id)))
        {
            north.Customers.Add(NorthCustomer);
            await save(north);
        }
        await using (var south = new AutoCare360DbContext(options, new FixtureTenantScope(South.Id)))
        {
            south.Customers.Add(SouthCustomer);
            await save(south);
        }
    }
}

internal sealed record FixtureTenantScope(Guid TenantId) : ICurrentTenant;
