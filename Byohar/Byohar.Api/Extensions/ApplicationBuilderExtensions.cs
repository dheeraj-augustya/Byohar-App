using System.Security.Claims;
using System.Text;
using Byohar.Application.Configurations;
using Byohar.Infrastructure.Services.Identity;
using Byohar.Persistance.Contexts;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

namespace Byohar.Api.Extensions;

public static class ApplicationBuilderExtensions
{
    /// <summary>Stops the API at start-up, instead of letting every sign-in fail (or be forged) later.</summary>
    internal static void CheckSecret(AppConfiguration config)
    {
        if (Encoding.UTF8.GetByteCount(config.Secret ?? string.Empty) < 32)
            throw new InvalidOperationException("JWTSettings:Secret must be a random text of at least 32 characters.");
    }

    private const string SessionReplaced = "SessionReplaced";

    internal static IServiceCollection AddJwtAuthentication(
           this IServiceCollection services, AppConfiguration config)
    {
        CheckSecret(config);
        var key = Encoding.UTF8.GetBytes(config.Secret);

        services.AddAuthentication(authentication =>
            {
                authentication.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
                authentication.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
            })
            .AddJwtBearer(bearer =>
            {
                bearer.RequireHttpsMetadata = false;
                bearer.SaveToken = true;
                bearer.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(key),
                    ValidateIssuer = false,
                    ValidateAudience = false,
                    RoleClaimType = ClaimTypes.Role,
                    ClockSkew = TimeSpan.Zero
                };
                bearer.Events = new JwtBearerEvents
                {
                    // One active device per account: a token of an older sign-in stops at once, not when it expires.
                    // Read from the database each time (one row by key), so no server ever goes by an old answer.
                    OnTokenValidated = async context =>
                    {
                        if (!Guid.TryParse(context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return;
                        var db = context.HttpContext.RequestServices.GetRequiredService<ApplicationDbContext>();
                        var active = await IdentityService.ActiveSessionAsync(db, userId, context.HttpContext.RequestAborted);
                        if (!IdentityService.IsReplaced(IdentityService.SessionOf(context.Principal!), active)) return;
                        context.HttpContext.Items[SessionReplaced] = true;
                        context.Fail(IdentityService.SessionReplacedMessage);
                    },
                    // Tells the app why, so it can say so instead of "session expired".
                    OnChallenge = async context =>
                    {
                        if (!context.HttpContext.Items.ContainsKey(SessionReplaced)) return;
                        context.HandleResponse();
                        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        await context.Response.WriteAsJsonAsync(IdentityService.Replaced(), context.HttpContext.RequestAborted);
                    }
                };
            });

        return services;
    }
}
