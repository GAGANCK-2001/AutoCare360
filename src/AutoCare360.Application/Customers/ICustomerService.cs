namespace AutoCare360.Application.Customers;

public interface ICustomerService
{
    Task DeleteAsync(Guid id, CancellationToken cancellationToken = default);

    Task<CustomerPage> ListAsync(CustomerListQuery query, CancellationToken cancellationToken = default);

    Task<CustomerDto> CreateAsync(
        string firstName,
        string lastName,
        string email,
        string phoneNumber,
        CancellationToken cancellationToken = default);

    Task<CustomerDto> UpdateAsync(
    Guid id,
    string firstName,
    string lastName,
    string email,
    string phoneNumber,
    CancellationToken cancellationToken = default);

    Task<CustomerDto> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default);
}
