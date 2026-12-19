using AutoCare360.Application.RepairOrders;
using AutoCare360.Application.ServiceRequests;
using AutoCare360.Domain.Service;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class RepairOrderServiceRegressionTests
{
    private sealed class Actor : ICurrentActor { public Guid EmployeeId { get; } = Guid.NewGuid(); }
    private sealed class Repository : IRepairOrderRepository
    {
        public int Calls;
        public CancellationToken Token;
        public int Page;
        public int Size;

        public Task<RepairOrderDto> ConvertAsync(Guid id, string version, string key, Guid actor, CancellationToken ct)
            => throw new NotSupportedException();
        public Task<RepairOrderDto?> GetAsync(Guid id, CancellationToken ct)
        { Calls++; Token = ct; return Task.FromResult<RepairOrderDto?>(null); }
        public Task<RepairOrderPage> ListAsync(int page, int size, CancellationToken ct)
        { Calls++; Page = page; Size = size; Token = ct; return Task.FromResult(new RepairOrderPage([], page, size, 0)); }
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(-1, 10)]
    [InlineData(1, 0)]
    [InlineData(1, 101)]
    public void RejectsInvalidPagesBeforeRepository(int page, int size)
    {
        var repo = new Repository();
        Assert.Throws<ServiceRequestValidationException>(() => { _ = new RepairOrderService(repo, new Actor()).ListAsync(page, size, default); });
        Assert.Equal(0, repo.Calls);
    }

    [Fact] public async Task ListsWithCancellationAndReportsEmptyMetadata()
    {
        var repo = new Repository(); using var token = new CancellationTokenSource();
        var page = await new RepairOrderService(repo, new Actor()).ListAsync(int.MaxValue, 100, token.Token);
        Assert.Equal(int.MaxValue, repo.Page); Assert.Equal(100, repo.Size); Assert.Equal(token.Token, repo.Token);
        Assert.Empty(page.Items); Assert.Equal(0, page.TotalPages);
        Assert.False(page.HasPreviousPage); Assert.False(page.HasNextPage);
    }

    [Theory]
    [InlineData(1, 10, 21, 3, false, true)]
    [InlineData(2, 10, 21, 3, true, true)]
    [InlineData(3, 10, 21, 3, true, false)]
    [InlineData(4, 10, 20, 2, true, false)]
    public void ComputesPaginationMetadata(int n, int size, int count, int pages, bool previous, bool next)
    {
        var page = new RepairOrderPage([], n, size, count);
        Assert.Equal(pages, page.TotalPages); Assert.Equal(previous, page.HasPreviousPage); Assert.Equal(next, page.HasNextPage);
    }

    [Fact] public async Task MissingOrForeignOrderUsesNotFound()
    {
        var repo = new Repository(); using var token = new CancellationTokenSource();
        await Assert.ThrowsAsync<ServiceRequestNotFoundException>(() => new RepairOrderService(repo, new Actor()).GetAsync(Guid.NewGuid(), token.Token));
        Assert.Equal(token.Token, repo.Token);
    }
}
