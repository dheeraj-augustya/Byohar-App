using Byohar.Application.Interfaces.Identity;
using Byohar.Application.Requests.Identity;
using Byohar.Application.Responses.Identity;
using Byohar.Domain.Entities.Identity;
using Byohar.Shared.Wrapper;
using Microsoft.AspNetCore.Identity;

namespace Byohar.Api.Services.Account;

/// <param name="Password">Only to join Google to an account that already uses this email.</param>
/// <param name="WeddingName">Only for a new account, with <paramref name="PhoneNumber"/>.</param>
public record GoogleSignInRequest(string? IdToken, string? Password, string? WeddingName, string? PhoneNumber,
    UserDeviceInfo? UserDeviceInfo);

/// <param name="Next">"done" (signed in, see Login), "password" or "wedding": what the app must ask for.</param>
public record GoogleSignInResponse(string Next, string Email, string Name, TokenResponse? Login);

/// <summary>
/// "Continue with Google" for wedding owners. The account is found by Google's permanent id, not by
/// email. An older account with the same email is joined only after its password: sign-up doesn't
/// check emails, so somebody else may have made that account.
/// </summary>
public class GoogleSignInService
{
    public const string Provider = "Google";
    public const string BadToken = "Google sign-in didn't work. Please try again.";
    public const string Unreachable = "Google can't be reached right now. Please try again in a minute.";
    private const int NameLimit = 100;

    private readonly IGoogleIdentity _google;
    private readonly UserManager<ApplicationUser> _users;
    private readonly IOwnerAuthService _owners;
    private readonly ITokenService _tokens;
    private readonly IConfiguration _config;
    private readonly ILogger<GoogleSignInService> _log;

    public GoogleSignInService(IGoogleIdentity google, UserManager<ApplicationUser> users, IOwnerAuthService owners,
        ITokenService tokens, IConfiguration config, ILogger<GoogleSignInService> log)
    {
        _google = google;
        _users = users;
        _owners = owners;
        _tokens = tokens;
        _config = config;
        _log = log;
    }

    public async Task<Result<GoogleSignInResponse>> SignInAsync(GoogleSignInRequest request, CancellationToken ct)
    {
        if (!_google.IsConfigured) return Fail("Google sign-in isn't set up on the server yet.");
        GoogleUser? google;
        try { google = await _google.VerifyAsync(request.IdToken, ct); }
        catch (GoogleUnavailableException e)
        {
            _log.LogWarning(e, "Google's keys could not be read");
            return Fail(Unreachable);
        }
        if (google == null) return Fail(BadToken);

        var user = await _users.FindByLoginAsync(Provider, google.Id);
        if (user != null) return await FinishAsync(user, google, request.UserDeviceInfo);

        // The admin panel is worth more than one wedding: its accounts keep to their password.
        if (IsPlatformAdmin(google.Email)) return Fail("This account signs in with its password.");

        user = await _users.FindByEmailAsync(google.Email);
        return user == null
            ? await CreateAsync(google, request, ct)
            : await JoinAsync(user, google, request);
    }

    /// <summary>The account this Google token belongs to; null when it isn't joined to one.</summary>
    public async Task<ApplicationUser?> AccountOfAsync(string? idToken, CancellationToken ct) =>
        await _google.VerifyAsync(idToken, ct) is { } google ? await _users.FindByLoginAsync(Provider, google.Id) : null;

    private async Task<Result<GoogleSignInResponse>> JoinAsync(ApplicationUser user, GoogleUser google, GoogleSignInRequest request)
    {
        if (string.IsNullOrEmpty(request.Password)) return Next("password", google);

        if (await _users.IsLockedOutAsync(user))
            return Fail("Too many wrong tries. Wait a few minutes, then try again.");
        if (!await _users.CheckPasswordAsync(user, request.Password))
        {
            await _users.AccessFailedAsync(user);
            return Fail("That password is not right.");
        }

        // One Google account per login: an old one with this email no longer exists at Google.
        foreach (var old in (await _users.GetLoginsAsync(user)).Where(l => l.LoginProvider == Provider))
            await _users.RemoveLoginAsync(user, old.LoginProvider, old.ProviderKey);
        var joined = await _users.AddLoginAsync(user, new UserLoginInfo(Provider, google.Id, Provider));
        if (!joined.Succeeded) return Fail(BadToken);
        _log.LogInformation("Google sign-in joined to user {UserId}", user.Id);
        return await FinishAsync(user, google, request.UserDeviceInfo);
    }

    private async Task<Result<GoogleSignInResponse>> CreateAsync(GoogleUser google, GoogleSignInRequest request, CancellationToken ct)
    {
        var wedding = request.WeddingName?.Trim();
        var phone = request.PhoneNumber?.Trim();
        if (string.IsNullOrEmpty(wedding) || string.IsNullOrEmpty(phone)) return Next("wedding", google);
        if (wedding.Length > NameLimit) return Fail("Write the wedding's name in up to 100 letters.");
        if (phone.Length > 20 || phone.Count(char.IsDigit) < 10) return Fail("Enter a valid mobile number");

        var created = await _owners.RegisterGoogleOwnerAsync(new OwnerRegisterRequest
        {
            TenantName = wedding,
            FirstName = google.FirstName,
            LastName = google.LastName,
            Email = google.Email,
            PhoneNumber = phone,
        }, google.Id);
        if (!created.Succeeded) _log.LogWarning("Google sign-up failed: {Why}", string.Join(", ", created.Messages));

        // Two taps at once: the other request made the account, and it is found here.
        var user = await _users.FindByLoginAsync(Provider, google.Id);
        return user == null
            ? Fail("Could not create the account. Please try again.")
            : await FinishAsync(user, google, request.UserDeviceInfo);
    }

    private async Task<Result<GoogleSignInResponse>> FinishAsync(ApplicationUser user, GoogleUser google, UserDeviceInfo? device)
    {
        if (IsPlatformAdmin(user.Email)) return Fail("This account signs in with its password.");
        var login = await _tokens.SignInAsync(user, device);
        return login.Succeeded
            ? Result<GoogleSignInResponse>.Success(new GoogleSignInResponse("done", google.Email, google.FirstName, login.Data))
            : Fail(login.Messages.FirstOrDefault() ?? BadToken);
    }

    private bool IsPlatformAdmin(string? email) =>
        (_config.GetSection("Platform:AdminEmails").Get<string[]>() ?? [])
            .Any(a => string.Equals(a.Trim(), email, StringComparison.OrdinalIgnoreCase));

    private static Result<GoogleSignInResponse> Next(string step, GoogleUser google) =>
        Result<GoogleSignInResponse>.Success(new GoogleSignInResponse(step, google.Email, google.FirstName, null));

    private static Result<GoogleSignInResponse> Fail(string message) => Result<GoogleSignInResponse>.Fail(message);
}
