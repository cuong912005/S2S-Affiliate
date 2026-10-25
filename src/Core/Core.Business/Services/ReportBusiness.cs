using System.Text.Json;
using S2S.Contracts.Events;
using S2S.Contracts.Reports;
using S2S.Core.Business.Contexts;
using S2S.Core.Business.Interfaces;
using S2S.Core.DataAccess.Repositories.Reporting;
using S2S.Core.Model.Tasks;
using S2S.Infrastructure.Kafka;
using S2S.Infrastructure.Redis;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Events;
using S2S.SharedKernel.Exceptions;

namespace S2S.Core.Business.Services;

public sealed class ReportBusiness(
    IReportRepository reportRepository,
    IAsyncTaskRepository asyncTaskRepository,
    IUserContext userContext,
    IEnumerable<IRedisCacheService> redisCacheServices,
    IEnumerable<IEventPublisher> eventPublishers) : IReportBusiness
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly IRedisCacheService? _redisCacheService = redisCacheServices.FirstOrDefault();
    private readonly IEventPublisher? _eventPublisher = eventPublishers.FirstOrDefault();

    public async Task<ReportMetricView> GetMetricAsync(string reportScope, ReportRangeRequest request, CancellationToken cancellationToken = default)
    {
        ValidateRange(request);
        var scopedRequest = ApplyRoleScope(request);
        var cacheKey = BuildMetricCacheKey(reportScope, scopedRequest);

        if (_redisCacheService is not null)
        {
            var cached = await _redisCacheService.GetAsync<ReportMetricView>(cacheKey, cancellationToken);

            if (cached is not null)
            {
                return cached;
            }
        }

        var metric = await reportRepository.GetMetricAsync(scopedRequest, cancellationToken);

        if (_redisCacheService is not null)
        {
            await _redisCacheService.SetAsync(cacheKey, metric, TimeSpan.FromMinutes(5), cancellationToken);
        }

        return metric;
    }

    public Task<IReadOnlyList<ReportBreakdownView>> GetCampaignBreakdownAsync(ReportRangeRequest request, CancellationToken cancellationToken = default)
    {
        ValidateRange(request);
        return reportRepository.GetCampaignBreakdownAsync(ApplyRoleScope(request), cancellationToken);
    }

    public Task<IReadOnlyList<ReportBreakdownView>> GetPublisherBreakdownAsync(ReportRangeRequest request, CancellationToken cancellationToken = default)
    {
        ValidateRange(request);
        return reportRepository.GetPublisherBreakdownAsync(ApplyRoleScope(request), cancellationToken);
    }

    public Task<IReadOnlyList<ProductPerformanceView>> GetProductPerformanceAsync(ReportRangeRequest request, CancellationToken cancellationToken = default)
    {
        ValidateRange(request);
        return reportRepository.GetProductPerformanceAsync(ApplyRoleScope(request), cancellationToken);
    }

    public Task<IReadOnlyList<ProductCategoryPerformanceView>> GetProductCategoryPerformanceAsync(ReportRangeRequest request, CancellationToken cancellationToken = default)
    {
        ValidateRange(request);
        return reportRepository.GetProductCategoryPerformanceAsync(ApplyRoleScope(request), cancellationToken);
    }

    public async Task<ExportTaskView> CreateExportTaskAsync(ExportReportRequest request, CancellationToken cancellationToken = default)
    {
        ValidateRange(request.Range);

        if (string.IsNullOrWhiteSpace(request.ReportType) || string.IsNullOrWhiteSpace(request.Format))
        {
            throw new DomainException("invalid_export_request", "Loai bao cao va dinh dang xuat khong duoc de trong.");
        }

        var scopedRange = ApplyRoleScope(request.Range);
        var task = new AsyncTaskEntity
        {
            Id = Guid.NewGuid(),
            TaskType = $"report-export:{request.ReportType}",
            Status = AsyncTaskStatus.Pending,
            PayloadJson = JsonSerializer.Serialize(request with { Range = scopedRange }, JsonOptions),
            CreatedAt = DateTime.UtcNow,
            CreatedBy = userContext.UserId
        };

        await asyncTaskRepository.InsertAsync(task, cancellationToken: cancellationToken);

        if (_eventPublisher is not null)
        {
            var message = new ReportExportRequestedEvent(
                task.Id,
                request.ReportType,
                request.Format,
                scopedRange.FromDate,
                scopedRange.ToDate)
            {
                CorrelationId = userContext.CorrelationId
            };

            await _eventPublisher.PublishAsync(KafkaTopics.ReportExportRequested, message, task.Id.ToString(), cancellationToken);
        }

        return ToExportTaskView(task, request.ReportType);
    }

    public async Task<ExportTaskView?> GetExportTaskAsync(Guid taskId, CancellationToken cancellationToken = default)
    {
        var task = await asyncTaskRepository.GetByIdAsync(taskId, cancellationToken);
        if (task is not null && (task.CreatedBy != userContext.UserId || !task.TaskType.StartsWith("report-export:", StringComparison.Ordinal)))
            throw DomainException.NotFound("export_task_not_found", "Khong tim thay tac vu xuat bao cao.");
        return task is null ? null : ToExportTaskView(task, ExtractReportType(task.TaskType));
    }

    private ReportRangeRequest ApplyRoleScope(ReportRangeRequest request)
    {
        if (!Enum.TryParse<SystemRole>(userContext.Role, true, out var role) || !userContext.UserId.HasValue)
        {
            return request;
        }

        if (role == SystemRole.Publisher)
        {
            return request with { PublisherId = userContext.UserId.Value };
        }

        if (role == SystemRole.Advertiser)
        {
            return request with { AdvertiserId = userContext.UserId.Value };
        }

        return request;
    }

    private static void ValidateRange(ReportRangeRequest request)
    {
        if (request.ToDate < request.FromDate)
        {
            throw new DomainException("invalid_report_range", "Ngay ket thuc phai lon hon hoac bang ngay bat dau.");
        }
    }

    private static string BuildMetricCacheKey(string scope, ReportRangeRequest request)
    {
        return $"report:summary:{scope}:{request.CampaignId}:{request.PublisherId}:{request.AdvertiserId}:{request.ProductId}:{request.ProductCategory}:{request.FromDate:yyyyMMdd}:{request.ToDate:yyyyMMdd}";
    }

    private static ExportTaskView ToExportTaskView(AsyncTaskEntity task, string reportType)
    {
        return new ExportTaskView(task.Id, reportType, task.Status, task.ResultUrl, task.ErrorMessage);
    }

    private static string ExtractReportType(string taskType)
    {
        const string prefix = "report-export:";
        return taskType.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? taskType[prefix.Length..]
            : taskType;
    }
}
