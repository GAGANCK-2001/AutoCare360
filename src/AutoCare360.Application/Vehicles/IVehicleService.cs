namespace AutoCare360.Application.Vehicles;

public interface IVehicleService
{
    Task<VehicleDto> CreateAsync(Guid customerId, VehicleDetails details, CancellationToken cancellationToken);
    Task<VehicleDto> GetByIdAsync(Guid id, CancellationToken cancellationToken);
    Task<VehiclePage> ListAsync(VehicleListQuery query, CancellationToken cancellationToken);
    Task<VehicleDto> UpdateAsync(Guid id, VehicleDetails details, CancellationToken cancellationToken);
    Task DeleteAsync(Guid id, CancellationToken cancellationToken);
}
