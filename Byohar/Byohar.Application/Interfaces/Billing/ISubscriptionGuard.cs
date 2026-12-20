namespace Byohar.Application.Interfaces.Billing;

/// <summary>
/// Plan limits. Each method returns null when allowed, or a message to show.
/// Wedding-day actions (check-in, shagun) are never limited.
/// </summary>
public interface ISubscriptionGuard
{
    /// <param name="byGuest">True when a guest joins via QR: they get a gentler message.</param>
    Task<string?> CanAddFamilyAsync(Guid tenantId, bool byGuest, CancellationToken ct);

    Task<string?> CanAddPhotoAsync(Guid tenantId, bool byGuest, CancellationToken ct);

    Task<string?> CanAddCeremonyAsync(Guid tenantId, CancellationToken ct);
}
