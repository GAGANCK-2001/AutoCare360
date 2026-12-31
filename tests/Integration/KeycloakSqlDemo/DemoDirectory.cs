using AutoCare360.Application.Users;

namespace AutoCare360.KeycloakSqlDemo;

internal sealed record DemoGarage(PlatformGarageSummary Garage, PlatformWorkshopSummary Workshop);
internal sealed record DemoManifest(DemoGarage North, DemoGarage South);

// Do not return a response unless every projected record matches the synthetic
// fixture verified at startup. This remains protective if the catalog changes
// while the host is running; it is not a substitute for database isolation.
internal sealed class DemoDirectory(IPlatformGarageDirectory inner, DemoManifest manifest) : IPlatformGarageDirectory
{
    public async Task<PlatformGaragePage> ListAsync(int pageNumber, int pageSize, CancellationToken ct)
    {
        var page = await inner.ListAsync(pageNumber, pageSize, ct);
        var expected = new[] { manifest.North.Garage, manifest.South.Garage }.Skip((pageNumber - 1) * pageSize).Take(pageSize).ToArray();
        if (page.PageNumber != pageNumber || page.PageSize != pageSize || page.TotalCount != 2 || !page.Items.SequenceEqual(expected))
            throw new InvalidOperationException("Unexpected demo directory contents.");
        return page;
    }

    public async Task<PlatformGarageDetail?> FindAsync(Guid garageId, int pageNumber, int pageSize, CancellationToken ct)
    {
        var fixture = garageId == manifest.North.Garage.Id ? manifest.North : garageId == manifest.South.Garage.Id ? manifest.South : null;
        if (fixture is null) return null;
        var detail = await inner.FindAsync(garageId, pageNumber, pageSize, ct);
        var expectedWorkshops = pageNumber == 1 ? new[] { fixture.Workshop } : [];
        if (detail is null || detail.Id != fixture.Garage.Id || detail.Code != fixture.Garage.Code ||
            detail.Name != fixture.Garage.Name || detail.IsActive != fixture.Garage.IsActive ||
            detail.Workshops.PageNumber != pageNumber || detail.Workshops.PageSize != pageSize || detail.Workshops.TotalCount != 1 ||
            !detail.Workshops.Items.SequenceEqual(expectedWorkshops)) throw new InvalidOperationException("Unexpected demo directory contents.");
        return detail;
    }
}
