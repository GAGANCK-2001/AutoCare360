namespace AutoCare360.Domain.Common;

public interface ITenantOwned
{
    Guid? TenantId { get; }
}
