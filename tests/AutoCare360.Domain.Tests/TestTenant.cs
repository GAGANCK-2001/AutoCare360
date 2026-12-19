using AutoCare360.Application.Tenancy;

namespace AutoCare360.Domain.Tests;

internal sealed class TestTenant : ICurrentTenant
{
    internal static readonly Guid Id = Guid.NewGuid();
    internal static readonly TestTenant Instance = new();
    Guid ICurrentTenant.TenantId => Id;
}
