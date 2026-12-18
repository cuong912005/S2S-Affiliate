using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.StackExchangeRedis;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using S2S.Core.Business.Authentication;
using StackExchange.Redis;

namespace S2S.Core.Management.Api.Authentication;

public static class GoogleOAuthExtensions
{
    // Ràng buộc callback vào origin cấu hình để thông tin đăng nhập không chuyển tới host do client chọn.
    public static IServiceCollection AddGoogleOAuth(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection("OAuth:Google");
        var settings = section.Get<GoogleOAuthOptions>() ?? new();
        services.AddOptions<GoogleOAuthOptions>().Bind(section)
            .Validate(o => !o.Enabled || !string.IsNullOrWhiteSpace(o.ClientId) && !string.IsNullOrWhiteSpace(o.ClientSecret), "Google OAuth requires ClientId and ClientSecret.")
            .Validate(o => GoogleOAuthOptions.ValidBaseUrl(o.PublicBaseUrl) && GoogleOAuthOptions.ValidBaseUrl(o.FrontendBaseUrl), "OAuth base URLs must be HTTPS origins (HTTP is allowed on loopback only).")
            .ValidateOnStart();
        services.AddScoped<GoogleOAuthFlow>();

        services.AddDataProtection().SetApplicationName("S2S.Core.Management.GoogleOAuth");
        if (!string.IsNullOrWhiteSpace(configuration.GetConnectionString("Redis")))
        {
            services.AddOptions<KeyManagementOptions>().Configure<IConnectionMultiplexer>((options, redis) =>
                options.XmlRepository = new RedisXmlRepository(() => redis.GetDatabase(), "oauth:data-protection-keys"));
        }

        if (!settings.Enabled) return services;
        // Sự kiện ticket của trình xử lý gửi phản hồi mà không tạo phiên cookie bên ngoài.
        services.AddAuthentication().AddCookie("OAuthExternal", o => o.Cookie.Name = "s2s.oauth.external")
            .AddOpenIdConnect(GoogleOAuthOptions.Scheme, options =>
            {
                options.SignInScheme = "OAuthExternal";
                options.Authority = "https://accounts.google.com";
                options.ClientId = settings.ClientId;
                options.ClientSecret = settings.ClientSecret;
                // Khai báo endpoint nhận kết quả xác thực từ Google.
                options.CallbackPath = GoogleOAuthOptions.CallbackPath;
                options.ResponseType = OpenIdConnectResponseType.Code;
                options.ResponseMode = OpenIdConnectResponseMode.Query;
                options.UsePkce = true;
                options.SaveTokens = false;
                options.MapInboundClaims = false;
                options.GetClaimsFromUserInfoEndpoint = false;
                options.Scope.Clear();
                options.Scope.Add("openid");
                options.Scope.Add("email");
                options.Scope.Add("profile");
                // Cookie SameSite=Lax hoạt động với yêu cầu GET callback cấp cao nhất, kể cả khi phát triển qua HTTP loopback.
                options.CorrelationCookie.SameSite = SameSiteMode.Lax;
                options.NonceCookie.SameSite = SameSiteMode.Lax;
                var secure = new Uri(settings.PublicBaseUrl).Scheme == "https" ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
                options.CorrelationCookie.SecurePolicy = secure;
                options.NonceCookie.SecurePolicy = secure;
                options.Events = new OpenIdConnectEvents
                {
                    OnRedirectToIdentityProvider = context =>
                    {
                        // Dùng origin công khai từ cấu hình và bỏ qua tiêu đề Host hoặc tiêu đề chuyển tiếp do máy khách kiểm soát.
                        context.ProtocolMessage.RedirectUri = settings.PublicBaseUrl.TrimEnd('/') + GoogleOAuthOptions.CallbackPath;
                        context.ProtocolMessage.Prompt = "select_account";
                        return Task.CompletedTask;
                    },
                    OnAuthorizationCodeReceived = context =>
                    {
                        context.TokenEndpointRequest!.RedirectUri = settings.PublicBaseUrl.TrimEnd('/') + GoogleOAuthOptions.CallbackPath;
                        return Task.CompletedTask;
                    },
                    OnTicketReceived = async context =>
                    {
                        var flow = context.HttpContext.RequestServices.GetRequiredService<GoogleOAuthFlow>();
                        context.HandleResponse();
                        context.Response.Headers.CacheControl = "no-store";
                        context.Response.Headers["Referrer-Policy"] = "no-referrer";
                        if (context.Principal?.FindFirstValue("email_verified") is not { } verified || !bool.TryParse(verified, out var valid) || !valid)
                        {
                            context.Response.Redirect(flow.FrontendRedirect(error: "oauth_email_unverified"));
                            return;
                        }
                        if (context.Properties is null || !context.Properties.Items.TryGetValue("flow", out var raw) || string.IsNullOrEmpty(raw))
                        {
                            context.Response.Redirect(flow.FrontendRedirect(error: "oauth_invalid_request"));
                            return;
                        }
                        var state = flow.Read(raw);
                        var code = await context.HttpContext.RequestServices.GetRequiredService<OAuthBusiness>().IssueTicketAsync(
                            context.Principal.FindFirstValue("sub") ?? "", context.Principal.FindFirstValue("email") ?? "",
                            state.CodeChallenge, state.Link, context.HttpContext.RequestAborted);
                        context.Response.Redirect(flow.FrontendRedirect(code, state.State));
                    },
                    OnRemoteFailure = context =>
                    {
                        var flow = context.HttpContext.RequestServices.GetRequiredService<GoogleOAuthFlow>();
                        context.HandleResponse();
                        context.Response.Headers.CacheControl = "no-store";
                        context.Response.Headers["Referrer-Policy"] = "no-referrer";
                        context.Response.Redirect(flow.FrontendRedirect(error: "oauth_failed"));
                        return Task.CompletedTask;
                    }
                };
            });
        return services;
    }
}
