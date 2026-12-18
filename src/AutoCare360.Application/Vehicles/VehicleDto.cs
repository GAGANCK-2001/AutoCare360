namespace AutoCare360.Application.Vehicles;

public sealed record VehicleDto(
    Guid Id, Guid CustomerId, string CustomerName, string RegistrationNumber, string Make,
    string Model, int Year, DateTime CreatedAtUtc, DateTime? UpdatedAtUtc);

public sealed record VehicleDetails(string? RegistrationNumber, string? Make, string? Model, int Year);

public sealed record VehiclePage(IReadOnlyList<VehicleDto> Items, int PageNumber, int PageSize, int TotalCount)
{
    public int TotalPages => TotalCount / PageSize + (TotalCount % PageSize == 0 ? 0 : 1);
    public bool HasPreviousPage => PageNumber > 1 && TotalPages > 0;
    public bool HasNextPage => PageNumber < TotalPages;
}
