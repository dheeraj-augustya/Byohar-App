namespace Byohar.Domain.Entities.Shagun;

/// <summary>How the owner writes a guest's city in Hindi. Asked once per place, then used for every guest from there.</summary>
public class PlaceName
{
    public Guid TenantId { get; set; }

    /// <summary>The city as typed in the guest list.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>What the Hindi book prints; the same as <see cref="Name"/> when the owner keeps it in English.</summary>
    public string NameHi { get; set; } = string.Empty;
}
