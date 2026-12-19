namespace AutoCare360.Application.Tenancy;

public interface ICurrentTenant
{
    Guid TenantId { get; }
}

public sealed class TenantContextUnavailableException() : Exception("A valid tenant context is required.");
