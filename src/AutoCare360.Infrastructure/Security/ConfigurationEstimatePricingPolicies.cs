using Microsoft.Extensions.Configuration;
using AutoCare360.Domain.Estimates;
using AutoCare360.Infrastructure.Persistence.Repositories;
using System.Globalization;

namespace AutoCare360.Infrastructure.Security;

// Configuration is operator-managed. Missing policy never falls back to a tax rate.
public sealed class ConfigurationEstimatePricingPolicies(IConfiguration configuration) : IEstimatePricingPolicies
{
    public PricingPolicy Get(Guid tenant)
    {
        var section = configuration.GetSection("EstimatePricing:Tenants:" + tenant.ToString("D"));
        if (!int.TryParse(section["MinorUnits"], NumberStyles.None, CultureInfo.InvariantCulture, out var units) ||
            !decimal.TryParse(section["TaxRate"], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var tax) ||
            !decimal.TryParse(section["MaxDiscountRate"], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var discount))
            throw new EstimatePolicyUnavailableException();
        var policy = new PricingPolicy(section["Currency"] ?? "", units, tax, discount, section["Version"] ?? "");
        policy.Validate(); return policy;
    }
}
