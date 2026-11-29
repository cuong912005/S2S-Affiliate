using System.Text.Json;
using S2S.Contracts.Auth;
using S2S.SharedKernel.Enums;

namespace Core.UnitTests;

public sealed class PublicUiEnumContractTests
{
    [Fact]
    public void CurrentUserExposesPublisherRoleUsedByUiNavigation()
    {
        var user = new CurrentUserResponse(Guid.NewGuid(), "publisher@example.com", SystemRole.Publisher,
            new HashSet<string> { "publisher-conversions.read" });
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        using var json = JsonDocument.Parse(JsonSerializer.Serialize(user, options));

        Assert.Equal("Publisher", json.RootElement.GetProperty("role").GetString());
        Assert.Equal("publisher-conversions.read", json.RootElement.GetProperty("permissions")[0].GetString());
    }

    [Theory]
    [InlineData(typeof(SystemRole), 2, "Advertiser")]
    [InlineData(typeof(UserStatus), 1, "Active")]
    [InlineData(typeof(CampaignStatus), 2, "Active")]
    [InlineData(typeof(CommissionType), 1, "Percent")]
    [InlineData(typeof(TrackingLinkStatus), 2, "Disabled")]
    [InlineData(typeof(InvoiceStatus), 2, "Issued")]
    public void UiNamesAndLegacyNumericValuesRoundTrip(Type enumType, int numericValue, string name)
    {
        var expected = Enum.ToObject(enumType, numericValue);

        Assert.Equal($"\"{name}\"", JsonSerializer.Serialize(expected, enumType));
        Assert.Equal(expected, JsonSerializer.Deserialize($"\"{name}\"", enumType));
        Assert.Equal(expected, JsonSerializer.Deserialize(numericValue.ToString(), enumType));
    }
}
