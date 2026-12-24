using Byohar.Application.Mappings;
using Byohar.Application.Requests.Guests;
using Byohar.Application.Requests.Identity;
using Byohar.Domain.Entities.Events;
using Byohar.Domain.Entities.Guests;
using Byohar.Domain.Entities.Identity;
using Byohar.Infrastructure.Extensions;
using Byohar.Shared.Wrapper;
using Xunit;

namespace Byohar.Tests;

public class EntityMappingTests
{
    [Fact]
    public void A_guest_request_cannot_bring_its_own_event_along()
    {
        var request = new GuestRequest { EventId = Guid.NewGuid(), FirstName = "Asha", Event = new Event { Title = "Injected" } };

        var guest = request.ToEntity();

        Assert.Equal(request.EventId, guest.EventId);
        Assert.Null(guest.Event);
    }

    [Fact]
    public void A_guest_shows_who_invited_them()
    {
        var guest = new Guest { FirstName = "Ravi", InvitedBy = new Guest { FirstName = "Asha", LastName = "Devi" } };

        Assert.Equal("Asha Devi", guest.ToResponse().InvitedByName);
        Assert.Null(new Guest { FirstName = "Ravi" }.ToResponse().InvitedByName);
    }

    [Fact]
    public void Login_history_keeps_its_id()
    {
        var row = new UserLoginDeviceHistory { Id = Guid.NewGuid(), Browser = "Chrome" };

        Assert.Equal(row.Id, row.ToResponse().Id);
    }

    [Fact]
    public void Saving_a_role_writes_its_permissions_as_new_rows()
    {
        var request = new CreateUpdateRoleRequest
        {
            Name = "Helper",
            RolePermissions = [new() { Id = 7, ClaimType = "Permission", ClaimValue = "Guests.View" }],
        };
        var role = new Role();

        request.ApplyTo(role);

        var permission = Assert.Single(role.RolePermissions);
        Assert.Equal(0, permission.Id);
        Assert.Equal("Guests.View", permission.ClaimValue);
    }

    [Theory]
    [InlineData("Asc", "1a 2a 3b")]
    [InlineData("Desc", "3b 1a 2a")]
    public void Sorting_keeps_equal_rows_in_id_order(string order, string expected)
    {
        Guest Row(int id, string name) => new() { Id = new Guid(id, 0, 0, new byte[8]), FirstName = name };
        var rows = new[] { Row(3, "b"), Row(2, "a"), Row(1, "a") }.AsQueryable();

        var sorted = rows.ApplySorting("FirstName", order).ToList();

        Assert.Equal(expected, string.Join(' ', sorted.Select(g => $"{g.Id.ToByteArray()[0]}{g.FirstName}")));
    }

    [Fact]
    public void Turning_a_page_into_responses_keeps_its_numbers()
    {
        var page = PaginatedResult<int>.Success([4, 5, 6], count: 8, page: 2, pageSize: 3).Map(n => $"row {n}");

        Assert.Equal(["row 4", "row 5", "row 6"], page.Data);
        Assert.Equal((8, 2, 3, 3), (page.TotalCount, page.CurrentPage, page.PageSize, page.TotalPages));
        Assert.True(page.Succeeded);
    }
}
