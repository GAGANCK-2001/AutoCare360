using AutoCare360.Application.Customers;
using AutoCare360.Application.Vehicles;
using AutoCare360.Domain.Vehicles;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class VehicleServiceTests
{
    private static readonly Guid Owner = Guid.NewGuid();
    private static readonly VehicleDetails Details = new(" test-123 ", "Toyota", "Corolla", 2024);
    private readonly Repository _repository = new();

    [Fact]
    public async Task Create_UsesExistingCustomerAndPropagatesCancellation()
    {
        using var cts = new CancellationTokenSource();
        var service = new VehicleService(_repository, TestTenant.Instance);
        _repository.CustomerName = "Ada Test";

        var result = await service.CreateAsync(Owner, Details, cts.Token);

        Assert.Equal((Owner, "Ada Test", "TEST-123"), (result.CustomerId, result.CustomerName, result.RegistrationNumber));
        Assert.Equal(Owner, _repository.CustomerId);
        Assert.Equal(result.Id, _repository.Saved!.Id);
        Assert.Equal(new[] { "owner", "add", "save" }, _repository.Calls.Select(call => call.Step));
        Assert.All(_repository.Calls, call => Assert.Equal(cts.Token, call.Token));
    }

    [Fact]
    public async Task Create_MissingCustomerDoesNotWrite()
    {
        await Assert.ThrowsAsync<CustomerNotFoundException>(() =>
            new VehicleService(_repository, TestTenant.Instance).CreateAsync(Owner, Details, default));
        Assert.Equal("owner", Assert.Single(_repository.Calls).Step);
    }

    [Fact]
    public async Task List_ValidatesNormalizesAndReturnsMetadata()
    {
        using var cts = new CancellationTokenSource();
        var input = new VehicleListQuery(2, 5, " Toyota ", Owner, "  ", " Corolla ", 2024, " Year ", " ASC ");
        var normalized = input with { Search = "Toyota", Make = null, Model = "Corolla", SortBy = "year", SortDirection = "asc" };
        var service = new VehicleService(_repository, TestTenant.Instance);

        var page = await service.ListAsync(input, cts.Token);
        Assert.Equal(normalized, _repository.Query);
        Assert.Equal(("list", cts.Token), Assert.Single(_repository.Calls));
        Assert.Equal((2, 5, 11, 3, true, true),
            (page.PageNumber, page.PageSize, page.TotalCount, page.TotalPages, page.HasPreviousPage, page.HasNextPage));
        var exception = await Assert.ThrowsAsync<VehicleListQueryException>(() =>
            service.ListAsync(new VehicleListQuery(0, 101, CustomerId: Guid.Empty, Year: 1800,
                SortBy: "id", SortDirection: "up"), cts.Token));
        Assert.Equal(6, exception.Errors.Count);
        Assert.Single(_repository.Calls);
    }

    [Fact]
    public async Task Update_PreservesOwnershipAndDoesNotSaveInvalidChanges()
    {
        using var cts = new CancellationTokenSource();
        var vehicle = new Vehicle(TestTenant.Id, Owner, "old", "Old", "Old", 2000);
        _repository.Tracked = vehicle;
        var service = new VehicleService(_repository, TestTenant.Instance);

        await Assert.ThrowsAsync<VehicleValidationException>(() =>
            service.UpdateAsync(vehicle.Id, Details with { Make = " " }, cts.Token));
        Assert.Equal("OLD", vehicle.RegistrationNumber);
        Assert.Null(_repository.Saved);

        var result = await service.UpdateAsync(vehicle.Id, Details, cts.Token);
        Assert.Equal(Owner, result.CustomerId);
        Assert.NotNull(result.UpdatedAtUtc);
        Assert.Same(vehicle, _repository.Saved);
        Assert.Equal(new[] { "update", "update", "save" }, _repository.Calls.Select(call => call.Step));
        Assert.All(_repository.Calls, call => Assert.Equal(cts.Token, call.Token));
    }

    [Fact]
    public async Task MissingReadsUpdatesAndRepeatedDeletesReturnNotFound()
    {
        var id = Guid.NewGuid();
        using var cts = new CancellationTokenSource();
        var service = new VehicleService(_repository, TestTenant.Instance);
        await Assert.ThrowsAsync<VehicleNotFoundException>(() => service.GetByIdAsync(id, cts.Token));
        await Assert.ThrowsAsync<VehicleNotFoundException>(() => service.UpdateAsync(id, Details, cts.Token));
        _repository.StoredId = id;
        await service.DeleteAsync(id, cts.Token);
        await Assert.ThrowsAsync<VehicleNotFoundException>(() => service.DeleteAsync(id, cts.Token));
        Assert.Equal(new[] { "get", "update", "delete", "delete" }, _repository.Calls.Select(call => call.Step));
        Assert.All(_repository.Calls, call => Assert.Equal(cts.Token, call.Token));
    }

    [Fact]
    public async Task AlreadyCancelledCreateDoesNotCallRepository()
    {
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            new VehicleService(_repository, TestTenant.Instance).CreateAsync(Owner, Details, new CancellationToken(true)));
        Assert.Empty(_repository.Calls);
    }

    private sealed class Repository : IVehicleRepository
    {
        public List<(string Step, CancellationToken Token)> Calls { get; } = [];
        public string? CustomerName { get; set; }
        public Guid CustomerId { get; private set; }
        public Vehicle? Tracked { get; set; }
        public Vehicle? Saved { get; private set; }
        public Guid? StoredId { get; set; }
        public VehicleListQuery? Query { get; private set; }

        public Task<string?> GetCustomerNameAsync(Guid customerId, CancellationToken cancellationToken)
        {
            CustomerId = customerId;
            return Record("owner", cancellationToken, CustomerName);
        }

        public Task<VehicleDto?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
            Record<VehicleDto?>("get", cancellationToken, null);

        public Task<(Vehicle Entity, string CustomerName)?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken) =>
            Record<(Vehicle, string)?>("update", cancellationToken, Tracked?.Id == id ? (Tracked, "Ada Test") : null);

        public Task<(IReadOnlyList<VehicleDto> Items, int TotalCount)> ListAsync(VehicleListQuery query, CancellationToken cancellationToken)
        {
            Query = query;
            return Record<(IReadOnlyList<VehicleDto>, int)>("list", cancellationToken, ([], 11));
        }

        public Task AddAsync(Vehicle vehicle, CancellationToken cancellationToken)
        {
            StoredId = vehicle.Id;
            return Record("add", cancellationToken, vehicle);
        }

        public Task SaveChangesAsync(Vehicle vehicle, CancellationToken cancellationToken)
        {
            Assert.True(StoredId == vehicle.Id || ReferenceEquals(Tracked, vehicle));
            Saved = vehicle;
            return Record("save", cancellationToken, vehicle);
        }

        public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken)
        {
            var exists = StoredId == id;
            if (exists)
                StoredId = null;
            return Record("delete", cancellationToken, exists);
        }

        private Task<T> Record<T>(string step, CancellationToken token, T result)
        {
            Calls.Add((step, token));
            return Task.FromResult(result);
        }
    }
}
