using AutoCare360.Domain.Customers;

namespace AutoCare360.Application.Customers;

public sealed class CustomerService : ICustomerService
{
    private readonly ICustomerRepository _customerRepository;

    public CustomerService(ICustomerRepository customerRepository)
    {
        _customerRepository = customerRepository;
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        if (!await _customerRepository.DeleteAsync(id, cancellationToken))
            throw new CustomerNotFoundException();
    }

    public async Task<CustomerPage> ListAsync(
        CustomerListQuery query,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var validated = query.ValidateAndNormalize();
        var (items, totalCount) = await _customerRepository.ListAsync(validated, cancellationToken);
        return new CustomerPage(items, validated.PageNumber, validated.PageSize, totalCount);
    }

    public async Task<CustomerDto> CreateAsync(
        string firstName,
        string lastName,
        string email,
        string phoneNumber,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var customer = new Customer(firstName, lastName, email, phoneNumber);

        await _customerRepository.AddAsync(customer, cancellationToken);
        await _customerRepository.SaveChangesAsync(cancellationToken);

        return new CustomerDto(
            customer.Id,
            customer.FirstName,
            customer.LastName,
            customer.Email,
            customer.PhoneNumber);
    }

    public async Task<CustomerDto> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var customer = await _customerRepository.GetByIdAsync(id, cancellationToken)
            ?? throw new CustomerNotFoundException();

        return new CustomerDto(
            customer.Id,
            customer.FirstName,
            customer.LastName,
            customer.Email,
            customer.PhoneNumber);
    }

    public async Task<CustomerDto> UpdateAsync(
    Guid id,
    string firstName,
    string lastName,
    string email,
    string phoneNumber,
    CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var customer = await _customerRepository.GetByIdForUpdateAsync(id, cancellationToken)
            ?? throw new CustomerNotFoundException();

        customer.UpdateContactDetails(
            firstName,
            lastName,
            email,
            phoneNumber);

        await _customerRepository.SaveChangesAsync(cancellationToken);

        return new CustomerDto(
            customer.Id,
            customer.FirstName,
            customer.LastName,
            customer.Email,
            customer.PhoneNumber);
    }
}
