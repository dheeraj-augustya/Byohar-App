namespace Byohar.Domain.Entities.Billing;

/// <summary>A subscription plan. Global (not per wedding); the platform admin edits prices and limits.</summary>
public class Plan
{
    public Guid Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public decimal PriceInr { get; set; }
    public int DurationDays { get; set; }

    /// <summary>Guest families allowed; null = unlimited.</summary>
    public int? MaxFamilies { get; set; }

    /// <summary>Gallery photos allowed; null = unlimited.</summary>
    public int? MaxPhotos { get; set; }

    /// <summary>The free plan every new wedding starts on.</summary>
    public bool IsTrial { get; set; }

    /// <summary>Shown to owners as an upgrade option.</summary>
    public bool IsActive { get; set; } = true;

    public int SortOrder { get; set; }
}

public enum PaymentMethod
{
    Upi = 0,
    BankTransfer = 1,
    Cash = 2,
    Card = 3,
    Complimentary = 4,
    Other = 5,
}

/// <summary>A payment (or free extension) recorded by the platform admin. Never edited, only added.</summary>
public class SubscriptionPayment
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid PlanId { get; set; }
    public Plan? Plan { get; set; }
    public decimal AmountInr { get; set; }
    public PaymentMethod Method { get; set; }
    public string? Reference { get; set; }
    public string? Note { get; set; }
    public DateTime PaidOn { get; set; }
    public DateTime StartsOn { get; set; }
    public DateTime EndsOn { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
}

public enum UpgradeRequestStatus
{
    Pending = 0,
    Activated = 1,
    Dismissed = 2,
}

/// <summary>An owner asking for a plan, usually after paying by UPI. The admin activates or dismisses it.</summary>
public class UpgradeRequest
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid PlanId { get; set; }
    public Plan? Plan { get; set; }
    public string? Note { get; set; }
    public UpgradeRequestStatus Status { get; set; }
    public DateTime CreatedOn { get; set; }
    public DateTime? HandledOn { get; set; }
}

/// <summary>Fixed ids of the seeded plans.</summary>
public static class PlanIds
{
    public static readonly Guid Trial = Guid.Parse("5a9a1d6e-0d1f-4c0b-9a51-1e7f00000001");
    public static readonly Guid Silver = Guid.Parse("5a9a1d6e-0d1f-4c0b-9a51-1e7f00000002");
    public static readonly Guid Gold = Guid.Parse("5a9a1d6e-0d1f-4c0b-9a51-1e7f00000003");
}
