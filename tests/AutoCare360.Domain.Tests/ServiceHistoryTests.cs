using AutoCare360.Application.ServiceHistory;
using AutoCare360.Domain.Users;
using Microsoft.AspNetCore.Authorization;
using AutoCare360.Api.Controllers;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class ServiceHistoryTests
{
    [Theory]
    [InlineData(0, 10)]
    [InlineData(-1, 1)]
    [InlineData(1, 0)]
    [InlineData(1, 101)]
    public async Task InvalidPagingNeverReads(int page, int size)
    {
        var reader = new Reader();
        var service = new ServiceHistoryService(reader);
        await Assert.ThrowsAsync<HistoryPagingException>(async () => await service.ReadAsync(Guid.NewGuid(), page, size, default));
        Assert.False(reader.Called);
    }

    [Fact]
    public async Task ForwardsScopePagingAndCancellation()
    {
        var reader = new Reader(); var id = Guid.NewGuid();
        using var cts = new CancellationTokenSource();
        var result = await new ServiceHistoryService(reader).ReadAsync(id, int.MaxValue, 100, cts.Token);
        Assert.Equal(id, reader.Id); Assert.Equal(cts.Token, reader.Token);
        Assert.Equal(int.MaxValue, result.PageNumber); Assert.Equal(100, result.PageSize);
        Assert.Empty(result.Items);
    }

    [Fact]
    public async Task CancellationPreventsRead()
    {
        var reader = new Reader();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await new ServiceHistoryService(reader).ReadAsync(Guid.NewGuid(), 1, 10, new CancellationToken(true)));
        Assert.False(reader.Called);
    }

    [Theory]
    [InlineData(RoleCatalog.WorkshopManager, true)]
    [InlineData(RoleCatalog.Administrator, false)]
    [InlineData(RoleCatalog.ServiceAdvisor, false)]
    [InlineData("technician", false)]
    [InlineData("claims-officer", false)]
    [InlineData("inventory-manager", false)]
    [InlineData("accountant", false)]
    public void HistoryGrantDoesNotGrantSourceAccess(string role, bool allowed)
    {
        Assert.Equal(allowed, RoleCatalog.Grants(role, "service-history.read"));
        if (role == RoleCatalog.WorkshopManager)
            Assert.False(RoleCatalog.Grants(role, "payments.read"));
        var auth = Assert.Single(typeof(ServiceHistoryController).GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>());
        Assert.Equal("service-history.read", auth.Policy);
    }

    [Fact]
    public void SummaryContainsOnlyApprovedFields()
    {
        Assert.Equal(new[] { "CompletedAtUtc", "DeliveryId", "EstimateId", "ExecutionId", "InvoiceId", "OrderId", "RevisionId" },
            typeof(ServiceHistoryItem).GetProperties().Select(p => p.Name).Order());
    }

    private sealed class Reader : IServiceHistoryReader
    {
        public bool Called; public Guid Id; public CancellationToken Token;
        public Task<ServiceHistoryPage> ReadAsync(Guid vehicleId, int page, int size, CancellationToken ct)
        {
            Called = true; Id = vehicleId; Token = ct;
            return Task.FromResult(new ServiceHistoryPage([], page, size, 0));
        }
    }
}