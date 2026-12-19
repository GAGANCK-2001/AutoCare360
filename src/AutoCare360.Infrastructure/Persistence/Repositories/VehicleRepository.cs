using AutoCare360.Application.Customers;
using AutoCare360.Application.Vehicles;
using AutoCare360.Domain.Vehicles;
using AutoCare360.Infrastructure.Persistence.Configurations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.Infrastructure.Persistence.Repositories;

public sealed class VehicleRepository(AutoCare360DbContext dbContext) : IVehicleRepository
{
    private const string CustomerForeignKey = "FK_Vehicles_Customers_CustomerId";

    private IQueryable<VehicleReadRow> ReadVehicles() =>
        from vehicle in dbContext.Vehicles.AsNoTracking()
        join customer in dbContext.Customers.AsNoTracking() on new { vehicle.TenantId, Id = vehicle.CustomerId } equals new { customer.TenantId, customer.Id }
        select new VehicleReadRow
        {
            Id = vehicle.Id, CustomerId = vehicle.CustomerId, CustomerName = customer.FirstName + " " + customer.LastName,
            RegistrationNumber = vehicle.RegistrationNumber, Make = vehicle.Make, Model = vehicle.Model,
            Year = vehicle.Year, CreatedAtUtc = vehicle.CreatedAtUtc, UpdatedAtUtc = vehicle.UpdatedAtUtc
        };

    private static IQueryable<VehicleDto> Project(IQueryable<VehicleReadRow> vehicles) =>
        vehicles.Select(vehicle => new VehicleDto(vehicle.Id, vehicle.CustomerId, vehicle.CustomerName,
            vehicle.RegistrationNumber, vehicle.Make, vehicle.Model, vehicle.Year, vehicle.CreatedAtUtc, vehicle.UpdatedAtUtc));

    private sealed class VehicleReadRow
    {
        public Guid Id { get; init; }
        public Guid CustomerId { get; init; }
        public required string CustomerName { get; init; }
        public required string RegistrationNumber { get; init; }
        public required string Make { get; init; }
        public required string Model { get; init; }
        public int Year { get; init; }
        public DateTime CreatedAtUtc { get; init; }
        public DateTime? UpdatedAtUtc { get; init; }
    }

    public Task<string?> GetCustomerNameAsync(Guid customerId, CancellationToken cancellationToken) =>
        dbContext.Customers.AsNoTracking().Where(customer => customer.Id == customerId)
            .Select(customer => customer.FirstName + " " + customer.LastName)
            .SingleOrDefaultAsync(cancellationToken);

    public Task<VehicleDto?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        Project(ReadVehicles().Where(vehicle => vehicle.Id == id)).SingleOrDefaultAsync(cancellationToken);

    public async Task<(Vehicle Entity, string CustomerName)?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken)
    {
        var row = await (from vehicle in dbContext.Vehicles
                         join customer in dbContext.Customers on new { vehicle.TenantId, Id = vehicle.CustomerId } equals new { customer.TenantId, customer.Id }
                         where vehicle.Id == id
                         select new { Entity = vehicle, CustomerName = customer.FirstName + " " + customer.LastName })
            .SingleOrDefaultAsync(cancellationToken);
        return row is null ? null : (row.Entity, row.CustomerName);
    }

    public async Task<(IReadOnlyList<VehicleDto> Items, int TotalCount)> ListAsync(
        VehicleListQuery query, CancellationToken cancellationToken)
    {
        var vehicles = ReadVehicles();
        if (query.Search is { } search)
        {
            var registrationSearch = search.ToUpperInvariant();
            vehicles = vehicles.Where(vehicle => vehicle.RegistrationNumber.Contains(registrationSearch) ||
                vehicle.Make.Contains(search) || vehicle.Model.Contains(search) || vehicle.CustomerName.Contains(search));
        }

        if (query.CustomerId is { } customerId)
            vehicles = vehicles.Where(vehicle => vehicle.CustomerId == customerId);
        if (query.Make is { } make)
            vehicles = vehicles.Where(vehicle => vehicle.Make.Contains(make));
        if (query.Model is { } model)
            vehicles = vehicles.Where(vehicle => vehicle.Model.Contains(model));
        if (query.Year is { } year)
            vehicles = vehicles.Where(vehicle => vehicle.Year == year);

        var count = await vehicles.CountAsync(cancellationToken);
        var offset = ((long)query.PageNumber - 1) * query.PageSize;
        if (offset >= count)
            return ([], count);

        var descending = query.SortDirection == "desc";
        var sorted = query.SortBy switch
        {
            "registrationnumber" => descending ? vehicles.OrderByDescending(vehicle => vehicle.RegistrationNumber) : vehicles.OrderBy(vehicle => vehicle.RegistrationNumber),
            "make" => descending ? vehicles.OrderByDescending(vehicle => vehicle.Make) : vehicles.OrderBy(vehicle => vehicle.Make),
            "model" => descending ? vehicles.OrderByDescending(vehicle => vehicle.Model) : vehicles.OrderBy(vehicle => vehicle.Model),
            "year" => descending ? vehicles.OrderByDescending(vehicle => vehicle.Year) : vehicles.OrderBy(vehicle => vehicle.Year),
            "createdatutc" => descending ? vehicles.OrderByDescending(vehicle => vehicle.CreatedAtUtc) : vehicles.OrderBy(vehicle => vehicle.CreatedAtUtc),
            _ => throw new InvalidOperationException("Vehicle list sort field was not validated.")
        };

        var items = await Project(sorted.ThenBy(vehicle => vehicle.Id).Skip((int)offset).Take(query.PageSize))
            .ToListAsync(cancellationToken);
        return (items, count);
    }

    public async Task AddAsync(Vehicle vehicle, CancellationToken cancellationToken) =>
        await dbContext.Vehicles.AddAsync(vehicle, cancellationToken);

    public async Task SaveChangesAsync(Vehicle vehicle, CancellationToken cancellationToken)
    {
        var inserting = dbContext.Entry(vehicle).State == EntityState.Added;
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException exception) when (AffectsOnly(exception, vehicle))
        {
            throw new VehicleNotFoundException();
        }
        catch (DbUpdateException exception) when (AffectsOnly(exception, vehicle) &&
            exception.InnerException is SqlException sql &&
            sql.Errors.Cast<SqlError>().Any(error => error.Number is 2601 or 2627 &&
                error.Message.Contains($"'{VehicleConfiguration.RegistrationIndexName}'", StringComparison.Ordinal)))
        {
            throw new VehicleRegistrationConflictException();
        }
        catch (DbUpdateException exception) when (inserting && AffectsOnly(exception, vehicle) &&
            exception.InnerException is SqlException sql &&
            sql.Errors.Cast<SqlError>().Any(error => error.Number == 547 &&
                (error.Message.Contains($"\"{CustomerForeignKey}\"", StringComparison.Ordinal) ||
                 error.Message.Contains($"\"{VehicleConfiguration.TenantCustomerForeignKey}\"", StringComparison.Ordinal))))
        {
            // The customer may be deleted after the service reads their name.
            throw new CustomerNotFoundException();
        }
    }

    private static bool AffectsOnly(DbUpdateException exception, Vehicle vehicle) =>
        exception.Entries.Count == 1 && ReferenceEquals(exception.Entries[0].Entity, vehicle);

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        try { return await dbContext.Vehicles.Where(vehicle => vehicle.Id == id).ExecuteDeleteAsync(cancellationToken) > 0; }
        catch (SqlException exception) when (exception.Errors.Cast<SqlError>().Any(error =>
            error.Number == 547 && error.Message.Contains("\"FK_ServiceRequests_Vehicles_TenantId_CustomerId_VehicleId\"", StringComparison.Ordinal)))
        { throw new AutoCare360.Application.ServiceRequests.ServiceRequestConflictException("Vehicle is referenced by a service request."); }
    }
}
