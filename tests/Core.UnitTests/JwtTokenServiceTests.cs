using System.IdentityModel.Tokens.Jwt;
using Microsoft.Extensions.Options;
using S2S.Security.Tokens;
using S2S.SharedKernel.Enums;

namespace Core.UnitTests;

public sealed class JwtTokenServiceTests
{
    [Fact]
    public void CreateToken_IncludesCurrentTokenVersion()
    {
        var service = new JwtTokenService(Options.Create(new JwtOptions
        {
            Secret = "unit-test-secret-that-is-at-least-thirty-two-characters",
            AccessTokenMinutes = 10
        }));

        var token = service.CreateToken(
            Guid.NewGuid(),
            "publisher@example.com",
            SystemRole.Publisher,
            4,
            new HashSet<string> { "reports.publisher" });
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(token.AccessToken);

        Assert.Equal("4", jwt.Claims.Single(claim => claim.Type == "token_version").Value);
        Assert.NotEmpty(token.RefreshToken);
    }
}
