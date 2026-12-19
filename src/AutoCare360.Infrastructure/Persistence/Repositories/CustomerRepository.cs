using AutoCare360.Application.Customers;
using AutoCare360.Domain.Customers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using AutoCare360.Infrastructure.Persistence.Configurations;

namespace AutoCare360.Infrastructure.Persistence.Repositories;

public sealed class CustomerRepository : ICustomerRepository
{
    private readonly AutoCare360DbContext _dbContext;

    public CustomerRepository(AutoCare360DbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<(IReadOnlyList<CustomerDto> Items, int TotalCount)> ListAsync(
        CustomerListQuery query,
        CancellationToken cancellationToken = default)
    {
        var customers = _dbContext.Customers.AsNoTracking();

        if (query.Search is { } search)
        {
            customers = customers.Where(customer =>
                customer.FirstName.Contains(search) ||
                customer.LastName.Contains(search) ||
                (customer.FirstName + " " + customer.LastName).Contains(search) ||
                customer.Email.Contains(search) ||
                customer.PhoneNumber.Contains(search));
        }

        if (query.FirstName is { } firstName)
            customers = customers.Where(customer => customer.FirstName.Contains(firstName));
        if (query.LastName is { } lastName)
            customers = customers.Where(customer => customer.LastName.Contains(lastName));
        if (query.Email is { } email)
            customers = customers.Where(customer => customer.Email.Contains(email));

        var totalCount = await customers.CountAsync(cancellationToken);
        var offset = ((long)query.PageNumber - 1) * query.PageSize;

        // An offset below the Int32 row count always fits in Skip's Int32 argument.
        if (offset >= totalCount)
            return ([], totalCount);

        var descending = query.SortDirection == "desc";
        var sorted = query.SortBy switch
        {
            "firstname" => descending
                ? customers.OrderByDescending(customer => customer.FirstName)
                : customers.OrderBy(customer => customer.FirstName),
            "lastname" => descending
                ? customers.OrderByDescending(customer => customer.LastName)
                : customers.OrderBy(customer => customer.LastName),
            "email" => descending
                ? customers.OrderByDescending(customer => customer.Email)
                : customers.OrderBy(customer => customer.Email),
            "createdatutc" => descending
                ? customers.OrderByDescending(customer => customer.CreatedAtUtc)
                : customers.OrderBy(customer => customer.CreatedAtUtc),
            _ => throw new InvalidOperationException("Customer list sort field was not validated.")
        };

        var items = await sorted.ThenBy(customer => customer.Id)
            .Skip((int)offset)
            .Take(query.PageSize)
            .Select(customer => new CustomerDto(
                customer.Id, customer.FirstName, customer.LastName, customer.Email, customer.PhoneNumber))
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }

    public async Task AddAsync(
        Customer customer,
        CancellationToken cancellationToken = default)
    {
        await _dbContext.Customers.AddAsync(customer, cancellationToken);
    }

    public Task<Customer?> GetByIdForUpdateAsync(
    Guid id,
    CancellationToken cancellationToken = default)
    {
        return _dbContext.Customers
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
    }

    public Task<Customer?> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        return _dbContext.Customers
            .AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
    }

    public async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await _dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException exception) when (
            exception.Entries.Count == 1 && exception.Entries[0].Entity is Customer)
        {
            throw new CustomerNotFoundException();
        }
        catch (DbUpdateException exception) when (IsDuplicateCustomerEmail(exception))
        {
            throw new CustomerEmailConflictException();
        }
    }

    private static bool IsDuplicateCustomerEmail(DbUpdateException exception) =>
        exception.Entries.Any(entry => entry.Entity is Customer) &&
        exception.InnerException is SqlException sql &&
        sql.Errors.Cast<SqlError>().Any(error =>
            error.Number is 2601 or 2627 &&
            error.Message.Contains($"'{CustomerConfiguration.EmailIndexName}'", StringComparison.Ordinal));

    private static bool errorIsServiceRequest(SqlException exception) =>
        exception.Errors.Cast<SqlError>().Any(error => error.Number == 547 &&
            error.Message.Contains("\"FK_ServiceRequests_Customers_TenantId_CustomerId\"", StringComparison.Ordinal));
    private const string CustomerVehicleForeignKey = "FK_Vehicles_Customers_CustomerId";

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        try
        {
            // A single DELETE avoids a race between loading and deleting the customer.
            var affected = await _dbContext.Customers
                .Where(customer => customer.Id == id)
                .ExecuteDeleteAsync(cancellationToken);

            return affected > 0;
        }
        catch (SqlException exception) when (exception.Errors.Cast<SqlError>().Any(error =>
            error.Number == 547 &&
            (error.Message.Contains("\"FK_ServiceRequests_Customers_TenantId_CustomerId\"", StringComparison.Ordinal) ||
             error.Message.Contains($"\"{CustomerVehicleForeignKey}\"", StringComparison.Ordinal) ||
             error.Message.Contains($"\"{VehicleConfiguration.TenantCustomerForeignKey}\"", StringComparison.Ordinal))))
        {
            if (errorIsServiceRequest(exception))
                throw new CustomerDeletionConflictException("The customer is referenced by a service request.");
            throw new CustomerDeletionConflictException();
        }
    }
}
