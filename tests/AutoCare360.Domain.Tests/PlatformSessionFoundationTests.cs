using AutoCare360.Application.Users;
using AutoCare360.Infrastructure.Persistence;
using AutoCare360.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class PlatformSessionFoundationTests
{
    private const string Issuer = "https://localhost:8443/realms/autocare360";

    [Fact]
    public void ModelRetainsSessionAuditAndHasVersionedStateWithoutTokens()
    {
        using var db = Context();
        var model = db.GetService<IDesignTimeModel>().Model;
        var session = model.FindEntityType(typeof(PlatformSessionRecord))!;
        var version = session.FindProperty(nameof(PlatformSessionRecord.RowVersion))!;
        Assert.True(version.IsConcurrencyToken);
        Assert.Equal(ValueGenerated.OnAddOrUpdate, version.ValueGenerated);
        Assert.DoesNotContain(session.GetProperties(), x => x.Name is "Token" or "Password" or "Cookie");
        var audit = model.FindEntityType(typeof(PlatformAuditRecord))!;
        Assert.Contains(audit.GetForeignKeys(), x => x.PrincipalEntityType.ClrType == typeof(PlatformSessionRecord));
    }

    [Fact]
    public async Task SessionIdentityAndRevocationHistoryCannotBeRewritten()
    {
        await using var db = Context();
        var session = new PlatformSessionRecord { Id = Guid.NewGuid(), Issuer = Issuer, SubjectId = "synthetic",
            CreatedAt = DateTimeOffset.UtcNow, ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(30) };
        db.Attach(session);
        session.SubjectId = "changed";
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());

        await using var deleted = Context();
        var old = new PlatformSessionRecord { Id = Guid.NewGuid(), Issuer = Issuer, SubjectId = "synthetic",
            CreatedAt = DateTimeOffset.UtcNow, ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(30) };
        deleted.Attach(old); deleted.Remove(old);
        await Assert.ThrowsAsync<InvalidOperationException>(() => deleted.SaveChangesAsync());

        await using var auditDb = Context();
        var audit = new PlatformAuditRecord { Id = Guid.NewGuid(), Action = 5, Outcome = 3,
            CorrelationId = Guid.NewGuid(), OccurredAt = DateTimeOffset.UtcNow };
        auditDb.Attach(audit); auditDb.Remove(audit);
        await Assert.ThrowsAsync<InvalidOperationException>(() => auditDb.SaveChangesAsync());
    }

    [Fact]
    public async Task InvalidSessionInputAndMissingTransactionFailBeforeDatabaseAccess()
    {
        var factory = new ThrowingFactory();
        var store = new PlatformSessionStateStore(factory);
        await Assert.ThrowsAsync<ArgumentException>(() => store.CreateAsync(new(Issuer, " "), Issuer, Guid.NewGuid(), TimeProvider.System, default));
        await Assert.ThrowsAsync<ArgumentException>(() => store.RevokeAsync(Guid.NewGuid(), "invalid", Guid.NewGuid(), TimeProvider.System, default));
        Assert.Equal(0, factory.Calls);
        await using var db = Context();
        var guard = new PlatformSessionStateGuard(db, TimeProvider.System);
        await Assert.ThrowsAsync<InvalidOperationException>(() => guard.LockAndCheckAsync(Guid.NewGuid(), new(Issuer, "synthetic"), Guid.NewGuid(), default));
    }

    private static AutoCare360DbContext Context() => new(new DbContextOptionsBuilder<AutoCare360DbContext>()
        .UseSqlServer("Server=localhost;Database=NeverConnect;Integrated Security=true;Encrypt=true").Options);
    private sealed class ThrowingFactory : IDbContextFactory<AutoCare360DbContext>
    {
        public int Calls { get; private set; }
        public AutoCare360DbContext CreateDbContext() { Calls++; throw new InvalidOperationException(); }
        public Task<AutoCare360DbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        { Calls++; throw new InvalidOperationException(); }
    }
}
