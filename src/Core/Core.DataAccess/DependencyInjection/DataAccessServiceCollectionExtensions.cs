using Microsoft.Extensions.DependencyInjection;
using S2S.Core.DataAccess.Repositories;
using S2S.Core.DataAccess.Repositories.Audit;
using S2S.Core.DataAccess.Repositories.Campaigns;
using S2S.Core.DataAccess.Repositories.Conversions;
using S2S.Core.DataAccess.Repositories.Dictionaries;
using S2S.Core.DataAccess.Repositories.Invoices;
using S2S.Core.DataAccess.Repositories.Messaging;
using S2S.Core.DataAccess.Repositories.Reconciliations;
using S2S.Core.DataAccess.Repositories.Reporting;
using S2S.Core.DataAccess.Repositories.Tracking;
using S2S.Core.DataAccess.Repositories.Users;

namespace S2S.Core.DataAccess.DependencyInjection;

public static class DataAccessServiceCollectionExtensions
{
    // Repository dùng scoped lifetime để cùng tham gia phạm vi nghiệp vụ của request hoặc job.
    public static IServiceCollection AddCoreDataAccess(this IServiceCollection services)
    {
        services.AddScoped<IAuditLogRepository, AuditLogRepository>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<OAuthRepository>();
        services.AddScoped<IUserSettingsRepository, UserSettingsRepository>();
        services.AddScoped<ICampaignRepository, CampaignRepository>();
        services.AddScoped<ITrackingLinkRepository, TrackingLinkRepository>();
        services.AddScoped<IClickRepository, ClickRepository>();
        services.AddScoped<IConversionRepository, ConversionRepository>();
        services.AddScoped<IFraudResultProjectionRepository, FraudResultProjectionRepository>();
        services.AddScoped<IConversionItemRepository, ConversionItemRepository>();
        services.AddScoped<IProductRepository, ProductRepository>();
        services.AddScoped<IConversionTypeRepository, ConversionTypeRepository>();
        services.AddScoped<IReconciliationRepository, ReconciliationRepository>();
        services.AddScoped<IReconciliationItemRepository, ReconciliationItemRepository>();
        services.AddScoped<IReconciliationImportRowRepository, ReconciliationImportRowRepository>();
        services.AddScoped<IReconciliationProfileRepository, ReconciliationProfileRepository>();
        services.AddScoped<IInvoiceRepository, InvoiceRepository>();
        services.AddScoped<IInvoiceLineRepository, InvoiceLineRepository>();
        services.AddScoped<IOutboxMessageRepository, OutboxMessageRepository>();
        services.AddScoped<IAsyncTaskRepository, AsyncTaskRepository>();
        services.AddScoped<IReportRepository, ReportRepository>();
        services.AddScoped<RevenueGridRepository>();
        services.AddScoped<IConversionReportProjectionRepository, ConversionReportProjectionRepository>();
        return services;
    }
}
