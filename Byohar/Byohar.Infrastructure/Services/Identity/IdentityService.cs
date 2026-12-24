using Byohar.Application.Configurations;
using Byohar.Application.Interfaces.Identity;
using Byohar.Application.Requests.Identity;
using Byohar.Application.Responses.Identity;
using Byohar.Domain.Entities.Identity;
using Byohar.Persistance.Contexts;
using Byohar.Shared.Constants.User;
using Byohar.Shared.Wrapper;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using System.Data;
using System.DirectoryServices.AccountManagement;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using static Byohar.Shared.Constants.Common.ApplicationConstants;
using MessageConstants = Byohar.Shared.Constants.User.MessageConstants;

namespace Byohar.Infrastructure.Services.Identity;

public class IdentityService : ITokenService
{
    /// <summary>Token claim naming the session it belongs to (<see cref="ApplicationUser.ActiveSessionId"/>).</summary>
    public const string SessionClaim = "session";
    public const string SessionReplacedMessage = "You were signed out because this account was signed in on another device.";

    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IRolePermissionService _rolePermissionService;
    private readonly AppConfiguration _appConfig;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly IStringLocalizer<IdentityService> _localizer;
    private readonly IUserService _userService;
    private readonly ApplicationDbContext _dbContext;

    public IdentityService(UserManager<ApplicationUser> userManager,
        IRolePermissionService rolePermissionService,
        IOptions<AppConfiguration> appConfig,
        SignInManager<ApplicationUser> signInManager,
        IStringLocalizer<IdentityService> localizer,
        IUserService userService,
        ApplicationDbContext dbContext)
    {
        _userManager = userManager;
        _rolePermissionService = rolePermissionService;
        _appConfig = appConfig.Value;
        _signInManager = signInManager;
        _localizer = localizer;
        _userService = userService;
        _dbContext = dbContext;
    }

    public async Task<Result<TokenResponse>> LoginAsync(TokenRequest model)
    {
        var user = await _userManager.Users.FirstOrDefaultAsync(u => u.UserName == model.UserName);
        var retMsg = "";

        if (user == null)
        {
            retMsg = _localizer[MessageConstants.UsernameOrPasswordIncorrect];
        }
        else if (await _userManager.IsLockedOutAsync(user))
        {
            // Before the password check: otherwise the answer tells a guesser which password is right.
            retMsg = _localizer[MessageConstants.AccountBlocked];
        }
        else
        {
            var passwordValid = await _userManager.CheckPasswordAsync(user, model.Password);

            if (user.IsDeleted)
                retMsg = _localizer[MessageConstants.AccountDeleted];
            else if (!user.IsActive)
                retMsg = _localizer[MessageConstants.AccountDeactivated];
            else if (!passwordValid)
            {
                await _userManager.AccessFailedAsync(user);
                retMsg = _localizer[MessageConstants.UsernameOrPasswordIncorrect];
            }
        }

        if (!string.IsNullOrEmpty(retMsg))
        {
            return await Result<TokenResponse>.FailAsync(retMsg);
        }

        return await OpenSessionAsync(user, model.UserDeviceInfo);
    }

    public async Task<Result<TokenResponse>> SignInAsync(ApplicationUser user, UserDeviceInfo? device)
    {
        if (user.IsDeleted) return await Result<TokenResponse>.FailAsync(_localizer[MessageConstants.AccountDeleted]);
        if (!user.IsActive) return await Result<TokenResponse>.FailAsync(_localizer[MessageConstants.AccountDeactivated]);
        if (await _userManager.IsLockedOutAsync(user)) return await Result<TokenResponse>.FailAsync(_localizer[MessageConstants.AccountBlocked]);
        return await OpenSessionAsync(user, device);
    }

    private async Task<Result<TokenResponse>> OpenSessionAsync(ApplicationUser user, UserDeviceInfo? device)
    {
        // Written in one statement, not through UserManager: two sign-ins at the same moment (a double tap)
        // would clash on the concurrency stamp, and one of them would get an error or a session that isn't saved.
        var refreshToken = GenerateRefreshToken();
        var expires = DateTime.UtcNow.Add(RefreshTokenLifetime);
        var session = Guid.NewGuid();
        await _dbContext.Users.IgnoreQueryFilters().Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s
            .SetProperty(u => u.RefreshToken, refreshToken)
            .SetProperty(u => u.RefreshTokenExpiryTime, expires)
            .SetProperty(u => u.ActiveSessionId, session)
            .SetProperty(u => u.AccessFailedCount, 0)
            .SetProperty(u => u.ConcurrencyStamp, Guid.NewGuid().ToString()));

        if (device != null) await SaveClientInfoAsync(user.Id, device);

        var token = await GenerateJwtAsync(user, session);
        var userPermissions = await _rolePermissionService.GetPermissions(user.Id.ToString());

        var response = new TokenResponse
        {
            Token = token,
            RefreshToken = refreshToken,
            Id = user.Id.ToString(),
            UserImageURL = user.ProfilePictureDataUrl,
            Permissions = userPermissions.Data,
            TenantId = user.TenantId,
            TenantName = _dbContext.Tenants
                .Where(t => t.Id == user.TenantId)
                .Select(t => t.Name)
                .FirstOrDefault(),
            FullName = $"{user.FirstName} {user.LastName}".Trim()
        };

        return await Result<TokenResponse>.SuccessAsync(response);
    }

    public async Task<Result<TokenResponse>> RemoveRefereshToken(RefreshTokenRequest model)
    {
        if (model == null || string.IsNullOrEmpty(model.Token) || string.IsNullOrEmpty(model.RefreshToken))
            return await Result<TokenResponse>.FailAsync("Invalid session.");
        ClaimsPrincipal principal;
        try { principal = GetPrincipalFromExpiredToken(model.Token); }
        catch { return await Result<TokenResponse>.FailAsync("Invalid session."); }
        var user = await _userManager.FindByIdAsync(principal.FindFirstValue(ClaimTypes.NameIdentifier));
        if (user == null || user.RefreshToken != model.RefreshToken)
            return await Result<TokenResponse>.FailAsync("Invalid session.");
        user.RefreshToken = null;
        user.RefreshTokenExpiryTime = DateTime.UtcNow.AddDays(-1);
        var update = await _userManager.UpdateAsync(user);
        if (!update.Succeeded) return await Result<TokenResponse>.FailAsync("Could not end the session.");
        await _signInManager.SignOutAsync();

        var response = new TokenResponse { Token = null, RefreshToken = null, RefreshTokenExpiryTime = DateTime.UtcNow.AddDays(-1) };

        return await Result<TokenResponse>.SuccessAsync(response);
    }

    public async Task<Result<TokenResponse>> GetRefreshTokenAsync(RefreshTokenRequest model)
    {
        if (model is null)
        {
            return await Result<TokenResponse>.FailAsync(_localizer[MessageConstants.InvalidClientToken]);
        }

        if (string.IsNullOrEmpty(model.Token) || string.IsNullOrEmpty(model.RefreshToken))
            return await Result<TokenResponse>.FailAsync(_localizer[MessageConstants.InvalidClientToken]);

        // A tampered or garbage token must give a clean failure, not a 500.
        ClaimsPrincipal userPrincipal;
        try { userPrincipal = GetPrincipalFromExpiredToken(model.Token); }
        catch { return await Result<TokenResponse>.FailAsync(_localizer[MessageConstants.InvalidClientToken]); }
        var userEmail = userPrincipal.FindFirstValue(ClaimTypes.Email);
        var user = string.IsNullOrEmpty(userEmail) ? null : await _userManager.FindByEmailAsync(userEmail);

        if (user == null)
            return await Result<TokenResponse>.FailAsync(_localizer[MessageConstants.UserNotFound]);

        var session = SessionOf(userPrincipal);
        if (!user.IsDeleted && user.IsActive && IsReplaced(session, user.ActiveSessionId)) return Replaced();

        if (user.IsDeleted || !user.IsActive || user.RefreshToken != model.RefreshToken || user.RefreshTokenExpiryTime <= DateTime.UtcNow)
            return await Result<TokenResponse>.FailAsync(_localizer[MessageConstants.InvalidClientToken]);

        // Sign-ins from before sessions existed get theirs now.
        var active = session ?? Guid.NewGuid();
        var refreshToken = GenerateRefreshToken();
        // Sliding window: an owner who opens the app at least once a month stays signed in.
        var expires = DateTime.UtcNow.Add(RefreshTokenLifetime);
        // Only while this session is still the current one: another device may be signing in right now.
        var renewed = await _dbContext.Users.IgnoreQueryFilters()
            .Where(u => u.Id == user.Id && u.RefreshToken == model.RefreshToken)
            .ExecuteUpdateAsync(s => s
                .SetProperty(u => u.RefreshToken, refreshToken)
                .SetProperty(u => u.RefreshTokenExpiryTime, expires)
                .SetProperty(u => u.ActiveSessionId, active)
                .SetProperty(u => u.ConcurrencyStamp, Guid.NewGuid().ToString()));
        if (renewed == 0)
            return IsReplaced(session, await ActiveSessionAsync(_dbContext, user.Id))
                ? Replaced()
                : await Result<TokenResponse>.FailAsync(_localizer[MessageConstants.InvalidClientToken]);

        var token = await GenerateJwtAsync(user, active);
        var response = new TokenResponse { Token = token, RefreshToken = refreshToken, RefreshTokenExpiryTime = expires };
        return await Result<TokenResponse>.SuccessAsync(response);
    }

    /// <summary>The session a token belongs to; null for tokens made before sessions existed.</summary>
    public static Guid? SessionOf(ClaimsPrincipal principal) =>
        Guid.TryParse(principal.FindFirstValue(SessionClaim), out var id) ? id : null;

    /// <summary>Whether a later sign-in took over. Nobody is signed out until their account's next sign-in.</summary>
    public static bool IsReplaced(Guid? session, Guid? active) => active != null && active != session;

    public static Task<Guid?> ActiveSessionAsync(ApplicationDbContext db, Guid userId, CancellationToken ct = default) =>
        db.Users.IgnoreQueryFilters().Where(u => u.Id == userId).Select(u => u.ActiveSessionId).FirstOrDefaultAsync(ct);

    /// <summary>The answer for a device that was signed out by another one. The apps look at SessionReplaced.</summary>
    public static Result<TokenResponse> Replaced() => new()
    {
        Succeeded = false,
        Messages = [SessionReplacedMessage],
        Data = new TokenResponse { SessionReplaced = true },
    };

    private async Task<string> GenerateJwtAsync(ApplicationUser user, Guid session)
    {
        var claims = (await GetClaimsAsync(user)).Append(new Claim(SessionClaim, session.ToString()));
        return GenerateEncryptedToken(GetSigningCredentials(), claims);
    }

    private async Task<IEnumerable<Claim>> GetClaimsAsync(ApplicationUser user)
    {
        var userClaims = await _userManager.GetClaimsAsync(user);
        var roles = await _userManager.GetRolesAsync(user);
        var rolePermissions = new List<Claim>();

        foreach (var role in roles)
        {
            rolePermissions.Add(new Claim(ClaimTypes.Role, role));
        }


        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Email, user.Email ?? string.Empty),
            new(ClaimTypes.Name, user.FirstName ?? string.Empty),
            new(ClaimTypes.Surname, user.LastName ?? string.Empty),
            new(ClaimTypes.MobilePhone, user.PhoneNumber ?? string.Empty),
        }
        .Union(userClaims)
        .Union(rolePermissions);

        return claims;
    }

    private static string GenerateRefreshToken()
    {
        var randomNumber = new byte[32];
        using var rng = RandomNumberGenerator.Create();
        rng.GetBytes(randomNumber);
        return Convert.ToBase64String(randomNumber);
    }

    /// <summary>Access tokens are short-lived; clients renew them with the refresh token.</summary>
    private static readonly TimeSpan AccessTokenLifetime = TimeSpan.FromHours(1);
    private static readonly TimeSpan RefreshTokenLifetime = TimeSpan.FromDays(30);

    private static string GenerateEncryptedToken(SigningCredentials signingCredentials, IEnumerable<Claim> claims)
    {
        var token = new JwtSecurityToken(
           claims: claims,
           expires: DateTime.UtcNow.Add(AccessTokenLifetime),
           signingCredentials: signingCredentials);

        var tokenHandler = new JwtSecurityTokenHandler();
        var encryptedToken = tokenHandler.WriteToken(token);

        return encryptedToken;
    }

    private ClaimsPrincipal GetPrincipalFromExpiredToken(string token)
    {
        var tokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_appConfig.Secret)),
            ValidateIssuer = false,
            ValidateAudience = false,
            RoleClaimType = ClaimTypes.Role,
            ClockSkew = TimeSpan.Zero,
            ValidateLifetime = false
        };
        var tokenHandler = new JwtSecurityTokenHandler();
        var principal = tokenHandler.ValidateToken(token, tokenValidationParameters, out var securityToken);

        if (securityToken is not JwtSecurityToken jwtSecurityToken || !jwtSecurityToken.Header.Alg.Equals(SecurityAlgorithms.HmacSha256,
            StringComparison.InvariantCultureIgnoreCase))
        {
            throw new SecurityTokenException(_localizer[MessageConstants.InvalidToken]);
        }

        return principal;
    }

    private SigningCredentials GetSigningCredentials()
    {
        var secret = Encoding.UTF8.GetBytes(_appConfig.Secret);
        return new SigningCredentials(new SymmetricSecurityKey(secret), SecurityAlgorithms.HmacSha256);
    }

    private async Task<UserLoginDeviceHistory> SaveClientInfoAsync(Guid userId, UserDeviceInfo tokenRequest)
    {
        var newLoginInfo = new UserLoginDeviceHistory
        {
            UserId = userId,
            Browser = tokenRequest.Browser,
            DeviceName = tokenRequest.Device,
            DeviceType = tokenRequest.DeviceType,
            DateTime = DateTime.UtcNow
        };

        await _dbContext.UserLoginDeviceHistories.AddAsync(newLoginInfo);
        await _dbContext.SaveChangesAsync();

        return newLoginInfo;
    }

    public async Task<Result<TokenResponse>> RemoveLoginDevice(RemoveLoginDeviceRequest model)
    {
        var records = _dbContext.UserLoginDeviceHistories.Where(e => e.UserId.ToString() == model.UserId && e.Id == model.LoginDeviceId);
        _dbContext.UserLoginDeviceHistories.RemoveRange(records);
        await _dbContext.SaveChangesAsync();

        var response = new TokenResponse { Token = null, RefreshToken = null, RefreshTokenExpiryTime = DateTime.UtcNow.AddDays(-1) };

        return await Result<TokenResponse>.SuccessAsync(response);
    }

    public async Task<Result<TokenResponse>> LoginWithWindows(UserPrincipal domainUser, UserDeviceInfo deviceInfo)
    {
        if (domainUser != null)
        {
            var provider = UserLoginTypeConstants.Windows;
            var providerUserId = domainUser.Sid.ToString();

            var user = await _userManager.FindByLoginAsync(provider, providerUserId);

            user ??= await RegisterUser(domainUser, provider, providerUserId);

            var retMsg = "";
            if (user == null)
                retMsg = _localizer[MessageConstants.UserNotFound];
            else
            {
                if (user.IsDeleted)
                    retMsg = _localizer[MessageConstants.AccountDeleted];

                if (!user.IsActive)
                    retMsg = _localizer[MessageConstants.AccountDeactivated];

                if (await _userManager.GetLockoutEndDateAsync(user) >= DateTime.UtcNow)
                {
                    retMsg = _localizer[MessageConstants.AccountBlocked];
                }
            }

            if (!string.IsNullOrEmpty(retMsg))
            {
                return await Result<TokenResponse>.FailAsync(retMsg);
            }

            return await OpenSessionAsync(user, deviceInfo);
        }

        return await Result<TokenResponse>.FailAsync(_localizer[MessageConstants.ActiveDirectoryServiceNotFound]);
    }

    private async Task<ApplicationUser> RegisterUser(UserPrincipal dUser, string provider, string providerUserId)
    {
        var registerRequest = new RegisterRequest()
        {
            UserLoginType = UserLoginTypeConstants.Windows
        };

        if (dUser?.GivenName != null) registerRequest.FirstName = dUser.GivenName;
        if (dUser?.Surname != null) registerRequest.LastName = dUser.Surname;
        if (dUser?.EmailAddress != null) registerRequest.Email = dUser.EmailAddress;

        var result = await _userService.RegisterUser(registerRequest);

        if (result.Succeeded)
        {
            var user = await _userManager.FindByIdAsync(result.Data.Id.ToString());
            if (user != null)
            {
                await _userManager.AddLoginAsync(user, new UserLoginInfo(provider, providerUserId, provider));
                await _userManager.AddToRoleAsync(user, RoleConstants.User);

                return user;
            }
        }
        return null;
    }
}