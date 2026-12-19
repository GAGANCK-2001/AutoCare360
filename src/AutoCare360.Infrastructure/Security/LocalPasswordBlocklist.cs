
using AutoCare360.Application.Users;

namespace AutoCare360.Infrastructure.Security;

public sealed class LocalPasswordBlocklist
    : IPasswordBlocklist
{
    private readonly HashSet<string> blocked;

    public LocalPasswordBlocklist(string absolutePath)
    {
        if (!Path.IsPathFullyQualified(absolutePath))
            throw new InvalidOperationException("An approved absolute password blocklist path is required.");
        try
        {
            blocked = File.ReadLines(absolutePath)
                .Where(line => !string.IsNullOrWhiteSpace(line))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException("The approved password blocklist could not be read.");
        }

        if (blocked.Count == 0)
            throw new InvalidOperationException("The approved password blocklist is empty.");
    }

    public Task<bool> ContainsAsync(string password, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(blocked.Contains(password));
    }
}
