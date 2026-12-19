using AutoCare360.Domain.Vehicles;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class VehicleTests
{
    [Fact]
    public void Constructor_NormalizesDetails()
    {
        var owner = Guid.NewGuid();
        var vehicle = new Vehicle(TestTenant.Id, owner, " ka01ab1234 ", " Toyota ", " Corolla ", 2022);

        Assert.Equal("KA01AB1234", vehicle.RegistrationNumber);
        Assert.Equal("Toyota", vehicle.Make);
        Assert.Equal("Corolla", vehicle.Model);
        Assert.Equal(owner, vehicle.CustomerId);
        Assert.Null(vehicle.UpdatedAtUtc);
    }

    [Fact]
    public void Constructor_ReportsAllInvalidFields()
    {
        var exception = Assert.Throws<VehicleValidationException>(() =>
            new Vehicle(TestTenant.Id, Guid.Empty, " ", new string('a', 101), null, DateTime.UtcNow.Year + 2));

        Assert.Equal(new[] { "customerId", "make", "model", "registrationNumber", "year" },
            exception.Errors.Keys.Order());
    }

    [Theory]
    [InlineData(21, 1, 1, "registrationNumber")]
    [InlineData(1, 101, 1, "make")]
    [InlineData(1, 1, 101, "model")]
    public void Constructor_RejectsOverlengthFields(int registration, int make, int model, string field)
    {
        var exception = Assert.Throws<VehicleValidationException>(() =>
            new Vehicle(TestTenant.Id, Guid.NewGuid(), new string('a', registration), new string('b', make), new string('c', model), 1900));
        Assert.Contains(field, exception.Errors.Keys);
    }

    [Fact]
    public void Update_ValidatesBeforeAnyMutationAndPreservesOwner()
    {
        var owner = Guid.NewGuid();
        var vehicle = new Vehicle(TestTenant.Id, owner, "old", "Old make", "Old model", 1900);
        Assert.Throws<VehicleValidationException>(() => vehicle.UpdateDetails("new", "New make", " ", 1899));
        Assert.Equal(("OLD", "Old make", "Old model", 1900, owner, (DateTime?)null),
            (vehicle.RegistrationNumber, vehicle.Make, vehicle.Model, vehicle.Year, vehicle.CustomerId, vehicle.UpdatedAtUtc));

        var latest = DateTime.UtcNow.Year + 1;
        vehicle.UpdateDetails(" new ", " New make ", " New model ", latest);
        Assert.Equal(("NEW", "New make", "New model", latest, owner),
            (vehicle.RegistrationNumber, vehicle.Make, vehicle.Model, vehicle.Year, vehicle.CustomerId));
        Assert.True(vehicle.UpdatedAtUtc >= vehicle.CreatedAtUtc);
    }
}
