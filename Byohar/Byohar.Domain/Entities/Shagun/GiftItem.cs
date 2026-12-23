using Byohar.Domain.Common;

namespace Byohar.Domain.Entities.Shagun;

/// <summary>A gift the owner can pick with one tap. Every wedding has its own list, which grows as gifts are added.</summary>
public class GiftItem : FullAuditableEntity<Guid>
{
    public string Name { get; set; } = string.Empty;
    public string? NameHi { get; set; }

    /// <summary>Ceremonies this starter gift is usual at ("fnHaldi,fnMehndi"); null = gifts the owner added.</summary>
    public string? Ceremonies { get; set; }
}

/// <summary>One gift of a shagun entry. The name is copied, so renaming the list never changes old records.</summary>
public class ShagunGift : AuditableEntity<Guid>
{
    public Guid ShagunEntryId { get; set; }
    public ShagunEntry? ShagunEntry { get; set; }

    public Guid? GiftItemId { get; set; }

    public string Name { get; set; } = string.Empty;
    public string? NameHi { get; set; }
    public int Quantity { get; set; } = 1;
    public int SortOrder { get; set; }
}
