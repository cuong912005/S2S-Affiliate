namespace S2S.SharedKernel.Enums;

public enum SystemRole
{
    Admin = 1,
    Advertiser = 2,
    Publisher = 3
}

public enum UserStatus
{
    Active = 1,
    Locked = 2,
    Deleted = 3
}

public enum CampaignStatus
{
    Draft = 1,
    Active = 2,
    Paused = 3,
    Ended = 4
}

public enum CommissionType
{
    Percent = 1,
    FixedAmount = 2
}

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

public enum ConversionStatus
{
    Pending = 1,
    Approved = 2,
    Rejected = 3,
    Fraud = 4,
    Paid = 5
}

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

public enum FraudDecision
{
    Valid = 1,
    Suspicious = 2
}

public enum AsyncTaskStatus
{
    Pending = 1,
    Running = 2,
    Completed = 3,
    Failed = 4,
    Cancelled = 5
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
