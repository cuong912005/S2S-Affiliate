namespace S2S.SharedKernel.Authorization;

// Mã quyền là hợp đồng giữa JWT, API và UI nên cần giữ ổn định khi đổi tên tính năng.
public static class Permissions
{
    public static class Users
    {
        public const string Delete = "users.delete";
        public const string Read = "users.read";
        public const string Create = "users.create";
        public const string Update = "users.update";
        public const string Lock = "users.lock";
        public const string ChangeRole = "users.change-role";
    }

    public static class Campaigns
    {
        public const string Delete = "campaigns.delete";
        public const string Read = "campaigns.read";
        public const string Create = "campaigns.create";
        public const string Update = "campaigns.update";
        public const string ChangeStatus = "campaigns.change-status";
        public const string ConfigureCommission = "campaigns.configure-commission";
    }

    public static class TrackingLinks
    {
        public const string Update = "tracking-links.update";
        public const string Delete = "tracking-links.delete";
        public const string Read = "tracking-links.read";
        public const string Create = "tracking-links.create";
        public const string Disable = "tracking-links.disable";
    }

    public static class Conversions
    {
        public const string Read = "conversions.read";
        public const string Approve = "conversions.approve";
        public const string Reject = "conversions.reject";
        public const string MarkFraud = "conversions.mark-fraud";
        public const string Cancel = "conversions.cancel";
        public const string Refund = "conversions.refund";
        public const string Adjust = "conversions.adjust";
        public const string Reopen = "conversions.reopen";
    }

    public static class Products
    {
        public const string Read = "products.read";
        public const string Create = "products.create";
        public const string Update = "products.update";
        public const string Delete = "products.delete";
    }

    public static class ConversionTypes
    {
        public const string Read = "conversion-types.read";
        public const string Create = "conversion-types.create";
        public const string Update = "conversion-types.update";
        public const string Delete = "conversion-types.delete";
    }

    public static class Reconciliations
    {
        public const string Read = "reconciliations.read";
        public const string Upload = "reconciliations.upload";
        public const string ReadFile = "reconciliations.read-file";
        public const string Compare = "reconciliations.compare";
        public const string Download = "reconciliations.download";
        public const string Retry = "reconciliations.retry";
        public const string Cancel = "reconciliations.cancel";
        public const string Resolve = "reconciliations.resolve";
    }

    public static class ReconciliationProfiles
    {
        public const string Manage = "reconciliation-profiles.manage";
    }

    public static class Reports
    {
        public const string Admin = "reports.admin";
        public const string Advertiser = "reports.advertiser";
        public const string Publisher = "reports.publisher";
        public const string Export = "reports.export";
    }

    public static class Invoices
    {
        public const string Read = "invoices.read";
        public const string Generate = "invoices.generate";
        public const string Issue = "invoices.issue";
        public const string MarkPaid = "invoices.mark-paid";
        public const string Cancel = "invoices.cancel";
    }

    public static class FraudRules
    {
        public const string Read = "fraud-rules.read";
        public const string Create = "fraud-rules.create";
        public const string Update = "fraud-rules.update";
        public const string Test = "fraud-rules.test";
        public const string ChangeStatus = "fraud-rules.change-status";
    }

    public static class Disputes
    {
        public const string Create = "disputes.create";
        public const string ReadOwn = "disputes.read-own";
        public const string Respond = "disputes.respond";
        public const string Assign = "disputes.assign";
        public const string Resolve = "disputes.resolve";
    }

    public static class FraudReviews
    {
        public const string Resolve = "fraud-reviews.resolve";
    }

    public static class FraudModels
    {
        public const string Read = "fraud-models.read";
        public const string Manage = "fraud-models.manage";
    }

    public static class CampaignParticipation
    {
        public const string Submit = "campaign-applications.submit";
        public const string ReadOwn = "campaign-applications.read-own";
        public const string Review = "campaign-applications.review";
        public const string ReadMemberships = "campaign-memberships.read";
        public const string ManageOwn = "campaign-memberships.manage-own";
        public const string Manage = "campaign-memberships.suspend";
        public const string Configure = "campaign-participation.configure";
    }

    public static class PublisherConversions
    {
        public const string Read = "publisher-conversions.read";
    }

    public static class Integrations
    {
        public const string Run = "integration-tests.run";
        public const string ReadLogs = "postback-logs.read";
    }

    public static class AuditLogs
    {
        public const string Read = "audit-logs.read";
    }
}
