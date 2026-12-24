using System.Security.Claims;
using System.Text;
using Byohar.Application.Configurations;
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
            });

        return services;
    }
}
