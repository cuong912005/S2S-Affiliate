using System.Text.Json;
using S2S.Contracts.Dictionaries;
using S2S.Contracts.Postbacks;
using S2S.Contracts.Reports;

namespace ContractTests;

public sealed class DictionaryAndConversionContractTests
{
    [Fact]
    public void LegacyPostbackPayload_DeserializesWithoutDictionaryFields()
    {
        const string json = """
            {
              "clickId":"clk-1",
              "orderId":"order-1",
              "orderAmount":120000,
              "currency":"VND",
              "status":"success",
              "convertedAt":"2026-08-28T08:00:00Z",
              "signature":"signature",
              "timestamp":1787904000,
              "metadataJson":null
            }
            """;

        var payload = JsonSerializer.Deserialize<PostbackConversionRequest>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.NotNull(payload);
        Assert.Null(payload.ProductId);
        Assert.Null(payload.ConversionTypeId);
        Assert.Equal(1, payload.Quantity);
    }

    [Fact]
    public void ProductContract_ContainsAdvertiserCatalogDetails()
    {
        var request = new CreateProductRequest(
            "SKU-001", "San pham", "Mo ta", "Thoi trang", 150000, "VND",
            "https://cdn.example.com/product.png", "https://shop.example.com/product", true);

        var json = JsonSerializer.Serialize(request, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.Contains("\"sku\":\"SKU-001\"", json);
        Assert.Contains("\"unitPrice\":150000", json);
        Assert.Contains("\"category\":\"Thoi trang\"", json);
    }

    [Fact]
    public void PostbackPayload_SupportsMultipleProductItems()
    {
        var item = new PostbackProductItemRequest(
            Guid.NewGuid(), "SKU-001", "San pham", "Thoi trang", 2, 150000, 10000, "VND");
        var payload = new PostbackConversionRequest(
            "clk-1", "order-1", 290000, "VND", "success", DateTime.UtcNow,
            "signature", 1787904000, null, Items: [item]);

        var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var restored = JsonSerializer.Deserialize<PostbackConversionRequest>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.NotNull(restored);
        Assert.Single(restored.Items!);
        Assert.Equal(2, restored.Items![0].Quantity);
        Assert.Equal(10000, restored.Items[0].DiscountAmount);
    }

    [Fact]
    public void ProductCategoryReport_ExposesMerchandiseMetrics()
    {
        var report = new ProductCategoryPerformanceView(
            "Thoi trang", "VND", 4, 12, 20, 3_000_000, 200_000, 2_800_000, 56.75m);

        var json = JsonSerializer.Serialize(report, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.Contains("\"uniqueProducts\":4", json);
        Assert.Contains("\"unitsSold\":20", json);
        Assert.Contains("\"revenueShare\":56.75", json);
    }
}
