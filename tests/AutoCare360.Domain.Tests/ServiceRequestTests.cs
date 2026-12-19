using AutoCare360.Application.ServiceRequests;
using AutoCare360.Domain.Service;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class ServiceRequestTests
{
    private static IntakeDetails Details => new(RequestType.Diagnostic, RequestSource.WalkIn, RequestPriority.Normal,
        "Warning light", ["Inspect"], null, null, null);
    private static ServiceRequest New() => new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1, Details, DateTime.UtcNow);

    [Fact] public void StartsNewWithImmutableNumberAndHistory()
    {
        var r = New();
        Assert.Equal(ServiceRequestStatus.New, r.Status);
        Assert.Equal("SR-00000001", r.RequestNumber);
        Assert.Single(r.History);
    }
    [Fact] public void CheckedInAllowsOnlyNotesAndOdometerAndRequiresReasonToCancel()
    {
        var r = New(); var actor = Guid.NewGuid(); var now = DateTime.UtcNow;
        r.CheckIn(actor, now);
        Assert.Throws<ServiceRequestStateException>(() => r.Update(Details with { Priority = RequestPriority.High }, actor, now));
        r.Update(Details with { Notes = "Correction", Odometer = 20, OdometerUnit = OdometerUnit.Km }, actor, now);
        Assert.Throws<ServiceRequestValidationException>(() => r.Cancel(" ", actor, now));
        r.Cancel("Customer withdrew", actor, now);
        Assert.Equal(ServiceRequestStatus.Cancelled, r.Status);
        Assert.Throws<ServiceRequestStateException>(() => r.CheckIn(actor, now));
        Assert.Throws<ServiceRequestStateException>(() => r.Update(Details, actor, now));
        Assert.Equal(4, r.History.Count);
    }
    [Fact] public void ValidationIsAtomic()
    {
        var r = New();
        Assert.Throws<ServiceRequestValidationException>(() => r.Update(Details with { ReportedConcerns = " ", Odometer = -1 }, Guid.NewGuid(), DateTime.UtcNow));
        Assert.Equal("Warning light", r.ReportedConcerns);
        Assert.Single(r.History);
    }
    [Fact] public void SchedulingAndTransitionsAreExplicit()
    {
        var r = New(); var actor = Guid.NewGuid(); var now = DateTime.UtcNow;
        r.Schedule(now.AddDays(1), "America/Chicago", actor, now);
        r.Schedule(now.AddDays(2), "America/Chicago", actor, now);
        r.CheckIn(actor, now);
        Assert.Throws<ServiceRequestStateException>(() => r.Schedule(now.AddDays(3), "America/Chicago", actor, now));
    }
    [Theory]
    [InlineData("2026-03-08T02:30:00")]
    [InlineData("2026-11-01T01:30:00")]
    public void RejectsDaylightSavingGapsAndAmbiguity(string text) =>
        Assert.Throws<ServiceRequestValidationException>(() => AppointmentTime.ToUtc(DateTime.Parse(text), "America/Chicago"));
    [Fact] public void ConvertsWorkshopTimeToUtc() =>
        Assert.Equal(new DateTime(2026, 1, 1, 18, 0, 0, DateTimeKind.Utc),
            AppointmentTime.ToUtc(new DateTime(2026, 1, 1, 12, 0, 0), "America/Chicago"));
    [Fact] public void QueryValidatesPagingAndSort() =>
        Assert.Throws<ServiceRequestValidationException>(() => new ServiceRequestQuery(0, 101, SortBy: "bad").Validate());
    [Fact] public void ItemEditsPreservePositionsAfterReloadAndRejectInvalidValues()
    {
        var r = New(); var actor = Guid.NewGuid(); var now = DateTime.UtcNow;
        r.Update(Details with { Items = ["First", "Second"] }, actor, now);
        r.Update(Details with { Items = ["Changed"] }, actor, now);
        r.Update(Details with { Items = ["Changed", "Third"] }, actor, now);
        Assert.Equal(new[] { 0, 1 }, r.Items.OrderBy(i => i.Position).Select(i => i.Position));
        Assert.Equal(new[] { "Changed", "Third" }, r.Items.OrderBy(i => i.Position).Select(i => i.Description));
        Assert.Throws<ServiceRequestValidationException>(() => r.Update(Details with { Items = [" "] }, actor, now));
        Assert.Equal(2, r.Items.Count);
    }

    [Theory]
    [InlineData(ServiceRequestStatus.New)]
    [InlineData(ServiceRequestStatus.Scheduled)]
    [InlineData(ServiceRequestStatus.CheckedIn)]
    public void CancellationRequiresReasonInEveryOpenState(ServiceRequestStatus status)
    {
        var r = New(); var actor = Guid.NewGuid(); var now = DateTime.UtcNow;
        if (status == ServiceRequestStatus.Scheduled) r.Schedule(now.AddDays(1), "America/Chicago", actor, now);
        if (status == ServiceRequestStatus.CheckedIn) r.CheckIn(actor, now);
        Assert.Throws<ServiceRequestValidationException>(() => r.Cancel(" ", actor, now));
        Assert.Equal(status, r.Status);
        r.Cancel("Withdrawn", actor, now);
        Assert.Equal(ServiceRequestStatus.Cancelled, r.Status);
        Assert.Throws<ServiceRequestStateException>(() => r.Cancel("Again", actor, now));
    }
}