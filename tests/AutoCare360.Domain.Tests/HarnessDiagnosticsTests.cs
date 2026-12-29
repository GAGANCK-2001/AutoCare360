using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class HarnessDiagnosticsTests
{
    [Fact]
    public void ReportsNestedExceptionTypesWithoutMessagesOrSecrets()
    {
        var error = new DbUpdateException("password=top-secret", new InvalidOperationException("connection-string=top-secret"));
        var text = HarnessDiagnostics.Describe("synthetic fixture insert", error);

        Assert.Contains("synthetic fixture insert", text);
        Assert.Contains(typeof(DbUpdateException).FullName!, text);
        Assert.Contains(typeof(InvalidOperationException).FullName!, text);
        Assert.DoesNotContain("top-secret", text);
        Assert.DoesNotContain("password", text);
        Assert.DoesNotContain("connection-string", text);
    }
}
