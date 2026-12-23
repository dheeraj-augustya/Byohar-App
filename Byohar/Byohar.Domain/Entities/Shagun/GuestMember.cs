using Byohar.Domain.Common;
using Byohar.Domain.Entities.Guests;

namespace Byohar.Domain.Entities.Shagun;

/// <summary>How a family member is related to the main (invited) guest. Stored as a number: add, never reorder.</summary>
public enum MemberRelation
{
    Other = 0,
    Son = 1,
    Daughter = 2,
    Wife = 3,
    Husband = 4,
    Brother = 5,
    Sister = 6,
    Father = 7,
    Mother = 8,
}

/// <summary>Someone of an invited family who gives shagun in the main guest's name, e.g. Ramesh, son of Madan.</summary>
public class GuestMember : FullAuditableEntity<Guid>
{
    public Guid GuestId { get; set; }
    public Guest? Guest { get; set; }

    public string Name { get; set; } = string.Empty;
    public string? NameHi { get; set; }
    public MemberRelation Relation { get; set; }
}
