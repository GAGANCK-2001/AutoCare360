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
        var service = new CustomerService(repository, TestTenant.Instance);

        await Assert.ThrowsAsync<CustomerValidationException>(() =>
            service.CreateAsync("Asha", "Test", "not-an-email", "555-0100"));

        Assert.Equal(0, repository.AddCalls);
        Assert.Equal(0, repository.SaveCalls);
    }

    [Fact]
    public async Task UpdateRejectsInvalidInputWithoutChangingOrSavingCustomer()
    {
        var customer = new Customer(TestTenant.Id, "Asha", "Test", "asha@example.test", "555-0100");
        var repository = new RecordingRepository(customer);
        var service = new CustomerService(repository, TestTenant.Instance);

        await Assert.ThrowsAsync<CustomerValidationException>(() =>
            service.UpdateAsync(customer.Id, "Changed", new string('x', 101), customer.Email, customer.PhoneNumber));

        Assert.Equal("Asha", customer.FirstName);
        Assert.Null(customer.UpdatedAtUtc);
        Assert.Equal(0, repository.SaveCalls);
    }

    [Fact]
    public async Task MissingCustomerRaisesTypedErrorForReadAndUpdate()
    {
        var service = new CustomerService(new RecordingRepository(), TestTenant.Instance);
        var id = Guid.NewGuid();

        await Assert.ThrowsAsync<CustomerNotFoundException>(() => service.GetByIdAsync(id));
        await Assert.ThrowsAsync<CustomerNotFoundException>(() =>
            service.UpdateAsync(id, "Asha", "Test", "asha@example.test", "555-0100"));
    }

    [Fact]
    public async Task ListingPassesNormalizedQueryAndCancellationToRepository()
    {
        var item = new CustomerDto(Guid.NewGuid(), "Asha", "Test", "asha@example.test", "555-0100");
        var repository = new RecordingRepository { PageItems = [item], TotalCount = 21 };
        var service = new CustomerService(repository, TestTenant.Instance);
        using var cancellation = new CancellationTokenSource();

        var page = await service.ListAsync(
            new CustomerListQuery(2, 10, " Asha ", " Ash ", " ", " example.test ", " FIRSTNAME ", " ASC "),
            cancellation.Token);

        Assert.Equal(new CustomerListQuery(2, 10, "Asha", "Ash", null, "example.test", "firstname", "asc"),
            repository.ListQuery);
        Assert.Equal(cancellation.Token, repository.ListToken);
        Assert.Same(item, Assert.Single(page.Items));
        Assert.Equal(2, page.PageNumber);
        Assert.Equal(10, page.PageSize);
        Assert.Equal(21, page.TotalCount);
        Assert.Equal(3, page.TotalPages);
        Assert.True(page.HasPreviousPage);
        Assert.True(page.HasNextPage);
    }

    [Theory]
    [InlineData(0, 10, "createdAtUtc", "desc", "pageNumber")]
    [InlineData(-1, 10, "createdAtUtc", "desc", "pageNumber")]
    [InlineData(1, 0, "createdAtUtc", "desc", "pageSize")]
    [InlineData(1, 101, "createdAtUtc", "desc", "pageSize")]
    [InlineData(1, 10, "phoneNumber", "desc", "sortBy")]
    [InlineData(1, 10, "", "desc", "sortBy")]
    [InlineData(1, 10, "createdAtUtc", "up", "sortDirection")]
    public async Task ListingRejectsInvalidQueryBeforeRepositoryCall(
        int pageNumber, int pageSize, string sortBy, string sortDirection, string field)
    {
        var repository = new RecordingRepository();
        var service = new CustomerService(repository, TestTenant.Instance);

        var exception = await Assert.ThrowsAsync<CustomerListQueryException>(() =>
            service.ListAsync(new CustomerListQuery(pageNumber, pageSize, SortBy: sortBy, SortDirection: sortDirection)));

        Assert.Contains(field, exception.Errors.Keys);
        Assert.Null(repository.ListQuery);
    }

    [Theory]
    [InlineData(1, 0, 0, false, false)]
    [InlineData(2, 0, 0, false, false)]
    [InlineData(1, 20, 2, false, true)]
    [InlineData(2, 20, 2, true, false)]
    [InlineData(3, 21, 3, true, false)]
    [InlineData(4, 21, 3, true, false)]
    [InlineData(int.MaxValue, int.MaxValue, 214748365, true, false)]
    public void PageMetadataHandlesEmptyAndOutOfRangePages(
        int pageNumber, int totalCount, int totalPages, bool previous, bool next)
    {
        var page = new CustomerPage([], pageNumber, 10, totalCount);

        Assert.Equal(totalPages, page.TotalPages);
        Assert.Equal(previous, page.HasPreviousPage);
        Assert.Equal(next, page.HasNextPage);
    }

    [Fact]
    public async Task DeletePassesIdAndCancellationToRepository()
    {
        var repository = new RecordingRepository { DeleteResult = true };
        var service = new CustomerService(repository, TestTenant.Instance);
        var id = Guid.NewGuid();
        using var cancellation = new CancellationTokenSource();

        await service.DeleteAsync(id, cancellation.Token);

        Assert.Equal(id, repository.DeletedId);
        Assert.Equal(cancellation.Token, repository.DeleteToken);
    }

    [Fact]
    public async Task DeleteMissingCustomerRaisesNotFound()
    {
        var service = new CustomerService(new RecordingRepository(), TestTenant.Instance);

        await Assert.ThrowsAsync<CustomerNotFoundException>(() => service.DeleteAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task DeletePreservesRelationshipConflict()
    {
        var conflict = new CustomerDeletionConflictException();
        var service = new CustomerService(new RecordingRepository { DeleteError = conflict }, TestTenant.Instance);

        var error = await Assert.ThrowsAsync<CustomerDeletionConflictException>(() =>
            service.DeleteAsync(Guid.NewGuid()));

        Assert.Same(conflict, error);
    }

    [Fact]
    public async Task DeletePreservesUnexpectedFailure()
    {
        var failure = new InvalidOperationException();
        var service = new CustomerService(new RecordingRepository { DeleteError = failure }, TestTenant.Instance);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.DeleteAsync(Guid.NewGuid()));

        Assert.Same(failure, error);
    }

    private sealed class RecordingRepository(Customer? customer = null) : ICustomerRepository
    {
        public int AddCalls { get; private set; }
        public int SaveCalls { get; private set; }

        public CustomerListQuery? ListQuery { get; private set; }
        public CancellationToken ListToken { get; private set; }
        public IReadOnlyList<CustomerDto> PageItems { get; init; } = [];
        public int TotalCount { get; init; }

        public Task<(IReadOnlyList<CustomerDto> Items, int TotalCount)> ListAsync(
            CustomerListQuery query, CancellationToken cancellationToken = default)
        {
            ListQuery = query;
            ListToken = cancellationToken;
            return Task.FromResult((PageItems, TotalCount));
        }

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

        public bool DeleteResult { get; init; }
        public Exception? DeleteError { get; init; }
        public Guid? DeletedId { get; private set; }
        public CancellationToken DeleteToken { get; private set; }

        public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
        {
            DeletedId = id;
            DeleteToken = cancellationToken;
            return DeleteError is { } error ? Task.FromException<bool>(error) : Task.FromResult(DeleteResult);
        }
    }
}
