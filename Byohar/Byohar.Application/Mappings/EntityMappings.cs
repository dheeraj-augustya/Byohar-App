using Byohar.Application.Identity;
using Byohar.Application.Requests.Addresses;
using Byohar.Application.Requests.Events;
using Byohar.Application.Requests.Guests;
using Byohar.Application.Requests.Identity;
using Byohar.Application.Responses;
using Byohar.Application.Responses.Events;
using Byohar.Application.Responses.Guests;
using Byohar.Application.Responses.Identity;
using Byohar.Domain.Entities.Addresses;
using Byohar.Domain.Entities.Events;
using Byohar.Domain.Entities.Guests;
using Byohar.Domain.Entities.Identity;

namespace Byohar.Application.Mappings;

/// <summary>
/// Turns requests into entities and entities into responses. Written out by hand, so a renamed property is
/// a build error and a request can only fill the fields named here.
/// </summary>
public static class EntityMappings
{
    public static Event ToEntity(this EventRequest r) => new()
    {
        Title = r.Title,
        Description = r.Description,
        Date = r.Date,
        StartTime = r.StartTime,
        Location = r.Location,
        MapUrl = r.MapUrl,
        TitleHi = r.TitleHi,
        LocationHi = r.LocationHi,
        DescriptionHi = r.DescriptionHi,
        IsActive = r.IsActive,
        BannerImageUrl = r.BannerImageUrl,
    };

    public static EventResponse ToResponse(this Event e) => new()
    {
        Id = e.Id,
        Title = e.Title,
        Description = e.Description,
        Date = e.Date,
        StartTime = e.StartTime,
        Location = e.Location,
        MapUrl = e.MapUrl,
        TitleHi = e.TitleHi,
        LocationHi = e.LocationHi,
        DescriptionHi = e.DescriptionHi,
        IsActive = e.IsActive,
        BannerImageUrl = e.BannerImageUrl,
    };

    public static Address ToEntity(this AddressRequest r) => new()
    {
        AddressLine1 = r.AddressLine1,
        AddressLine2 = r.AddressLine2,
        City = r.City,
        State = r.State,
        PinCode = r.PinCode,
        Country = r.Country,
    };

    private static AddressRequest ToRequest(this Address a) => new()
    {
        AddressLine1 = a.AddressLine1,
        AddressLine2 = a.AddressLine2,
        City = a.City,
        State = a.State,
        PinCode = a.PinCode,
        Country = a.Country,
    };

    /// <summary>Id, address, status and creation time are the caller's to set.</summary>
    public static Guest ToEntity(this GuestRequest r) => new()
    {
        EventId = r.EventId,
        FirstName = r.FirstName,
        LastName = r.LastName,
        NameHi = r.NameHi,
        MobileNumber = r.MobileNumber,
        Relation = r.Relation,
        TotalMembers = r.TotalMembers,
    };

    public static GuestResponse ToResponse(this Guest g) => new()
    {
        Id = g.Id,
        EventId = g.EventId,
        Event = g.Event,
        FirstName = g.FirstName,
        LastName = g.LastName,
        NameHi = g.NameHi,
        MobileNumber = g.MobileNumber,
        Relation = g.Relation,
        TotalMembers = g.TotalMembers,
        AddressId = g.AddressId,
        Address = g.Address?.ToRequest(),
        IsActive = g.IsActive,
        ArrivedOn = g.ArrivedOn,
        InvitedByGuestId = g.InvitedByGuestId,
        InvitedByName = g.InvitedBy == null ? null : $"{g.InvitedBy.FirstName} {g.InvitedBy.LastName}".Trim(),
        SelfRegistered = g.SelfRegistered,
        CardCode = g.CardCode,
        InvitationSentOn = g.InvitationSentOn,
    };

    public static UserResponse ToResponse(this ApplicationUser u) => new()
    {
        Id = u.Id,
        UserName = u.UserName,
        FirstName = u.FirstName,
        LastName = u.LastName,
        Description = u.Description,
        TimeZone = u.TimeZone,
        Email = u.Email,
        PhoneNumber = u.PhoneNumber,
        ProfilePictureDataUrl = u.ProfilePictureDataUrl,
        IsActive = u.IsActive,
    };

    /// <summary>Roles are filled only when the query included them.</summary>
    public static UserListResponse ToListResponse(this ApplicationUser u) => new()
    {
        Id = u.Id.ToString(),
        Username = u.UserName,
        FirstName = u.FirstName,
        LastName = u.LastName,
        ProfilePictureDataUrl = u.ProfilePictureDataUrl,
        PhoneNumber = u.PhoneNumber,
        Email = u.Email,
        IsActive = u.IsActive,
        Roles = u.UserRoles?.Select(r => r.Role.Name).ToList() ?? [],
    };

    public static UserViewProfileResponse ToProfileResponse(this ApplicationUser u) => new()
    {
        Id = u.Id,
        UserName = u.UserName,
        FirstName = u.FirstName,
        LastName = u.LastName,
        Description = u.Description,
        TimeZone = u.TimeZone,
        Email = u.Email,
        IsActive = u.IsActive,
        EmailConfirmed = u.EmailConfirmed,
        PhoneNumber = u.PhoneNumber,
        ProfilePictureDataUrl = u.ProfilePictureDataUrl,
    };

    public static LoginDeviceInfoResponse ToResponse(this UserLoginDeviceHistory h) => new()
    {
        Id = h.Id,
        UserId = h.UserId,
        DeviceName = h.DeviceName,
        DeviceType = h.DeviceType,
        Browser = h.Browser,
        Address = h.Address,
        DateTime = h.DateTime,
    };

    public static RoleResponse ToResponse(this Role r) => new()
    {
        Id = r.Id.ToString(),
        Name = r.Name,
        Description = r.Description,
    };

    /// <summary>Permission ids are left out: saving a role always writes its permissions as new rows.</summary>
    public static void ApplyTo(this CreateUpdateRoleRequest r, Role role)
    {
        role.Id = r.Id;
        role.Name = r.Name;
        role.Description = r.Description;
        if (r.RolePermissions == null) return;
        role.RolePermissions.Clear();
        foreach (var p in r.RolePermissions)
            role.RolePermissions.Add(new RolePermission { RoleId = p.RoleId, ClaimType = p.ClaimType, ClaimValue = p.ClaimValue });
    }

    public static RolePermission ToEntity(this RolePermissionRequest r) => new()
    {
        RoleId = r.RoleId,
        ClaimType = r.Type,
        ClaimValue = r.Value,
    };

    public static RolePermissionResponse ToResponse(this RolePermission p) => new()
    {
        Id = p.Id,
        RoleId = p.RoleId,
        Type = p.ClaimType,
        Value = p.ClaimValue,
        Description = p.ClaimValue,
    };

    public static PermissionsResponse ToResponse(this Permission p) => new() { Id = p.Id, Group = p.Group };

    public static UserPermission ToEntity(this UserPermissionRequest r) => new()
    {
        Id = r.Id,
        UserId = Guid.Parse(r.UserId),
        ClaimType = r.ClaimType,
        ClaimValue = r.ClaimValue,
    };
}
