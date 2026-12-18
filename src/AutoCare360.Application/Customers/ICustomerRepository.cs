using AutoCare360.Domain.Customers;

namespace AutoCare360.Application.Customers;

public interface ICustomerRepository
{
    Task<(IReadOnlyList<CustomerDto> Items, int TotalCount)> ListAsync(
        CustomerListQuery query,
        CancellationToken cancellationToken = default);

    Task AddAsync(Customer customer, CancellationToken cancellationToken = default);

    Task<Customer?> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<Customer?> GetByIdForUpdateAsync(
    Guid id,
    CancellationToken cancellationToken = default);

    Task<int> SaveChangesAsync(
    CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(
    Guid id,
    CancellationToken cancellationToken = default);
}
