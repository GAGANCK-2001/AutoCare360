using AutoCare360.Application.RepairOrders;
using AutoCare360.Application.ServiceRequests;
using AutoCare360.Domain.Service;
using AutoCare360.Domain.Users;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class RepairOrderTests
{
    private static readonly Guid Actor = Guid.NewGuid();
    private static ServiceRequest Request() => new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Actor, 7,
        new(RequestType.Diagnostic, RequestSource.WalkIn, RequestPriority.High, "Synthetic noise", ["Inspect"], "Note", 42, OdometerUnit.Km), DateTime.UtcNow);

    [Fact] public void ConversionSnapshotsIntakeAndMakesSourceImmutable()
    {
        var r = Request(); var now = DateTime.UtcNow;
        Assert.Throws<ServiceRequestStateException>(() => new RepairOrder(r, 1, Actor, now));
        r.CheckIn(Actor, now);
        var order = new RepairOrder(r, 1, Actor, now);
        r.MarkConverted(Actor, now);
        Assert.Equal("RO-00000001", order.OrderNumber);
        Assert.Equal(r.Id, order.SourceRequestId);
        Assert.Equal(r.CustomerId, order.CustomerId);
        Assert.Equal(r.VehicleId, order.VehicleId);
        Assert.Equal("Synthetic noise", order.ReportedConcerns);
        Assert.Equal(42, order.Odometer);
        Assert.Equal(OdometerUnit.Km, order.OdometerUnit);
        Assert.Equal("Inspect", Assert.Single(order.Items).Description);
        Assert.Equal(ServiceRequestStatus.Converted, r.Status);
        Assert.Equal("Converted", r.History.Last().Action);
        Assert.Throws<ServiceRequestStateException>(() => r.MarkConverted(Actor, now));
        Assert.Throws<ServiceRequestStateException>(() => r.Cancel("Reason", Actor, now));
        Assert.Throws<ServiceRequestStateException>(() => r.Update(new(r.Type, r.Source, r.Priority, r.ReportedConcerns, ["Inspect"], null, null, null), Actor, now));
    }

    [Theory]
    [InlineData(ServiceRequestStatus.New)]
    [InlineData(ServiceRequestStatus.Scheduled)]
    [InlineData(ServiceRequestStatus.Cancelled)]
    public void RejectsIneligibleStates(ServiceRequestStatus state)
    {
        var r = Request(); var now = DateTime.UtcNow;
        if (state == ServiceRequestStatus.Scheduled) r.Schedule(now.AddDays(1), "America/Chicago", Actor, now);
        if (state == ServiceRequestStatus.Cancelled) r.Cancel("Synthetic", Actor, now);
        Assert.Throws<ServiceRequestStateException>(() => r.MarkConverted(Actor, now));
        Assert.Equal(state, r.Status);
    }

    [Theory]
    [InlineData(null, "AAAAAAAAAAA=")]
    [InlineData("short", "AAAAAAAAAAA=")]
    [InlineData("abcdefghijklmnop", "bad")]
    [InlineData("abcdefghijklmnop", "AA==")]
    public async Task RejectsInvalidConversionInput(string? key, string version)
    {
        var repo = new Stub(); var service = new RepairOrderService(repo, new ActorStub());
        await Assert.ThrowsAsync<ServiceRequestValidationException>(() => service.ConvertAsync(Guid.NewGuid(), version, key, default));
        Assert.False(repo.Called);
    }

    [Fact] public async Task ForwardsValidatedRequestAndCancellation()
    {
        var repo = new Stub(); var service = new RepairOrderService(repo, new ActorStub());
        using var cancellation = new CancellationTokenSource();
        await service.ConvertAsync(Guid.NewGuid(), "AAAAAAAAAAA=", "abcdefghijklmnop", cancellation.Token);
        Assert.True(repo.Called); Assert.Equal(Actor, repo.Actor); Assert.Equal(cancellation.Token, repo.Token);
    }

    [Fact] public void CatalogDeniesUnapprovedRolesAndWrites()
    {
        foreach (var role in RoleCatalog.All)
        {
            var allowed = role.Code is RoleCatalog.Administrator or RoleCatalog.WorkshopManager or RoleCatalog.ServiceAdvisor;
            Assert.Equal(allowed, RoleCatalog.Grants(role.Code, "repair-orders.convert"));
            Assert.Equal(allowed, RoleCatalog.Grants(role.Code, "repair-orders.read"));
            Assert.False(RoleCatalog.Grants(role.Code, "repair-orders.write"));
        }
    }

    private sealed class ActorStub : ICurrentActor { public Guid EmployeeId => Actor; }
    private sealed class Stub : IRepairOrderRepository
    {
        public bool Called; public Guid Actor; public CancellationToken Token;
        public Task<RepairOrderDto> ConvertAsync(Guid id, string version, string key, Guid actor, CancellationToken ct)
        { Called = true; Actor = actor; Token = ct; return Task.FromResult<RepairOrderDto>(null!); }
        public Task<RepairOrderDto?> GetAsync(Guid id, CancellationToken ct) => Task.FromResult<RepairOrderDto?>(null);
        public Task<RepairOrderPage> ListAsync(int page, int size, CancellationToken ct) => throw new NotSupportedException();
    }
}
