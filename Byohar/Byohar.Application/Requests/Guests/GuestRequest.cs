using Byohar.Application.Extensions;
using Byohar.Application.Requests.Addresses;
using Byohar.Domain.Entities.Addresses;
using Byohar.Domain.Entities.Events;
using System;
using System.Collections.Generic;
using System.Text;

namespace Byohar.Application.Requests.Guests;

public class GuestRequest
{
    public Guid EventId { get; set; }
    public Event? Event { get; set; }

    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;

    /// <summary>Full name for Hindi cards. Null (an older app) leaves the saved value alone; empty clears it.</summary>
    public string? NameHi { get; set; }

    public const int MaxNameHi = 200;
    public const string NameHiTooLong = "The Hindi name is too long (200 characters max).";

    public string? MobileNumber { get; set; }

    public string? Relation { get; set; }

    public int TotalMembers { get; set; } = 1;

    public Guid? AddressId { get; set; }

    public AddressRequest? Address { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>Removes stray spaces from names and places before they are saved.</summary>
    public void Tidy()
    {
        FirstName = TextTidy.Line(FirstName);
        LastName = TextTidy.Line(LastName);
        NameHi = NameHi == null ? null : TextTidy.Line(NameHi);
        if (Address == null) return;
        Address.AddressLine1 = TextTidy.LineOrNull(Address.AddressLine1);
        Address.AddressLine2 = TextTidy.LineOrNull(Address.AddressLine2);
        Address.City = TextTidy.LineOrNull(Address.City);
        Address.State = TextTidy.LineOrNull(Address.State);
    }
}
