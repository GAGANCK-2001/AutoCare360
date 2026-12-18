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

    public async Task<bool> DeleteAsync(
    Guid id,
    CancellationToken cancellationToken = default)
    {
        var customer = await _dbContext.Customers
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

        if (customer is null)
            return false;

        _dbContext.Customers.Remove(customer);

        await _dbContext.SaveChangesAsync(cancellationToken);

        return true;
    }
}
