using AutoCare360.Application.Customers;
using AutoCare360.Domain.Vehicles;
using AutoCare360.Application.Tenancy;

namespace AutoCare360.Application.Vehicles;

public sealed class VehicleService(IVehicleRepository repository, ICurrentTenant tenant) : IVehicleService
{
    public async Task<VehicleDto> CreateAsync(Guid customerId, VehicleDetails details, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var vehicle = new Vehicle(tenant.TenantId, customerId, details.RegistrationNumber, details.Make, details.Model, details.Year);
        var customerName = await repository.GetCustomerNameAsync(customerId, cancellationToken)
            ?? throw new CustomerNotFoundException();

        await repository.AddAsync(vehicle, cancellationToken);
        await repository.SaveChangesAsync(vehicle, cancellationToken);
        return ToDto(vehicle, customerName);
    }

    public async Task<VehicleDto> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        await repository.GetByIdAsync(id, cancellationToken) ?? throw new VehicleNotFoundException();

    public async Task<VehiclePage> ListAsync(VehicleListQuery query, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var validated = query.ValidateAndNormalize();
        var (items, totalCount) = await repository.ListAsync(validated, cancellationToken);
        return new VehiclePage(items, validated.PageNumber, validated.PageSize, totalCount);
    }

    public async Task<VehicleDto> UpdateAsync(Guid id, VehicleDetails details, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (vehicle, customerName) = await repository.GetForUpdateAsync(id, cancellationToken)
            ?? throw new VehicleNotFoundException();

        vehicle.UpdateDetails(details.RegistrationNumber, details.Make, details.Model, details.Year);
        await repository.SaveChangesAsync(vehicle, cancellationToken);
        return ToDto(vehicle, customerName);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        if (!await repository.DeleteAsync(id, cancellationToken))
            throw new VehicleNotFoundException();
    }

    private static VehicleDto ToDto(Vehicle vehicle, string customerName) => new(
        vehicle.Id, vehicle.CustomerId, customerName, vehicle.RegistrationNumber, vehicle.Make,
        vehicle.Model, vehicle.Year, vehicle.CreatedAtUtc, vehicle.UpdatedAtUtc);
}
