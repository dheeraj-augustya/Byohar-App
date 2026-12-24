using Byohar.Application.Extensions;
using Byohar.Application.Features.Invites;
using Byohar.Application.Interfaces.Billing;
using Byohar.Application.Interfaces.Identity;
using Byohar.Application.Interfaces.Persistance;
using Byohar.Application.Requests.Identity;
using Byohar.Application.Responses.Identity;
using Byohar.Api.Services.Tenancy;
using Byohar.Domain.Entities.Events;
using Byohar.Domain.Entities.Guests;
using Byohar.Domain.Entities.Tenant;
using Byohar.Infrastructure.Services.Identity;
using Byohar.Persistance.Contexts;
using Byohar.Shared.Wrapper;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.IdentityModel.Tokens.Jwt;
using System.Reflection;
using Xunit;

namespace Byohar.Tests;

/// <summary>One active device per account: the newest sign-in is the one that counts.</summary>
public class OneDeviceTests(GoogleDb fixture) : IClassFixture<GoogleDb>
{
    private async Task<T> Run<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    private async Task<string> Owner()
    {
        var mail = $"d{Guid.NewGuid():N}@byohar.test";
        var made = await Run(s => s.GetRequiredService<IOwnerAuthService>().RegisterOwnerAsync(new OwnerRegisterRequest
        { TenantName = "W", FirstName = "Asha", LastName = "Rao", Email = mail, PhoneNumber = "9876543210", Password = "Test@12345" }));
        Assert.True(made.Succeeded);
        return mail;
    }

    private async Task<TokenResponse> SignIn(string mail) => (await Run(s => s.GetRequiredService<ITokenService>()
        .LoginAsync(new TokenRequest { UserName = mail, Password = "Test@12345" }))).Data;

    private Task<Result<TokenResponse>> Renew(TokenResponse t) => Run(s => s.GetRequiredService<ITokenService>()
        .GetRefreshTokenAsync(new RefreshTokenRequest { Token = t.Token, RefreshToken = t.RefreshToken }));

    private async Task<bool> Works(string mail, TokenResponse t)
    {
        var claim = new JwtSecurityTokenHandler().ReadJwtToken(t.Token).Claims.FirstOrDefault(c => c.Type == IdentityService.SessionClaim)?.Value;
        var active = await Run(async s => await IdentityService.ActiveSessionAsync(s.GetRequiredService<ApplicationDbContext>(),
            await s.GetRequiredService<ApplicationDbContext>().Users.Where(u => u.Email == mail).Select(u => u.Id).SingleAsync()));
        return !IdentityService.IsReplaced(claim == null ? null : Guid.Parse(claim), active);
    }

    [Fact]
    public async Task A_new_sign_in_ends_the_older_one_and_says_why()
    {
        var mail = await Owner();
        var first = await SignIn(mail);
        Assert.True(await Works(mail, first));

        var second = await SignIn(mail);
        Assert.False(await Works(mail, first));
        Assert.True(await Works(mail, second));

        var refused = await Renew(first);
        Assert.False(refused.Succeeded);
        Assert.True(refused.Data.SessionReplaced);
        Assert.Equal(IdentityService.SessionReplacedMessage, Assert.Single(refused.Messages));
        Assert.True((await Renew(second)).Succeeded);
    }

    [Fact]
    public async Task Renewing_stays_the_same_device()
    {
        var mail = await Owner();
        var first = await SignIn(mail);
        var renewed = (await Renew(first)).Data;
        Assert.True(await Works(mail, renewed));
        Assert.True(await Works(mail, first)); // a request already on its way still gets through
        // An old refresh token is refused, but not blamed on another device.
        var again = await Renew(first);
        Assert.False(again.Succeeded);
        Assert.True(again.Data is not { SessionReplaced: true });
    }

    [Fact]
    public async Task The_replaced_device_signing_out_leaves_the_new_one_alone()
    {
        var mail = await Owner();
        var (first, second) = (await SignIn(mail), await SignIn(mail));
        await Run(s => s.GetRequiredService<ITokenService>().RemoveRefereshToken(new RefreshTokenRequest { Token = first.Token, RefreshToken = first.RefreshToken }));
        Assert.True((await Renew(second)).Succeeded);
    }

    [Fact]
    public async Task Owners_signed_in_before_the_update_stay_signed_in()
    {
        var mail = await Owner();
        var old = await SignIn(mail);
        await Run(s => s.GetRequiredService<ApplicationDbContext>().Users.Where(u => u.Email == mail)
            .ExecuteUpdateAsync(x => x.SetProperty(u => u.ActiveSessionId, (Guid?)null)));
        Assert.True(await Works(mail, old));
        Assert.True((await Renew(old)).Succeeded);
    }
}

/// <summary>Joining by QR as "Invited by the family", without another guest in between.</summary>
public class FamilyInviteTests(BookDb fixture) : IClassFixture<BookDb>
{
    public class Room : GoogleDb.Quiet
    {
        protected override object? Invoke(MethodInfo? m, object?[]? args) =>
            m!.ReturnType == typeof(Task<string>) ? Task.FromResult<string?>(null) : base.Invoke(m, args);
    }

    private async Task<T> Db<T>(Func<ApplicationDbContext, Task<T>> action)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    }

    private Task<(string Code, List<Guid> Ceremonies)> Wedding(params int[] inDays) => Db(async db =>
    {
        var wedding = new Tenant { Id = Guid.NewGuid(), Name = "Asha & Ravi", InviteCode = ShortCode.New(10) };
        db.Add(wedding);
        await db.SaveChangesAsync();
        fixture.SignIn(wedding.Id);
        var days = inDays.Select(d => new Event { Id = Guid.NewGuid(), TenantId = wedding.Id, Title = $"Day {d}", Date = DateTime.UtcNow.Date.AddDays(d), IsActive = true }).ToList();
        db.AddRange(days);
        await db.SaveChangesAsync();
        return (wedding.InviteCode, days.Select(d => d.Id).ToList());
    });

    private async Task<Result<JoinWeddingResponse>> Join(string code, string name, string? mobile = null, bool family = true, Guid inviter = default)
    {
        fixture.SignIn(Guid.Empty); // a guest: the QR code decides the wedding
        await using var scope = fixture.Services.CreateAsyncScope();
        var s = scope.ServiceProvider;
        return await new JoinWeddingCommandHandler(s.GetRequiredService<IUnitOfWork>(), new HttpTenantContext(s.GetRequiredService<IHttpContextAccessor>()),
            DispatchProxy.Create<ISubscriptionGuard, Room>()).Handle(new JoinWeddingCommand
            { Code = code, FirstName = name, LastName = "Sharma", MobileNumber = mobile, InvitedByFamily = family, InviterId = inviter }, default);
    }

    private Task<Guest> Guest(string card) => Db(db => db.Guests.IgnoreQueryFilters().SingleAsync(g => g.CardCode == card));

    [Fact]
    public async Task Joins_the_next_ceremony_with_no_inviter()
    {
        var (code, days) = await Wedding(-5, 9, 3);
        var joined = await Join(code, "Ramesh");
        Assert.True(joined.Succeeded, string.Join(", ", joined.Messages));
        var guest = await Guest(joined.Data.CardCode);
        Assert.Null(guest.InvitedByGuestId);
        Assert.True(guest.SelfRegistered);
        Assert.Equal(days[2], guest.EventId);
    }

    [Fact]
    public async Task An_inviter_is_still_needed_otherwise()
    {
        var (code, _) = await Wedding(3);
        Assert.False((await Join(code, "Ramesh", family: false)).Succeeded);
        Assert.False((await Join(code, "Ramesh", family: false, inviter: Guid.NewGuid())).Succeeded);
        var early = await Join((await Wedding()).Code, "Ramesh");
        Assert.Contains("any ceremony yet", Assert.Single(early.Messages));
    }

    [Fact]
    public async Task Scanning_again_gives_the_same_card_but_a_namesake_gets_their_own()
    {
        var (code, _) = await Wedding(3);
        var first = await Join(code, "Ramesh", "9876543210");
        var again = await Join(code, "Ramesh", "+91 98765 43210");
        Assert.True(again.Data.AlreadyRegistered);
        Assert.Equal(first.Data.CardCode, again.Data.CardCode);
        Assert.NotEqual(first.Data.CardCode, (await Join(code, "Ramesh", "9123456780")).Data.CardCode);
        Assert.NotEqual(first.Data.CardCode, (await Join(code, "Ramesh")).Data.CardCode);
    }

    [Fact]
    public async Task A_name_alone_never_opens_the_card_of_a_guest_the_family_added()
    {
        var (code, days) = await Wedding(3);
        await Db(async db =>
        {
            fixture.SignIn(await db.Tenants.Where(t => t.InviteCode == code).Select(t => t.Id).SingleAsync());
            db.Add(new Guest { Id = Guid.NewGuid(), EventId = days[0], FirstName = "Suresh", LastName = "Sharma", MobileNumber = "98765 11111", CardCode = "secretcard" + code[..2], IsActive = true });
            return await db.SaveChangesAsync();
        });
        Assert.NotEqual("secretcard" + code[..2], (await Join(code, "Suresh")).Data.CardCode);
        Assert.Equal("secretcard" + code[..2], (await Join(code, "Suresh", "9876511111")).Data.CardCode); // their own number: no second entry
    }
}
