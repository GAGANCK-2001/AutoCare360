namespace AutoCare360.Application.Vehicles;

public sealed record VehicleListQuery(
    int PageNumber = 1,
    int PageSize = 10,
    string? Search = null,
    Guid? CustomerId = null,
    string? Make = null,
    string? Model = null,
    int? Year = null,
    string SortBy = "createdAtUtc",
    string SortDirection = "desc")
{
    internal VehicleListQuery ValidateAndNormalize()
    {
        var errors = new Dictionary<string, string[]>();
        if (PageNumber < 1)
            errors["pageNumber"] = ["Page number must be at least 1."];
        if (PageSize is < 1 or > 100)
            errors["pageSize"] = ["Page size must be between 1 and 100."];
        if (CustomerId == Guid.Empty)
            errors["customerId"] = ["Customer ID must not be empty."];

        var latestYear = DateTime.UtcNow.Year + 1;
        if (Year < 1900 || Year > latestYear)
            errors["year"] = [$"Year must be between 1900 and {latestYear}."];

        var sortBy = SortBy?.Trim().ToLowerInvariant();
        if (sortBy is not ("registrationnumber" or "make" or "model" or "year" or "createdatutc"))
            errors["sortBy"] = ["Sort field must be registrationNumber, make, model, year, or createdAtUtc."];

        var direction = SortDirection?.Trim().ToLowerInvariant();
        if (direction is not ("asc" or "desc"))
            errors["sortDirection"] = ["Sort direction must be asc or desc."];
        if (errors.Count > 0)
            throw new VehicleListQueryException(errors);

        return this with
        {
            Search = Normalize(Search), Make = Normalize(Make), Model = Normalize(Model),
            SortBy = sortBy!, SortDirection = direction!
        };
    }

    private static string? Normalize(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
