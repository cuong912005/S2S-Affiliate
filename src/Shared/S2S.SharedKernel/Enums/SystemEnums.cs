using System.Text.Json.Serialization;

namespace S2S.SharedKernel.Enums;

// Giá trị enum được dùng trong dữ liệu lưu trữ; đổi số có thể làm đổi nghĩa trạng thái lịch sử.
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SystemRole
{
    Admin = 1,
    Advertiser = 2,
    Publisher = 3
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum UserStatus
{
    Active = 1,
    Locked = 2,
    Deleted = 3
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CampaignStatus
{
    Draft = 1,
    Active = 2,
    Paused = 3,
    Ended = 4
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CommissionType
{
    Percent = 1,
    FixedAmount = 2
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TrackingLinkStatus
{
    Active = 1,
    Disabled = 2
}

public enum ClickStatus
{
    Received = 1,
    Validating = 2,
    Valid = 3,
    Blocked = 4,
    Converted = 5,
    Expired = 6
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ConversionStatus
{
    Pending = 1,
    Approved = 2,
    Rejected = 3,
    Fraud = 4,
    Paid = 5,
    Cancelled = 6,
    Refunded = 7,
    PartiallyRefunded = 8
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum InvoiceStatus
{
    Draft = 1,
    Issued = 2,
    Paid = 3,
    Cancelled = 4
}

public enum FraudRuleStatus
{
    Draft = 1,
    Testing = 2,
    Active = 3,
    Disabled = 4,
    Archived = 5
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FraudDecision
{
    Valid = 1,
    Suspicious = 2
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AsyncTaskStatus
{
    Pending = 1,
    Running = 2,
    Completed = 3,
    Failed = 4,
    Cancelled = 5
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ReconciliationStage
{
    UploadPending = 1,
    Uploaded = 2,
    ReadQueued = 3,
    Reading = 4,
    Validating = 5,
    Validated = 6,
    CompareQueued = 7,
    Comparing = 8,
    Completed = 9,
    Failed = 10,
    Cancelled = 11,
    ExportQueued = 12,
    Exporting = 13
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ReconciliationOutcome
{
    Matched = 1,
    AmountMismatch = 2,
    StatusMismatch = 3,
    CurrencyMismatch = 4,
    DateOutOfRange = 5,
    OnlyInSystem = 6,
    OnlyInAdvertiser = 7,
    DuplicateInFile = 8,
    InvalidRow = 9,
    MultipleDifferences = 10
}

public enum AuditAction
{
    Create = 1,
    Update = 2,
    Delete = 3,
    Activate = 4,
    Pause = 5,
    Lock = 6,
    Unlock = 7,
    Approve = 8,
    Reject = 9,
    Import = 10,
    Export = 11,
    MarkPaid = 12,
    Cancel = 13
}
