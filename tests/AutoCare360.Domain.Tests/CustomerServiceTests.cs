using AutoCare360.Application.Customers;
using AutoCare360.Domain.Customers;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class CustomerServiceTests
{
    [Fact]
    public async Task CreateRejectsInvalidEmailBeforeAddingOrSaving()
    {
        var repository = new RecordingRepository();
        var service = new CustomerService(repository);

        await Assert.ThrowsAsync<CustomerValidationException>(() =>
            service.CreateAsync("Asha", "Test", "not-an-email", "555-0100"));

        Assert.Equal(0, repository.AddCalls);
        Assert.Equal(0, repository.SaveCalls);
    }

    [Fact]
    public async Task UpdateRejectsInvalidInputWithoutChangingOrSavingCustomer()
    {
        var customer = new Customer("Asha", "Test", "asha@example.test", "555-0100");
        var repository = new RecordingRepository(customer);
        var service = new CustomerService(repository);

        await Assert.ThrowsAsync<CustomerValidationException>(() =>
            service.UpdateAsync(customer.Id, "Changed", new string('x', 101), customer.Email, customer.PhoneNumber));

        Assert.Equal("Asha", customer.FirstName);
        Assert.Null(customer.UpdatedAtUtc);
        Assert.Equal(0, repository.SaveCalls);
    }

    [Fact]
    public async Task MissingCustomerRaisesTypedErrorForReadAndUpdate()
    {
        var service = new CustomerService(new RecordingRepository());
        var id = Guid.NewGuid();

        await Assert.ThrowsAsync<CustomerNotFoundException>(() => service.GetByIdAsync(id));
        await Assert.ThrowsAsync<CustomerNotFoundException>(() =>
            service.UpdateAsync(id, "Asha", "Test", "asha@example.test", "555-0100"));
    }

    private sealed class RecordingRepository(Customer? customer = null) : ICustomerRepository
    {
        public int AddCalls { get; private set; }
        public int SaveCalls { get; private set; }

        public Task AddAsync(Customer customer, CancellationToken cancellationToken = default)
        {
            AddCalls++;
            return Task.CompletedTask;
        }

        public Task<Customer?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult(customer?.Id == id ? customer : null);

        public Task<Customer?> GetByIdForUpdateAsync(Guid id, CancellationToken cancellationToken = default) =>
            GetByIdAsync(id, cancellationToken);

        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            SaveCalls++;
            return Task.FromResult(1);
        }

        public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
