using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Byohar.Api.Services.Account;
using Byohar.Api.Services.Backup;
using Byohar.Application.Configurations;
using Byohar.Application.Interfaces.Common;
using Byohar.Application.Interfaces.Gallery;
using Byohar.Application.Interfaces.Identity;
using Byohar.Application.Interfaces.User;
using Byohar.Application.Requests.Identity;
using Byohar.Domain.Entities.Identity;
using Byohar.Infrastructure.Services.Identity;
using Byohar.Persistance.Contexts;
using Byohar.Shared.Wrapper;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Reflection;
using Xunit;

namespace Byohar.Tests;

/// <summary>Google's token check, against tokens signed here and keys served from this PC.</summary>
public sealed class GoogleIdentityTests : IDisposable
{
    private const string OurApp = "our-app.apps.googleusercontent.com";
    private readonly RSA _key = RSA.Create(2048);
    private readonly HttpListener _keys = new();
    private readonly string _url;

    public GoogleIdentityTests()
    {
        var port = Random.Shared.Next(20000, 60000);
        _url = $"http://127.0.0.1:{port}/{Guid.NewGuid():N}/"; // the library remembers keys by address
        _keys.Prefixes.Add(_url);
        _keys.Start();
        var p = _key.ExportParameters(false);
        var json = $$"""{"keys":[{"kty":"RSA","alg":"RS256","use":"sig","kid":"k1","n":"{{Base64UrlEncoder.Encode(p.Modulus)}}","e":"{{Base64UrlEncoder.Encode(p.Exponent)}}"}]}""";
        _ = Task.Run(async () =>
        {
            while (_keys.IsListening)
            {
                try
                {
                    var c = await _keys.GetContextAsync();
                    c.Response.ContentType = "application/json";
                    c.Response.OutputStream.Write(Encoding.UTF8.GetBytes(json));
                    c.Response.Close();
                }
                catch (Exception) { return; }
            }
        });
    }

    public void Dispose() { _keys.Close(); _key.Dispose(); }

    private GoogleIdentity Check(string? clientId = OurApp) => new(clientId, _url, NullLogger<GoogleIdentity>.Instance);

    private string Token(string audience = OurApp, string issuer = "https://accounts.google.com", bool verified = true,
        int minutesOld = 0, RSA? signer = null)
    {
        var now = DateTimeOffset.UtcNow.AddMinutes(-minutesOld);
        var payload = new JwtPayload
        {
            ["iss"] = issuer, ["aud"] = audience, ["sub"] = "10987", ["email"] = "asha@gmail.com", ["email_verified"] = verified,
            ["given_name"] = "Asha", ["family_name"] = "Rao", ["iat"] = now.ToUnixTimeSeconds(), ["exp"] = now.AddHours(1).ToUnixTimeSeconds(),
        };
        var key = new RsaSecurityKey(signer ?? _key) { KeyId = "k1", CryptoProviderFactory = new() { CacheSignatureProviders = false } };
        return new JwtSecurityTokenHandler().WriteToken(
            new JwtSecurityToken(new JwtHeader(new SigningCredentials(key, SecurityAlgorithms.RsaSha256)), payload));
    }

    [Fact]
    public async Task A_good_token_says_who_it_is() =>
        Assert.Equal(new GoogleUser("10987", "asha@gmail.com", "Asha", "Rao"), await Check().VerifyAsync(Token(), default));

    [Fact]
    public async Task Bad_tokens_are_refused()
    {
        using var stranger = RSA.Create(2048);
        var good = Token();
        var parts = good.Split('.');
        var changed = Base64UrlEncoder.Encode(Base64UrlEncoder.Decode(parts[1]).Replace("asha@gmail.com", "ravi@gmail.com"));
        foreach (var (why, token) in new (string, string?)[]
                 {
                     ("another app", Token(audience: "other-app.apps.googleusercontent.com")),
                     ("another issuer", Token(issuer: "https://evil.example")),
                     ("expired", Token(minutesOld: 120)),
                     ("signed by a stranger", Token(signer: stranger)),
                     ("email changed after signing", $"{parts[0]}.{changed}.{parts[2]}"),
                     ("unsigned", $"{Base64UrlEncoder.Encode("""{"alg":"none"}""")}.{parts[1]}."),
                     ("email not verified", Token(verified: false)),
                     ("not a token", "hello"), ("two dots", "a.b.c"), ("empty", ""), ("missing", null),
                 })
            Assert.True(await Check().VerifyAsync(token, default) == null, why);
        Assert.NotNull(await Check().VerifyAsync(good, default));
    }

    [Fact]
    public async Task Without_a_client_id_nothing_is_accepted() => Assert.Null(await Check("").VerifyAsync(Token(), default));

    [Fact]
    public async Task No_answer_from_Google_is_not_called_a_bad_token()
    {
        var offline = new GoogleIdentity(OurApp, "http://127.0.0.1:9/none", NullLogger<GoogleIdentity>.Instance);
        await Assert.ThrowsAsync<GoogleUnavailableException>(() => offline.VerifyAsync(Token(), default));
    }
}

/// <summary>A database of its own on LocalDB, made for these tests and removed after them.</summary>
public sealed class GoogleDb : IAsyncLifetime
{
    public const string Admin = "boss@byohar.test";
    private readonly string _name = $"ByoharTest_{Guid.NewGuid():N}";
    public ServiceProvider Services { get; private set; } = null!;

    public sealed class FakeGoogle : IGoogleIdentity
    {
        public bool IsConfigured => true;
        /// <summary>Test tokens are "id|email".</summary>
        public Task<GoogleUser?> VerifyAsync(string? token, CancellationToken ct) => Task.FromResult(
            token?.Split('|') is [var id, var email] ? new GoogleUser(id, email, "Asha", "Rao") : null);
    }

    /// <summary>Answers every call with nothing: for services these tests don't look at.</summary>
    public class Quiet : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? m, object?[]? args)
        {
            var t = m!.ReturnType;
            if (t == typeof(Task)) return Task.CompletedTask;
            if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(Task<>))
            {
                var r = t.GetGenericArguments()[0];
                return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(r)
                    .Invoke(null, [r.IsValueType ? Activator.CreateInstance(r) : null]);
            }
            return t.IsValueType && t != typeof(void) ? Activator.CreateInstance(t) : null;
        }
    }

    private static T Nothing<T>() where T : class => DispatchProxy.Create<T, Quiet>();

    public async Task InitializeAsync()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Platform:AdminEmails:0"] = Admin }).Build();
        var s = new ServiceCollection();
        s.AddLogging().AddLocalization().AddDataProtection();
        s.AddSingleton<IConfiguration>(config).AddSingleton<IHttpContextAccessor, HttpContextAccessor>();
        s.AddSingleton(Nothing<ICurrentUserService>()).AddSingleton(Nothing<IDateTimeService>())
            .AddSingleton(Nothing<ITenantCache>()).AddSingleton(Nothing<IPhotoStorage>());
        s.AddDbContext<ApplicationDbContext>(o => o.UseSqlServer(
            $@"Server=(localdb)\MSSQLLocalDB;Database={_name};Trusted_Connection=True;Encrypt=False"));
        s.AddIdentity<ApplicationUser, Role>().AddEntityFrameworkStores<ApplicationDbContext>().AddDefaultTokenProviders();
        s.Configure<AppConfiguration>(o => o.Secret = "a-secret-only-for-these-tests-0123456789");
        var permissions = Nothing<IRolePermissionService>();
        s.AddScoped<IOwnerAuthService, OwnerAuthService>();
        s.AddScoped<ITokenService>(p => new IdentityService(p.GetRequiredService<UserManager<ApplicationUser>>(), new NoPermissions(permissions).Service,
            p.GetRequiredService<IOptions<AppConfiguration>>(), p.GetRequiredService<SignInManager<ApplicationUser>>(),
            p.GetRequiredService<IStringLocalizer<IdentityService>>(), null!, p.GetRequiredService<ApplicationDbContext>()));
        s.AddSingleton<IGoogleIdentity, FakeGoogle>().AddScoped<GoogleSignInService>();
        s.AddScoped(p => new DriveBackupService(p.GetRequiredService<ApplicationDbContext>(), null!, null!, null!, null!, null!,
            p.GetRequiredService<IDataProtectionProvider>(), NullLogger<DriveBackupService>.Instance));
        s.AddScoped<AccountDeletionService>();
        Services = s.BuildServiceProvider();
        await using var scope = Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.EnsureCreatedAsync();
    }

    /// <summary>Permissions come back empty, as for an ordinary owner.</summary>
    private sealed class NoPermissions(IRolePermissionService inner)
    {
        public class Proxy : Quiet
        {
            protected override object? Invoke(MethodInfo? m, object?[]? args) => m!.Name == "GetPermissions"
                ? Result<List<Byohar.Application.Responses.Identity.UserPermissionResponse>>.SuccessAsync([])
                : base.Invoke(m, args);
        }
        public IRolePermissionService Service { get; } = inner is null ? null! : DispatchProxy.Create<IRolePermissionService, Proxy>();
    }

    public async Task DisposeAsync()
    {
        await using (var scope = Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.EnsureDeletedAsync();
        await Services.DisposeAsync();
    }
}

public class GoogleSignInTests(GoogleDb fixture) : IClassFixture<GoogleDb>
{
    private static string Mail() => $"u{Guid.NewGuid():N}@gmail.com";
    private static string Id() => Guid.NewGuid().ToString("N");

    private async Task<T> Run<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    private Task<Result<GoogleSignInResponse>> Google(string token, string? password = null, string? wedding = null, string? phone = null) =>
        Run(s => s.GetRequiredService<GoogleSignInService>().SignInAsync(new GoogleSignInRequest(token, password, wedding, phone,
            new UserDeviceInfo { Device = "Phone", DeviceType = "Android", Browser = "Shagun app" }), default));

    private Task<IResult<Byohar.Application.Responses.Identity.OwnerRegisterResponse>> Register(string email) =>
        Run(s => s.GetRequiredService<IOwnerAuthService>().RegisterOwnerAsync(new OwnerRegisterRequest
        { TenantName = "Old wedding", FirstName = "Asha", LastName = "Rao", Email = email, PhoneNumber = "9876543210", Password = "Test@12345" }));

    private Task<Byohar.Shared.Wrapper.IResult> Delete(DeleteAccountRequest r) => Run(s => s.GetRequiredService<AccountDeletionService>().DeleteAsync(r, default));

    [Fact]
    public async Task New_owner_gives_wedding_and_mobile_once()
    {
        var (id, mail) = (Id(), Mail());
        var ask = await Google($"{id}|{mail}");
        Assert.Equal(("wedding", null), (ask.Data.Next, ask.Data.Login));
        Assert.False((await Google($"{id}|{mail}", wedding: "Asha weds Rohan", phone: "12345")).Succeeded);
        Assert.False(await Run(s => s.GetRequiredService<ApplicationDbContext>().Users.AnyAsync(u => u.Email == mail)));

        var made = await Google($"{id}|{mail}", wedding: "Asha weds Rohan", phone: "9876543210");
        Assert.Equal("done", made.Data.Next);
        Assert.Equal("Asha weds Rohan", made.Data.Login!.TenantName);
        var claims = new JwtSecurityTokenHandler().ReadJwtToken(made.Data.Login.Token).Claims;
        Assert.Contains(claims, c => c.Type == ClaimTypes.Email && c.Value == mail);
        Assert.NotEmpty(made.Data.Login.RefreshToken);

        // Next time, straight in; also after the email changed at Google.
        var again = await Google($"{id}|{Mail()}");
        Assert.Equal(("done", made.Data.Login.TenantId), (again.Data.Next, again.Data.Login!.TenantId));
    }

    [Fact]
    public async Task Older_account_is_joined_only_with_its_password()
    {
        var (id, mail) = (Id(), Mail());
        var old = await Register(mail);
        Assert.True(old.Succeeded);
        var ask = await Google($"{id}|{mail}");
        Assert.Equal(("password", null), (ask.Data.Next, ask.Data.Login));
        // Sending a wedding name can't get round the password.
        Assert.Equal("password", (await Google($"{id}|{mail}", wedding: "New", phone: "9876543210")).Data.Next);
        Assert.False((await Google($"{id}|{mail}", password: "Wrong@123")).Succeeded);
        Assert.Equal("password", (await Google($"{id}|{mail}")).Data.Next);

        var joined = await Google($"{id}|{mail}", password: "Test@12345");
        Assert.Equal(("done", old.Data.TenantId), (joined.Data.Next, joined.Data.Login!.TenantId));
        Assert.Equal("done", (await Google($"{id}|{mail}")).Data.Next);
        // The password still works too.
        Assert.True((await Run(s => s.GetRequiredService<ITokenService>().LoginAsync(new TokenRequest { UserName = mail, Password = "Test@12345" }))).Succeeded);
    }

    [Fact]
    public async Task Guessing_the_password_locks_the_account()
    {
        var (id, mail) = (Id(), Mail());
        await Register(mail);
        for (var i = 0; i < 5; i++) await Google($"{id}|{mail}", password: "Wrong@123");
        Assert.False((await Google($"{id}|{mail}", password: "Test@12345")).Succeeded);
    }

    [Fact]
    public async Task A_locked_account_does_not_tell_which_password_is_right()
    {
        var mail = Mail();
        await Register(mail);
        Task<Result<Byohar.Application.Responses.Identity.TokenResponse>> Login(string password) =>
            Run(s => s.GetRequiredService<ITokenService>().LoginAsync(new TokenRequest { UserName = mail, Password = password }));
        for (var i = 0; i < 5; i++) await Login("Wrong@123");
        var (wrong, right) = (await Login("Wrong@123"), await Login("Test@12345"));
        Assert.False(wrong.Succeeded);
        Assert.False(right.Succeeded);
        Assert.Equal(wrong.Messages, right.Messages);
    }

    [Fact]
    public async Task Closed_accounts_and_admins_stay_out()
    {
        var (id, mail) = (Id(), Mail());
        await Google($"{id}|{mail}", wedding: "W", phone: "9876543210");
        await Run(s => s.GetRequiredService<ApplicationDbContext>().Users.Where(u => u.Email == mail)
            .ExecuteUpdateAsync(x => x.SetProperty(u => u.IsActive, false)));
        Assert.False((await Google($"{id}|{mail}")).Succeeded);

        await Register(GoogleDb.Admin);
        Assert.False((await Google($"{Id()}|{GoogleDb.Admin}")).Succeeded);
        Assert.False((await Google($"{Id()}|{GoogleDb.Admin}", password: "Test@12345")).Succeeded);
        Assert.False((await Google("rubbish")).Succeeded);
    }

    [Fact]
    public async Task Two_taps_make_one_wedding()
    {
        var (token, mail) = ("", Mail());
        token = $"{Id()}|{mail}";
        var wedding = "Two taps " + mail;
        var both = await Task.WhenAll(Google(token, wedding: wedding, phone: "9876543210"), Google(token, wedding: wedding, phone: "9876543210"));
        Assert.Contains(both, r => r.Succeeded);
        Assert.Equal(1, await Run(s => s.GetRequiredService<ApplicationDbContext>().Tenants.CountAsync(t => t.Name == wedding)));
        Assert.Equal("done", (await Google(token)).Data.Next);
    }

    [Fact]
    public async Task Google_owner_deletes_the_account_with_Google()
    {
        var (id, mail) = (Id(), Mail());
        var made = await Google($"{id}|{mail}", wedding: "W", phone: "9876543210");
        Assert.False((await Delete(new DeleteAccountRequest(mail, ""))).Succeeded);
        Assert.False((await Delete(new DeleteAccountRequest(mail, null, $"{Id()}|{mail}"))).Succeeded); // same email, another Google account
        var done = await Delete(new DeleteAccountRequest(null, null, $"{id}|{mail}"));
        Assert.True(done.Succeeded, string.Join(", ", done.Messages));
        Assert.False(await Run(s => s.GetRequiredService<ApplicationDbContext>().Tenants.AnyAsync(t => t.Id == made.Data.Login!.TenantId)));
        Assert.Equal("wedding", (await Google($"{id}|{mail}")).Data.Next);
    }

    [Fact]
    public async Task An_account_with_a_password_is_not_deleted_by_Google_alone()
    {
        var (id, mail) = (Id(), Mail());
        await Register(mail);
        await Google($"{id}|{mail}", password: "Test@12345");
        Assert.False((await Delete(new DeleteAccountRequest(null, null, $"{id}|{mail}"))).Succeeded);
        Assert.True((await Delete(new DeleteAccountRequest(mail, "Test@12345"))).Succeeded);
    }
}
