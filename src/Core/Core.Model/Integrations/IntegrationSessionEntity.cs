using S2S.SharedKernel.Attributes;
using S2S.SharedKernel.Entities;
using S2S.SharedKernel.Enums;

namespace S2S.Core.Model.Integrations;

// Chụp cấu hình hoa hồng theo phiên để kết quả thử không đổi khi chiến dịch được chỉnh sửa.
[TableName("integration_test_sessions")]
public sealed class IntegrationSessionEntity : BaseEntity<Guid>
{
    public Guid CampaignId { get; set; }
    public string IdempotencyKey { get; set; } = "";
    public string ApiKeyHash { get; set; } = "";
    public string Secret { get; set; } = "";
    public int ExpiryMinutes { get; set; }
    public DateTime ExpiresAt { get; set; }
    public bool Revoked { get; set; }
    public CommissionType CommissionType { get; set; }
    public decimal CommissionValue { get; set; }
}

public sealed class SandboxOrderRow
{
    public Guid Id { get; set; }
    public string PayloadHash { get; set; } = "";
    public decimal CommissionAmount { get; set; }
    public string Currency { get; set; } = "";
}
