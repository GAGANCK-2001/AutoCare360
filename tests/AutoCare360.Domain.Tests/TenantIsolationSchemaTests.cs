using AutoCare360.Domain.Users;
using AutoCare360.Infrastructure.Persistence;
using AutoCare360.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class TenantIsolationSchemaTests
{
    [Fact]
    public void HistoricalWorkshopSchemaLacksCurrentTimeZoneColumnUntilLaterMigration()
    {
        using var db = new AutoCare360DbContext(new DbContextOptionsBuilder<AutoCare360DbContext>().UseSqlServer().Options);
        Assert.NotNull(db.Model.FindEntityType(typeof(Workshop))!.FindProperty(nameof(Workshop.TimeZoneId)));

        var baseline = new AddTenantEmployeeFoundation().UpOperations.OfType<CreateTableOperation>()
            .Single(table => table.Name == "Workshops");
        Assert.DoesNotContain(baseline.Columns, column => column.Name == nameof(Workshop.TimeZoneId));
        Assert.Contains(new AddServiceRequestManagement().UpOperations.OfType<AddColumnOperation>(),
            column => column.Table == "Workshops" && column.Name == nameof(Workshop.TimeZoneId));
    }
}
