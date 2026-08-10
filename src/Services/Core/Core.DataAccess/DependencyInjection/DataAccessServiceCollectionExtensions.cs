using Microsoft.Extensions.DependencyInjection;
using S2S.Core.DataAccess.Reports;
using S2S.Core.DataAccess.Repositories;

namespace S2S.Core.DataAccess.DependencyInjection;

public static class DataAccessServiceCollectionExtensions
{
    public static IServiceCollection AddCoreDataAccess(this IServiceCollection services)
    {
        services.AddScoped<IAuditLogRepository, AuditLogRepository>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<ICampaignRepository, CampaignRepository>();
        services.AddScoped<ITrackingLinkRepository, TrackingLinkRepository>();
        services.AddScoped<IClickRepository, ClickRepository>();
        services.AddScoped<IConversionRepository, ConversionRepository>();
        services.AddScoped<IReconciliationRepository, ReconciliationRepository>();
        services.AddScoped<IReconciliationItemRepository, ReconciliationItemRepository>();
        services.AddScoped<IInvoiceRepository, InvoiceRepository>();
        services.AddScoped<IInvoiceLineRepository, InvoiceLineRepository>();
        services.AddScoped<IAsyncTaskRepository, AsyncTaskRepository>();
        services.AddScoped<IReportRepository, ReportRepository>();
        return services;
    }
}
