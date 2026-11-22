using System.Globalization;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using S2S.Security.Tokens;

namespace S2S.Security.Authentication;

public static class JwtAuthenticationExtensions
{
    // Ngoài chữ ký và hạn JWT, kiểm token version để việc thu hồi phiên có hiệu lực ngay.
    public static IServiceCollection AddS2SJwtAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        var jwtOptions = configuration.GetSection("Jwt").Get<JwtOptions>() ?? new JwtOptions();
        services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    ValidIssuer = jwtOptions.Issuer,
                    ValidAudience = jwtOptions.Audience,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.Secret)),
                    ClockSkew = TimeSpan.FromSeconds(30)
                };
                options.Events = new JwtBearerEvents
                {
                    OnMessageReceived = context =>
                    {
                        var accessToken = context.Request.Query["access_token"];
                        if (!string.IsNullOrWhiteSpace(accessToken)
                            && context.HttpContext.Request.Path.StartsWithSegments("/notifications/hubs/notifications"))
                        {
                            context.Token = accessToken;
                        }

                        if (!string.IsNullOrWhiteSpace(accessToken)
                            && context.HttpContext.Request.Path.StartsWithSegments("/hubs/notifications"))
                        {
                            context.Token = accessToken;
                        }

                        return Task.CompletedTask;
                    },
                    OnTokenValidated = async context =>
                    {
                        var userId = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
                        var versionValue = context.Principal?.FindFirstValue("token_version");
                        if (!Guid.TryParse(userId, out var parsedUserId)
                            || !int.TryParse(versionValue, CultureInfo.InvariantCulture, out var tokenVersion))
                        {
                            context.Fail("Token khong co token version hop le.");
                            return;
                        }

                        var validator = context.HttpContext.RequestServices.GetService<ITokenVersionValidator>();
                        if (validator is not null && !await validator.IsCurrentAsync(parsedUserId, tokenVersion, context.HttpContext.RequestAborted))
                        {
                            context.Fail("Token da bi thu hoi.");
                        }
                    }
                };
            });

        return services;
    }
}
