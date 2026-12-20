using Byohar.Api.Services.Account;
using Byohar.Application.Interfaces.Identity;
using Byohar.Application.Requests.Identity;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Byohar.Api.Controllers.Identity;

[Route("api/[controller]")]
[ApiController]
public class OwnerAuthController : ControllerBase
{
    private readonly IOwnerAuthService _ownerAuthService;

    public OwnerAuthController(IOwnerAuthService ownerAuthService)
    {
        _ownerAuthService = ownerAuthService;
    }

    [HttpPost("register")]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("auth")]
    public async Task<IActionResult> Register(OwnerRegisterRequest request)
    {
        var response = await _ownerAuthService.RegisterOwnerAsync(request);

        return Ok(response);
    }

    /// <summary>
    /// Permanently deletes the owner's account and wedding. Public (email + password),
    /// so the same call serves the app's Account screen and the delete-account web page
    /// that Google Play requires. Limited like login: 10 tries a minute per IP.
    /// </summary>
    [HttpPost("delete-account")]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("auth")]
    public async Task<IActionResult> DeleteAccount(DeleteAccountRequest request,
        [FromServices] AccountDeletionService deletion, CancellationToken ct)
    {
        return Ok(await deletion.DeleteAsync(request, ct));
    }

    /// <summary>Forgot password, step 1: emails a 6-digit code (same answer whether or not the email exists).</summary>
    [HttpPost("forgot-password")]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("auth")]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordCodeRequest request,
        [FromServices] PasswordResetService reset)
    {
        return Ok(await reset.SendCodeAsync(request));
    }

    /// <summary>Forgot password, step 2: email + code + new password. Signs out other devices.</summary>
    [HttpPost("reset-password")]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("auth")]
    public async Task<IActionResult> ResetPassword(ResetPasswordWithCodeRequest request,
        [FromServices] PasswordResetService reset)
    {
        return Ok(await reset.ResetAsync(request));
    }
}
