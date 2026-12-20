using System.Data.Common;
using AutoCare360.Application.ServiceHistory;
using AutoCare360.Application.Tenancy;
using AutoCare360.Infrastructure.Persistence;
using AutoCare360.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class ServiceHistoryReadFailureTests
{
    [Fact]
    public async Task ConnectionFailureDuringIsolationCheckIsUnavailable()
    {
        var failure = new FailingConnection();
        var options = new DbContextOptionsBuilder<AutoCare360DbContext>()
            .UseSqlServer("Server=unused;Database=unused;Integrated Security=true")
            .AddInterceptors(failure).Options;
        await using var db = new AutoCare360DbContext(options);
        var reader = new ServiceHistoryReader(db, new Tenant(Guid.NewGuid()));
        await Assert.ThrowsAsync<HistoryUnavailableException>(() => reader.ReadAsync(Guid.NewGuid(), 1, 10, default));
        Assert.Equal(1, failure.Attempts);
    }

    private sealed record Tenant(Guid TenantId) : ICurrentTenant;
    private sealed class OfflineException : DbException;
    private sealed class FailingConnection : DbConnectionInterceptor
    {
        public int Attempts;
        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection,
            ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            Attempts++;
            throw new OfflineException();
        }
    }
}