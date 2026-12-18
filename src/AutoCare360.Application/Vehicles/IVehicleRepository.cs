using AutoCare360.Domain.Vehicles;

namespace AutoCare360.Application.Vehicles;

public interface IVehicleRepository
{
    Task<string?> GetCustomerNameAsync(Guid customerId, CancellationToken cancellationToken);
    Task<VehicleDto?> GetByIdAsync(Guid id, CancellationToken cancellationToken);
    Task<(Vehicle Entity, string CustomerName)?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken);
    Task<(IReadOnlyList<VehicleDto> Items, int TotalCount)> ListAsync(VehicleListQuery query, CancellationToken cancellationToken);
    Task AddAsync(Vehicle vehicle, CancellationToken cancellationToken);
    Task SaveChangesAsync(Vehicle vehicle, CancellationToken cancellationToken);
    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken);
}
