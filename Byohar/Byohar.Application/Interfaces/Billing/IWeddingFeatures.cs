using Byohar.Domain.Entities.Tenant;

namespace Byohar.Application.Interfaces.Billing;

/// <summary>The platform admin's on/off switches for each wedding (see <see cref="WeddingFeatures"/>).</summary>
public interface IWeddingFeatures
{
    /// <summary>The wedding's own setting, or else the platform-wide one, or else Default.</summary>
    Task<FeatureAccess> AccessAsync(Guid tenantId, string feature, CancellationToken ct);

    /// <summary>Null when the feature may be used, else the message to show the owner.</summary>
    Task<string?> BlockedAsync(Guid tenantId, string feature, CancellationToken ct);
}
