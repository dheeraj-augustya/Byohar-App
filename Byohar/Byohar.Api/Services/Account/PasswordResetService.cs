using Byohar.Application.Interfaces.Email;
using Byohar.Application.Models.Email;
using Byohar.Domain.Entities.Identity;
using Byohar.Shared.Wrapper;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Byohar.Api.Services.Account;

public record ForgotPasswordCodeRequest(string Email);

public record ResetPasswordWithCodeRequest(string Email, string Code, string NewPassword);

/// <summary>
/// "Forgot password" for wedding owners: a 6-digit code by email, typed into the app.
/// A code (not a link) works the same in the Android app and on the web, and needs no
/// deep-link setup. Codes come from Identity's email token provider: they last about
/// 10 minutes and stop working once the password changes (the security stamp rotates).
/// Wrong codes count as failed sign-ins, so the normal lockout stops guessing.
/// </summary>
public class PasswordResetService
{
    private const string Purpose = "OwnerPasswordReset";
    private const string BadCode = "That code is wrong or has expired. Ask for a new one.";

    private readonly UserManager<ApplicationUser> _users;
    private readonly IEmailSender _email;
    private readonly EmailSettings _emailSettings;
    private readonly IWebHostEnvironment _env;
    private readonly ILogger<PasswordResetService> _log;

    public PasswordResetService(UserManager<ApplicationUser> users, IEmailSender email,
        IOptions<EmailSettings> emailSettings, IWebHostEnvironment env, ILogger<PasswordResetService> log)
    {
        _users = users;
        _email = email;
        _emailSettings = emailSettings.Value;
        _env = env;
        _log = log;
    }

    /// <summary>Always answers the same way, so it can't be used to find out who has an account.</summary>
    public async Task<Byohar.Shared.Wrapper.IResult> SendCodeAsync(ForgotPasswordCodeRequest request)
    {
        const string sent = "If an account uses that email, we've sent it a 6-digit code. The code works for about 10 minutes.";
        var email = request?.Email?.Trim();
        if (string.IsNullOrEmpty(email))
            return await Result.FailAsync("Enter your email.");

        var user = await FindAsync(email);
        if (user == null || !user.IsActive)
            return await Result.SuccessAsync(sent);

        var code = await _users.GenerateUserTokenAsync(user, TokenOptions.DefaultEmailProvider, Purpose);

        if (string.IsNullOrWhiteSpace(_emailSettings.SmtpServer))
        {
            // No mail server configured. On a developer machine, show the code in the API
            // log so the flow can be tested; anywhere else this is a setup mistake.
            if (_env.IsDevelopment())
                _log.LogWarning("EmailSettings missing: password reset code for {Email} is {Code}", user.Email, code);
            else
                _log.LogError("EmailSettings missing: cannot send password reset code to user {UserId}", user.Id);
            return await Result.SuccessAsync(sent);
        }

        _email.SendEmail(new EmailMessage
        {
            To = user.Email,
            Subject = $"Your Shagun code: {code}",
            Body = $"""
                <p>Hi {System.Net.WebUtility.HtmlEncode(user.FirstName)},</p>
                <p>Use this code to set a new Shagun password:</p>
                <p style="font-size:28px;font-weight:bold;letter-spacing:6px">{code}</p>
                <p>It works for about 10 minutes. If you didn't ask for it, ignore this email; your password stays the same.</p>
                """
        });
        return await Result.SuccessAsync(sent);
    }

    public async Task<Byohar.Shared.Wrapper.IResult> ResetAsync(ResetPasswordWithCodeRequest request)
    {
        var email = request?.Email?.Trim();
        var code = request?.Code?.Trim();
        if (string.IsNullOrEmpty(email) || string.IsNullOrEmpty(code) || string.IsNullOrEmpty(request.NewPassword))
            return await Result.FailAsync("Enter your email, the code and a new password.");

        var user = await FindAsync(email);
        if (user == null || !user.IsActive)
            return await Result.FailAsync(BadCode);

        if (await _users.IsLockedOutAsync(user))
            return await Result.FailAsync("Too many wrong tries. Wait a few minutes, then ask for a new code.");

        if (!await _users.VerifyUserTokenAsync(user, TokenOptions.DefaultEmailProvider, Purpose, code))
        {
            await _users.AccessFailedAsync(user);
            return await Result.FailAsync(BadCode);
        }

        // ResetPasswordAsync applies the password rules and rotates the security stamp,
        // which also makes this code single-use.
        var resetToken = await _users.GeneratePasswordResetTokenAsync(user);
        var result = await _users.ResetPasswordAsync(user, resetToken, request.NewPassword);
        if (!result.Succeeded)
            return await Result.FailAsync(result.Errors.Select(e => e.Description).ToList());

        // Sign out every other device that was using the old password.
        user.RefreshToken = null;
        user.RefreshTokenExpiryTime = DateTime.UtcNow.AddDays(-1);
        await _users.ResetAccessFailedCountAsync(user);
        await _users.UpdateAsync(user);

        _log.LogInformation("Password reset with email code for user {UserId}", user.Id);
        return await Result.SuccessAsync("Password changed. Sign in with your new password.");
    }

    private Task<ApplicationUser> FindAsync(string email) =>
        _users.Users.FirstOrDefaultAsync(u => u.Email == email && !u.IsDeleted);
}
