namespace AutoCare360.Application.Customers;

public sealed record CustomerListQuery(
    int PageNumber = 1,
    int PageSize = 10,
    string? Search = null,
    string? FirstName = null,
    string? LastName = null,
    string? Email = null,
    string SortBy = "createdAtUtc",
    string SortDirection = "desc")
{
    internal CustomerListQuery ValidateAndNormalize()
    {
        var errors = new Dictionary<string, string[]>();

        if (PageNumber < 1)
            errors["pageNumber"] = ["Page number must be at least 1."];
        if (PageSize is < 1 or > 100)
            errors["pageSize"] = ["Page size must be between 1 and 100."];

        var sortBy = SortBy?.Trim().ToLowerInvariant();
        if (sortBy is not ("firstname" or "lastname" or "email" or "createdatutc"))
            errors["sortBy"] = ["Sort field must be firstName, lastName, email, or createdAtUtc."];

        var sortDirection = SortDirection?.Trim().ToLowerInvariant();
        if (sortDirection is not ("asc" or "desc"))
            errors["sortDirection"] = ["Sort direction must be asc or desc."];

        if (errors.Count > 0)
            throw new CustomerListQueryException(errors);

        return this with
        {
            Search = NormalizeFilter(Search),
            FirstName = NormalizeFilter(FirstName),
            LastName = NormalizeFilter(LastName),
            Email = NormalizeFilter(Email),
            SortBy = sortBy!,
            SortDirection = sortDirection!
        };
    }

    private static string? NormalizeFilter(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
