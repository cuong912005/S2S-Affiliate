using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using S2S.Security.Authorization;
using S2S.Security.DependencyInjection;
using S2S.SharedKernel.Enums;

namespace Core.UnitTests;

public sealed class AuthorizationPolicyTests
{
    private static ServiceProvider Services()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddS2SSecurity(new ConfigurationBuilder().Build());
        return services.BuildServiceProvider();
    }

    private static ClaimsPrincipal Principal(bool authenticated, string role, Guid id, params string[] permissions) =>
        new(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, id.ToString()), new Claim(ClaimTypes.Role, role) }
            .Concat(permissions.Select(permission => new Claim("permission", permission))), authenticated ? "test" : null));

    [Theory]
    [InlineData(false, "campaigns.read", false)]
    [InlineData(true, "campaigns.read", true)]
    [InlineData(true, "campaigns.read.extra", false)]
    [InlineData(true, "CAMPAIGNS.READ", false)]
    [InlineData(true, "campaigns.*", false)]
    public async Task PermissionPolicy_RequiresAuthenticatedExactClaim(bool authenticated, string claim, bool expected)
    {
        using var services = Services();
        var result = await services.GetRequiredService<IAuthorizationService>().AuthorizeAsync(
            Principal(authenticated, "Admin", Guid.NewGuid(), claim), null, PermissionPolicyProvider.PolicyName("campaigns.read"));
        Assert.Equal(expected, result.Succeeded);
    }

    [Fact]
    public async Task AdminRoleWithoutPermission_DoesNotBypassHandler()
    {
        using var services = Services();
        Assert.False((await services.GetRequiredService<IAuthorizationService>().AuthorizeAsync(
            Principal(true, "Admin", Guid.NewGuid()), null, PermissionPolicyProvider.PolicyName("invoices.mark-paid"))).Succeeded);
    }

    [Fact]
    public async Task MultipleAttributes_CombineAsAnd_AndNamedPoliciesArePreserved()
    {
        using var services = Services();
        var provider = services.GetRequiredService<IAuthorizationPolicyProvider>();
        var combined = await AuthorizationPolicy.CombineAsync(provider,
            [new AuthorizePermissionAttribute("campaigns.read"), new AuthorizePermissionAttribute("campaigns.delete")]);
        var principal = Principal(true, "Advertiser", Guid.NewGuid(), "campaigns.read");
        Assert.False((await services.GetRequiredService<IAuthorizationService>().AuthorizeAsync(principal, null, combined!)).Succeeded);
        Assert.NotNull(await provider.GetPolicyAsync(ResourceOwnerHandler.PolicyName));
        Assert.Null(await provider.GetPolicyAsync("unknown-policy"));
    }

    [Theory]
    [InlineData("Publisher", true, true)]
    [InlineData("Publisher", false, false)]
    [InlineData("Advertiser", true, false)]
    [InlineData("Admin", false, true)]
    public async Task OwnershipPolicy_RequiresOwnerRoleOrAdmin(string role, bool sameOwner, bool expected)
    {
        using var services = Services();
        var owner = Guid.NewGuid();
        var result = await services.GetRequiredService<IAuthorizationService>().AuthorizeAsync(
            Principal(true, role, sameOwner ? owner : Guid.NewGuid()), new OwnedResource(owner, SystemRole.Publisher), ResourceOwnerHandler.PolicyName);
        Assert.Equal(expected, result.Succeeded);
    }
}
