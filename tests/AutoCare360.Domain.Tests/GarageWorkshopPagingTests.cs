using AutoCare360.Application.Users;
using AutoCare360.Domain.Users;
using AutoCare360.Infrastructure.Persistence;
using AutoCare360.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class GarageWorkshopPagingTests
{
    [Fact]
    public void ScopedPagesExcludeOtherTenantsAndRetainStableOrder()
    {
        var north = Guid.NewGuid();
        var south = Guid.NewGuid();
        Workshop[] rows = [new(north, "NORTH-3", "Three"), new(south, "SOUTH", "Foreign"),
            new(north, "NORTH-1", "One"), new(north, "NORTH-2", "Two")];
        var scoped = GarageAdministrationReader.ScopedWorkshops(rows.AsQueryable(), north);
        Assert.Equal(3, scoped.Count());
        Assert.Equal(new[] { "NORTH-1", "NORTH-2" }, GarageAdministrationReader.WorkshopPage(scoped, new(1, 2)).Select(w => w.Code));
        Assert.Equal(new[] { "NORTH-3" }, GarageAdministrationReader.WorkshopPage(scoped, new(2, 2)).Select(w => w.Code));
        Assert.Empty(GarageAdministrationReader.WorkshopPage(scoped, new(3, 2)));
        var other = GarageAdministrationReader.ScopedWorkshops(rows.AsQueryable(), south);
        Assert.Equal("SOUTH", Assert.Single(GarageAdministrationReader.WorkshopPage(other, new(1, 2))).Code);
        var empty = GarageAdministrationReader.ScopedWorkshops(rows.AsQueryable(), Guid.NewGuid());
        Assert.Equal(0, empty.Count());
        Assert.Empty(GarageAdministrationReader.WorkshopPage(empty, new(1, 2)));
    }

    [Fact]
    public void SqlServerQueryAppliesTenantFilterAndPaging()
    {
        using var db = new AutoCare360DbContext(new DbContextOptionsBuilder<AutoCare360DbContext>().UseSqlServer().Options);
        var scoped = GarageAdministrationReader.ScopedWorkshops(db.Set<Workshop>(), Guid.NewGuid());
        var sql = GarageAdministrationReader.WorkshopPage(scoped, new(2, 2)).ToQueryString();
        Assert.Contains("WHERE [w].[TenantId] =", sql);
        Assert.Contains("ORDER BY [w].[Code], [w].[Id]", sql);
        Assert.Contains("OFFSET", sql);
        Assert.Contains("FETCH NEXT", sql);
    }
}
