using Microsoft.Extensions.DependencyInjection;
using S2S.Core.Business.Contexts;
using S2S.Core.Business.Authentication;
using S2S.Core.Business.Interfaces;
using S2S.Core.Business.Services;
using S2S.Core.DataAccess.DependencyInjection;
using S2S.Security.Tokens;
using S2S.Core.Business.Reconciliations;
using S2S.Core.Business.Authorization;
using S2S.Core.Business.PublisherAudit;
using S2S.Core.Business.Participation;
using S2S.Core.Business.Integrations;
using S2S.Core.Business.Reports;
using S2S.Core.Business.Disputes;

namespace S2S.Core.Business.DependencyInjection;

public static class BusinessServiceCollectionExtensions
{
    // Dùng scoped lifetime để danh tính và các nghiệp vụ cùng thuộc một phạm vi xử lý.
    public static IServiceCollection AddCoreBusiness(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddScoped<IUserContext, HttpUserContext>();
        services.AddScoped<PartnerAccess>();
        services.AddScoped<ITokenVersionValidator, UserTokenVersionValidator>();
        services.AddCoreDataAccess();
        services.AddPublisherAuditBusiness();
        services.AddCampaignParticipationBusiness();
        services.AddIntegrationSandboxBusiness();
        services.AddReconciliationResolutions();
        services.AddReportCsvExport();
        services.AddDisputeBusiness();
        services.AddScoped<IAuthBusiness, AuthBusiness>();
        services.AddScoped<OAuthBusiness>();
        services.AddScoped<IUserBusiness, UserBusiness>();
        services.AddScoped<ICampaignBusiness, CampaignBusiness>();
        services.AddScoped<ITrackingBusiness, TrackingBusiness>();
        services.AddScoped<IPostbackBusiness, PostbackBusiness>();
        services.AddScoped<IConversionBusiness, ConversionBusiness>();
        services.AddScoped<IReconciliationBusiness, ReconciliationBusiness>();
        services.AddScoped<IReconciliationProfileBusiness, ReconciliationProfileBusiness>();
        services.AddScoped<IInvoiceBusiness, InvoiceBusiness>();
        services.AddScoped<IReportBusiness, ReportBusiness>();
        services.AddSingleton<IReconciliationImportService, ReconciliationImportService>();
        services.AddSingleton<IReconciliationMatcher, ReconciliationMatcher>();
        return services;
    }
}
