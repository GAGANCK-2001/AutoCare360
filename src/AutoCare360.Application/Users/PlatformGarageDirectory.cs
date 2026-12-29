namespace AutoCare360.Application.Users;

// Platform metadata only. This contract deliberately exposes no employee or operational records.
public interface IPlatformGarageDirectory
{
    Task<PlatformGaragePage> ListAsync(int pageNumber, int pageSize, CancellationToken ct);
    Task<PlatformGarageDetail?> FindAsync(Guid garageId, int pageNumber, int pageSize, CancellationToken ct);
}

public sealed record PlatformGarageSummary(Guid Id, string Code, string Name, bool IsActive);
public sealed record PlatformWorkshopSummary(Guid Id, string Code, string Name);
public sealed record PlatformGarageDetail(Guid Id, string Code, string Name, bool IsActive,
    PlatformWorkshopPage Workshops);
public sealed record PlatformWorkshopPage(IReadOnlyList<PlatformWorkshopSummary> Items, int PageNumber, int PageSize, int TotalCount);
public sealed record PlatformGaragePage(IReadOnlyList<PlatformGarageSummary> Items, int PageNumber, int PageSize, int TotalCount);
