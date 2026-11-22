using S2S.SharedKernel.Attributes;
using S2S.SharedKernel.Entities;

namespace S2S.Core.Model.Conversions;

// Lưu tên, giá và tiền tệ tại lúc nhận đơn để lịch sử không đổi theo danh mục sản phẩm.
[TableName("conversion_items")]
[ReadViewName("vw_core_conversion_items")]
public sealed class ConversionItemEntity : BaseEntity<Guid>
{
    [RequiredField]
    [ForeignKeyField("conversions", "id")]
    [IndexField(Name = "idx_conversion_items_conversion")]
    public Guid ConversionId { get; set; }

    [ForeignKeyField("products", "id")]
    [IndexField(Name = "idx_conversion_items_product")]
    public Guid? ProductId { get; set; }

    [RequiredField]
    [MaxLengthField(100)]
    public string Sku { get; set; } = string.Empty;

    [RequiredField]
    [MaxLengthField(250)]
    public string ProductName { get; set; } = string.Empty;

    [MaxLengthField(150)]
    public string? Category { get; set; }

    [RequiredField]
    public int Quantity { get; set; }

    [RequiredField]
    public decimal UnitPrice { get; set; }

    [RequiredField]
    public decimal DiscountAmount { get; set; }

    [RequiredField]
    public decimal LineAmount { get; set; }

    [RequiredField]
    [MaxLengthField(10)]
    public string Currency { get; set; } = "VND";
}
