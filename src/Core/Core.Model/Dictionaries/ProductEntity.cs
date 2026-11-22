using S2S.SharedKernel.Attributes;
using S2S.SharedKernel.Entities;

namespace S2S.Core.Model.Dictionaries;

// SKU thuộc phạm vi Advertiser; một mã giống nhau giữa hai nhà bán không phải cùng sản phẩm.
[TableName("products")]
[ReadViewName("vw_dictionary_products")]
public sealed class ProductEntity : BaseEntity<Guid>
{
    [RequiredField]
    [ForeignKeyField("users", "id")]
    [IndexField(Name = "idx_products_advertiser")]
    public Guid AdvertiserId { get; set; }

    [RequiredField]
    [MaxLengthField(100)]
    public string Sku { get; set; } = string.Empty;

    [RequiredField]
    [MaxLengthField(250)]
    public string Name { get; set; } = string.Empty;

    [MaxLengthField(2000)]
    public string? Description { get; set; }

    [MaxLengthField(150)]
    public string? Category { get; set; }

    [RequiredField]
    public decimal UnitPrice { get; set; }

    [RequiredField]
    [MaxLengthField(10)]
    public string Currency { get; set; } = "VND";

    [MaxLengthField(1000)]
    public string? ImageUrl { get; set; }

    [MaxLengthField(1000)]
    public string? ProductUrl { get; set; }

    [RequiredField]
    public bool IsActive { get; set; } = true;
}
