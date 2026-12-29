using AutoCare360.Domain.Users;

namespace AutoCare360.Application.Users;

// Reads deliberately accept no tenant identifier. The adapter uses the verified request context.
public interface IGarageAdministrationReader
{
    Task<GarageOverview?> ReadGarageAsync(WorkshopDirectoryQuery query, CancellationToken cancellationToken);
    Task<EmployeeDirectoryPage> ListEmployeesAsync(EmployeeDirectoryQuery query, CancellationToken cancellationToken);
}

public sealed record GarageOverview(Guid Id, string Code, string Name, bool IsActive,
    DateTime CreatedAtUtc, DateTime? UpdatedAtUtc, WorkshopDirectoryPage Workshops);

public sealed record WorkshopOverview(Guid Id, string Code, string Name, string? TimeZoneId);
public sealed record WorkshopDirectoryPage(IReadOnlyList<WorkshopOverview> Items, int PageNumber, int PageSize, int TotalCount);
public sealed record WorkshopDirectoryQuery(int PageNumber = 1, int PageSize = 10)
{
    public bool IsValid => PageNumber is >= 1 and <= 1000000 && PageSize is >= 1 and <= 100;
}

public sealed record EmployeeDirectoryQuery(int PageNumber = 1, int PageSize = 10,
    string? Search = null, AccountState? State = null, string SortBy = "login", bool Descending = false)
{
    public bool IsValid => PageNumber is >= 1 and <= 1000000 && PageSize is >= 1 and <= 100 &&
        (Search?.Length ?? 0) <= 150 && (State is null || Enum.IsDefined(State.Value)) &&
        SortBy is "login" or "name";
}

public sealed record EmployeeDirectoryEntry(Guid Id, string UserLogin, string DisplayName,
    string State, IReadOnlyList<string> Roles, DateTime CreatedAtUtc, DateTime? UpdatedAtUtc);

public sealed record EmployeeDirectoryPage(IReadOnlyList<EmployeeDirectoryEntry> Items,
    int PageNumber, int PageSize, int TotalCount);
