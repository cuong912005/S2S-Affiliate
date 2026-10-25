using S2S.SharedKernel.Enums;

namespace S2S.SharedKernel.Authorization;

public static class RolePermissionMap
{
    public static IReadOnlySet<string> ForRole(SystemRole role) => role switch
    {
        SystemRole.Admin => AdminPermissions,
        SystemRole.Advertiser => AdvertiserPermissions,
        SystemRole.Publisher => PublisherPermissions,
        _ => new HashSet<string>()
    };

    public static readonly IReadOnlySet<string> AdminPermissions = new HashSet<string>
    {
        Permissions.Users.Delete,
        Permissions.Campaigns.Delete,
        Permissions.TrackingLinks.Read,
        Permissions.TrackingLinks.Update,
        Permissions.TrackingLinks.Disable,
        Permissions.TrackingLinks.Delete,
        Permissions.Users.Read,
        Permissions.Users.Create,
        Permissions.Users.Update,
        Permissions.Users.Lock,
        Permissions.Users.ChangeRole,
        Permissions.Campaigns.Read,
        Permissions.Campaigns.ChangeStatus,
        Permissions.Conversions.Read,
        Permissions.Conversions.Approve,
        Permissions.Conversions.Reject,
        Permissions.Conversions.MarkFraud,
        Permissions.Conversions.Cancel,
        Permissions.Conversions.Refund,
        Permissions.Conversions.Adjust,
        Permissions.Products.Read,
        Permissions.Products.Create,
        Permissions.Products.Update,
        Permissions.Products.Delete,
        Permissions.ConversionTypes.Read,
        Permissions.ConversionTypes.Create,
        Permissions.ConversionTypes.Update,
        Permissions.ConversionTypes.Delete,
        Permissions.Reconciliations.Read,
        Permissions.Reconciliations.Upload,
        Permissions.Reconciliations.ReadFile,
        Permissions.Reconciliations.Compare,
        Permissions.Reconciliations.Download,
        Permissions.Reconciliations.Retry,
        Permissions.Reconciliations.Cancel,
        Permissions.ReconciliationProfiles.Manage,
        Permissions.Invoices.Read,
        Permissions.Invoices.Generate,
        Permissions.Invoices.Issue,
        Permissions.Invoices.MarkPaid,
        Permissions.Invoices.Cancel,
        Permissions.Reports.Admin,
        Permissions.Reports.Advertiser,
        Permissions.Reports.Publisher,
        Permissions.Reports.Export,
        Permissions.FraudRules.Read,
        Permissions.FraudRules.Create,
        Permissions.FraudRules.Update,
        Permissions.FraudRules.Test,
        Permissions.FraudRules.ChangeStatus,
        Permissions.FraudModels.Read,
        Permissions.FraudModels.Manage,
        Permissions.AuditLogs.Read
    };

    public static readonly IReadOnlySet<string> AdvertiserPermissions = new HashSet<string>
    {
        Permissions.Campaigns.Delete,
        Permissions.Campaigns.Read,
        Permissions.Campaigns.Create,
        Permissions.Campaigns.Update,
        Permissions.Campaigns.ChangeStatus,
        Permissions.Campaigns.ConfigureCommission,
        Permissions.Conversions.Read,
        Permissions.Conversions.Approve,
        Permissions.Conversions.Reject,
        Permissions.Conversions.MarkFraud,
        Permissions.Conversions.Cancel,
        Permissions.Conversions.Refund,
        Permissions.Conversions.Adjust,
        Permissions.Products.Read,
        Permissions.Products.Create,
        Permissions.Products.Update,
        Permissions.Products.Delete,
        Permissions.ConversionTypes.Read,
        Permissions.ConversionTypes.Create,
        Permissions.ConversionTypes.Update,
        Permissions.ConversionTypes.Delete,
        Permissions.Reconciliations.Read,
        Permissions.Reconciliations.Upload,
        Permissions.Reconciliations.ReadFile,
        Permissions.Reconciliations.Compare,
        Permissions.Reconciliations.Download,
        Permissions.Reconciliations.Retry,
        Permissions.Reconciliations.Cancel,
        Permissions.ReconciliationProfiles.Manage,
        Permissions.Reports.Advertiser,
        Permissions.Reports.Export
    };

    public static readonly IReadOnlySet<string> PublisherPermissions = new HashSet<string>
    {
        Permissions.TrackingLinks.Update,
        Permissions.TrackingLinks.Delete,
        Permissions.Campaigns.Read,
        Permissions.TrackingLinks.Read,
        Permissions.TrackingLinks.Create,
        Permissions.TrackingLinks.Disable,
        Permissions.Invoices.Read,
        Permissions.Reports.Publisher,
        Permissions.Reports.Export
    };
}
