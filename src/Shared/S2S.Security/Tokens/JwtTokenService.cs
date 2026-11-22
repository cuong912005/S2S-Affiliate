using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using S2S.SharedKernel.Enums;

namespace S2S.Security.Tokens;

public sealed class JwtTokenService(IOptions<JwtOptions> options) : IJwtTokenService
{
    // Chụp bộ quyền và phiên bản tài khoản trong JWT để mọi dịch vụ dùng cùng danh tính phiên.
    public TokenResult CreateToken(Guid userId, string email, SystemRole role, int tokenVersion, IReadOnlySet<string> permissions)
    {
        var jwtOptions = options.Value;
        var expiresAt = DateTime.UtcNow.AddMinutes(jwtOptions.AccessTokenMinutes);
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new(ClaimTypes.NameIdentifier, userId.ToString()),
            new(ClaimTypes.Email, email),
            new(ClaimTypes.Role, role.ToString()),
            new("role", role.ToString()),
            new("token_version", tokenVersion.ToString(System.Globalization.CultureInfo.InvariantCulture))
        };

        claims.AddRange(permissions.Select(permission => new Claim("permission", permission)));

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.Secret));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            jwtOptions.Issuer,
            jwtOptions.Audience,
            claims,
            expires: expiresAt,
            signingCredentials: credentials);

        return new TokenResult(
            new JwtSecurityTokenHandler().WriteToken(token),
            CreateRefreshToken(),
            expiresAt);
    }

    // Dùng dữ liệu ngẫu nhiên độc lập JWT để refresh token không suy ra từ thông tin người dùng.
    private static string CreateRefreshToken()
    {
        return Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
    }
}
