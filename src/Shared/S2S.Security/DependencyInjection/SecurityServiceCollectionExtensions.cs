using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using S2S.Security.Password;
using S2S.Security.Signatures;
using S2S.Security.Tokens;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection.Extensions;
using S2S.Security.Authorization;

namespace S2S.Security.DependencyInjection;

public static class SecurityServiceCollectionExtensions
{
    // Kết hợp quyền thao tác và quyền sở hữu để endpoint có thể áp cả hai lớp kiểm tra.
    public static IServiceCollection AddS2SSecurity(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<JwtOptions>(configuration.GetSection("Jwt"));
        services.AddSingleton<IPasswordHasher, Pbkdf2PasswordHasher>();
        services.AddSingleton<IHmacSignatureService, HmacSignatureService>();
        services.AddSingleton<IJwtTokenService, JwtTokenService>();
        services.AddAuthorization(options => options.AddPolicy(ResourceOwnerHandler.PolicyName,
            policy => policy.RequireAuthenticatedUser().AddRequirements(new ResourceOwnerRequirement())));
        services.Replace(ServiceDescriptor.Singleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAuthorizationHandler, PermissionHandler>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAuthorizationHandler, ResourceOwnerHandler>());
        return services;
    }
}
