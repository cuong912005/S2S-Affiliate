namespace S2S.Core.Model.Audit;

// Giữ mã hành động ổn định để bộ lọc lịch sử và consumer hiểu cùng loại thay đổi.
public static class AuditActions
{
    public const string Create = "create";
    public const string Update = "update";
    public const string Delete = "delete";
    public const string Approve = "approve";
    public const string Reject = "reject";
    public const string Activate = "activate";
    public const string Pause = "pause";
    public const string End = "end";
    public const string ConfigureCommission = "configure-commission";
    public const string Lock = "lock";
    public const string Unlock = "unlock";
    public const string Import = "import";
    public const string Export = "export";
    public const string MarkPaid = "mark-paid";
    public const string Cancel = "cancel";
    public const string MarkFraud = "mark-fraud";
    public const string Refund = "refund";
    public const string AdjustRevenue = "adjust-revenue";
    public const string AdjustSaleAmount = "adjust-sale-amount";
}
