using S2S.SharedKernel.Attributes;
using S2S.SharedKernel.Entities;
using S2S.SharedKernel.Enums;

namespace S2S.Core.Model.Conversions;

[TableName("conversions")]
[ReadViewName("vw_core_conversions")]
public sealed class ConversionEntity : BaseEntity<Guid>
{
    [ForeignKeyField("conversion_types", "id")]
    [IndexField(Name = "idx_conversions_conversion_type")]
    public Guid? ConversionTypeId { get; set; }

    [ForeignKeyField("products", "id")]
    [IndexField(Name = "idx_conversions_product")]
    public Guid? ProductId { get; set; }

    [ForeignKeyField("clicks", "id")]
    public Guid? ClickId { get; set; }

    [RequiredField]
    [ForeignKeyField("campaigns", "id")]
    [IndexField(Name = "idx_conversions_campaign")]
    public Guid CampaignId { get; set; }

    [ForeignKeyField("users", "id")]
    [IndexField(Name = "idx_conversions_publisher")]
    public Guid? PublisherId { get; set; }

    [RequiredField]
    [MaxLengthField(120)]
    public string OrderId { get; set; } = string.Empty;

    [MaxLengthField(100)]
    public string? ProductSku { get; set; }

    [MaxLengthField(250)]
    public string? ProductName { get; set; }

    [RequiredField]
    public int Quantity { get; set; } = 1;

    public decimal? UnitPrice { get; set; }

    [RequiredField]
    public decimal OrderAmount { get; set; }

    [RequiredField]
    [MaxLengthField(10)]
    public string Currency { get; set; } = "VND";

    [RequiredField]
    public decimal CommissionAmount { get; set; }

    [RequiredField]
    public decimal RefundedAmount { get; set; }

    public decimal FraudScore { get; set; }

    public Guid? FraudEvaluationId { get; set; }

    public DateTime? FraudEvaluatedAt { get; set; }

    [RequiredField]
    public ConversionStatus Status { get; set; } = ConversionStatus.Pending;

    [RequiredField]
    public DateTime ConvertedAt { get; set; }

    public string? MetadataJson { get; set; }

    // Dấu vân tay bất biến của dữ liệu đầu vào đã chấp nhận, độc lập với các lần duyệt hoặc hoàn tiền sau đó.
    [MaxLengthField(64)]
    public string? PostbackPayloadHash { get; set; }

    [MaxLengthField(500)]
    public string? ApprovalNote { get; set; }

    [MaxLengthField(500)]
    public string? RejectionReason { get; set; }

    public Guid? ReviewedBy { get; set; }

    public DateTime? ReviewedAt { get; set; }

    [MaxLengthField(500)]
    public string? LastChangeReason { get; set; }

    public void TransitionTo(ConversionStatus targetStatus)
    {
        ConversionState.For(Status).TransitionTo(targetStatus);
        Status = targetStatus;
    }

    // Chỉ khôi phục đơn bị từ chối hoặc gian lận để quay lại quy trình xét duyệt.
    public void Reopen()
    {
        if (Status is not (ConversionStatus.Rejected or ConversionStatus.Fraud))
            throw S2S.SharedKernel.Exceptions.DomainException.Conflict("conversion_not_reopenable", "Chi mo lai don bi tu choi hoac gian lan.");
        Status = ConversionStatus.Pending;
        RejectionReason = null;
        ApprovalNote = null;
    }

    public void AdjustRevenue(decimal revenue)
    {
        ConversionState.For(Status).EnsureAmountsCanBeAdjusted();
        if (revenue < 0)
        {
            throw new S2S.SharedKernel.Exceptions.DomainException("invalid_revenue", "Doanh thu hoa hong khong duoc am.");
        }

        CommissionAmount = revenue;
    }

    public void AdjustSaleAmount(decimal saleAmount)
    {
        ConversionState.For(Status).EnsureAmountsCanBeAdjusted();
        if (saleAmount <= 0)
        {
            throw new S2S.SharedKernel.Exceptions.DomainException("invalid_sale_amount", "Gia tri don hang phai lon hon 0.");
        }

        OrderAmount = saleAmount;
    }

    // Giảm hoa hồng theo tỷ lệ hoàn tiền để phần còn lại phản ánh giá trị đơn thực giữ lại.
    public void Refund(decimal refundAmount)
    {
        ConversionState.For(Status).EnsureCanRefund();
        if (refundAmount <= 0 || refundAmount > OrderAmount)
        {
            throw new S2S.SharedKernel.Exceptions.DomainException("invalid_refund_amount", "So tien hoan phai lon hon 0 va khong vuot qua gia tri don hang con lai.");
        }

        var orderAmountBeforeRefund = OrderAmount;
        var remainingAmount = orderAmountBeforeRefund - refundAmount;
        CommissionAmount = orderAmountBeforeRefund == 0
            ? 0
            : Math.Round(CommissionAmount * remainingAmount / orderAmountBeforeRefund, 2, MidpointRounding.AwayFromZero);
        OrderAmount = remainingAmount;
        RefundedAmount += refundAmount;
        TransitionTo(remainingAmount == 0 ? ConversionStatus.Refunded : ConversionStatus.PartiallyRefunded);
    }
}
