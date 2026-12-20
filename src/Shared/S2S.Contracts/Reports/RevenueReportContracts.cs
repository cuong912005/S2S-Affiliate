namespace S2S.Contracts.Reports;

public sealed record RevenueGridRequest(
    ReportRangeRequest Range,
    string GroupBy = "campaign",
    string? Campaign = null,
    string? Publisher = null,
    string? Advertiser = null,
    string? Order = null,
    string? Product = null,
    string? Currency = null,
    int? Status = null,
    Guid? ConversionId = null,
    string? ProductKey = null,
    bool WithoutPublisher = false,
    string SortBy = "revenue",
    bool Descending = true,
    int PageIndex = 1,
    int PageSize = 50);

public sealed class RevenueGridRow
{
    public string Key { get; set; } = "";
    public Guid? CampaignId { get; set; }
    public string? CampaignCode { get; set; }
    public string? CampaignName { get; set; }
    public Guid? PublisherId { get; set; }
    public string? PublisherName { get; set; }
    public Guid? AdvertiserId { get; set; }
    public string? AdvertiserName { get; set; }
    public Guid? ConversionId { get; set; }
    public string? OrderId { get; set; }
    public DateTime? ConvertedAt { get; set; }
    public int? ConversionStatus { get; set; }
    public Guid? LineId { get; set; }
    public bool IsPlaceholder { get; set; }
    public string? ProductKey { get; set; }
    public Guid? ProductId { get; set; }
    public string? Sku { get; set; }
    public string? ProductName { get; set; }
    public string? Category { get; set; }
    public string? ItemCurrency { get; set; }
    public decimal? UnitPrice { get; set; }
    public decimal? DiscountAmount { get; set; }
    public decimal? LineAmount { get; set; }
    public string Currency { get; set; } = "";
    public long Orders { get; set; }
    public long RecognizedOrders { get; set; }
    public long Quantity { get; set; }
    public decimal OrderAmount { get; set; }
    public decimal RefundedAmount { get; set; }
    public decimal Revenue { get; set; }
    public decimal Commission { get; set; }
}

public sealed class RevenueGridTotal
{
    public string Currency { get; set; } = "";
    public long Orders { get; set; }
    public long RecognizedOrders { get; set; }
    public long Quantity { get; set; }
    public decimal OrderAmount { get; set; }
    public decimal RefundedAmount { get; set; }
    public decimal Revenue { get; set; }
    public decimal Commission { get; set; }
    public long Rows { get; set; }
    public DateTime ProjectedAt { get; set; }
}

public sealed record RevenueGridView(
    IReadOnlyList<RevenueGridRow> Items,
    long TotalRows,
    IReadOnlyList<RevenueGridTotal> Totals,
    DateTime? LatestProjectedAt);
