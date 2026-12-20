namespace Byohar.Application.Interfaces.User;

/// <summary>
/// The wedding (tenant) the current request works on. Owners get it from their login;
/// public guest pages get it from the QR invite code or their card code.
/// </summary>
public interface ITenantContext
{
    Guid? TenantId { get; }

    /// <summary>Scopes the rest of this request to a wedding resolved from a public code.</summary>
    void Use(Guid tenantId);
}
