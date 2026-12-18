using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;
using S2S.Contracts.Audit;
using S2S.Contracts.PublisherConversions;
using S2S.Core.Business.Authorization;
using S2S.Core.Business.Contexts;
using S2S.Core.DataAccess.PublisherAudit;
using S2S.Core.DataAccess.Repositories.Audit;
using S2S.Core.Model.Audit;
using S2S.Core.Model.PublisherConversions;
using S2S.SharedKernel.Authorization;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Exceptions;
using S2S.SharedKernel.Filtering;
using S2S.SharedKernel.Results;

namespace S2S.Core.Business.PublisherAudit;

public interface IPublisherConversionBusiness
{
    Task<PagedResult<PublisherConversionView>> SearchAsync(QueryFilter filter, CancellationToken cancellationToken);
    Task<PublisherConversionView> GetAsync(Guid id, CancellationToken cancellationToken);
    Task<PublisherConversionTimeline> GetTimelineAsync(Guid id, CancellationToken cancellationToken);
}

public sealed class PublisherConversionBusiness(IPublisherConversionRepository repository, PartnerAccess access,
    IUserContext user) : IPublisherConversionBusiness
{
    private static readonly HashSet<string> Fields = new(StringComparer.OrdinalIgnoreCase)
        { "Id", "PublisherId", "CampaignId", "OrderId", "ConvertedAt", "Status", "Currency", "EarningsStage", "InvoiceId" };

    private Guid RequirePublisher()
    {
        access.RequireRole(SystemRole.Publisher);
        if (!user.Permissions.Contains(Permissions.PublisherConversions.Read))
            throw new DomainException("forbidden", "Khong co quyen doc don hang.", 403);
        return access.UserId;
    }

    // Lấy danh sách chuyển đổi của nhà xuất bản đang đăng nhập.
    public async Task<PagedResult<PublisherConversionView>> SearchAsync(QueryFilter filter, CancellationToken cancellationToken)
    {
        var publisherId = RequirePublisher();
        filter = ReadQueryGuard.Validate(filter, Fields, "ConvertedAt");
        var conditions = filter.Conditions.ToList();
        // Điều kiện của máy chủ luôn được kết hợp bằng AND với mọi bộ lọc của máy khách.
        conditions.Add(new("PublisherId", FilterOperator.Equal, publisherId));
        if (!string.IsNullOrWhiteSpace(filter.Search)) conditions.Add(new("OrderId", FilterOperator.Contains, filter.Search.Trim()));
        var result = await repository.SearchAsync(filter with { Conditions = conditions }, cancellationToken);
        return new(result.Items.Select(ToView).ToArray(), result.PageIndex, result.PageSize, result.TotalItems);
    }

    // Đọc chi tiết đơn thuộc nhà xuất bản hiện tại.
    public async Task<PublisherConversionView> GetAsync(Guid id, CancellationToken cancellationToken) =>
        ToView(await GetOwnedAsync(id, cancellationToken));

    // Lịch sử công khai phải được kiểm tra quyền sở hữu như chính đơn hàng.
    public async Task<PublisherConversionTimeline> GetTimelineAsync(Guid id, CancellationToken cancellationToken)
    {
        var conversion = await GetOwnedAsync(id, cancellationToken);
        var history = await repository.GetHistoryAsync(id, access.UserId, cancellationToken);
        return new(id, conversion.HistoryIsPartial || history.Count == 0, history.Count > 500,
            history.Take(500).OrderBy(item => item.Id).ToArray());
    }

    private async Task<PublisherConversionReadEntity> GetOwnedAsync(Guid id, CancellationToken cancellationToken) =>
        await repository.GetAsync(id, RequirePublisher(), cancellationToken)
        ?? throw DomainException.NotFound("conversion_not_found", "Khong tim thay don hang.");

    private static PublisherConversionView ToView(PublisherConversionReadEntity item) => new(item.Id, item.CampaignId,
        item.CampaignName, item.OrderId, item.ConvertedAt, item.OrderAmount, item.CommissionAmount, item.RefundedAmount,
        item.Currency, item.Status, item.EarningsStage, item.PublicReasonCode, item.InvoiceId, item.InvoiceStatus?.ToString(),
        item.HistoryIsPartial);
}

public interface IAuditSearchBusiness
{
    Task<PagedResult<AuditLogView>> SearchAsync(QueryFilter filter, CancellationToken cancellationToken);
    Task<AuditLogDetailView> GetAsync(Guid id, CancellationToken cancellationToken);
}

public sealed class AuditSearchBusiness(IAuditLogRepository repository, PartnerAccess access, IUserContext user) : IAuditSearchBusiness
{
    private static readonly HashSet<string> Fields = new(StringComparer.OrdinalIgnoreCase)
        { "Id", "ActorId", "ActorRole", "Action", "ObjectType", "ObjectId", "CorrelationId", "CreatedAt" };

    private void RequireAdmin()
    {
        access.RequireRole(SystemRole.Admin);
        if (!user.Permissions.Contains(Permissions.AuditLogs.Read))
            throw new DomainException("forbidden", "Khong co quyen doc audit.", 403);
    }

    // Lấy dữ liệu phân trang nhật ký kiểm toán theo bộ lọc được hỗ trợ.
    public async Task<PagedResult<AuditLogView>> SearchAsync(QueryFilter filter, CancellationToken cancellationToken)
    {
        RequireAdmin();
        filter = ReadQueryGuard.Validate(filter, Fields, "CreatedAt");
        if (!string.IsNullOrWhiteSpace(filter.Search)) filter = filter with
        { Conditions = filter.Conditions.Concat([new FilterCondition("ObjectId", FilterOperator.Contains, filter.Search.Trim())]).ToArray() };
        var result = await repository.GetPagedAsync(filter, cancellationToken);
        return new(result.Items.Select(ToView).ToArray(), result.PageIndex, result.PageSize, result.TotalItems);
    }

    // Lấy chi tiết nhật ký và lọc dữ liệu thay đổi trước khi trả về.
    public async Task<AuditLogDetailView> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        RequireAdmin();
        var log = await repository.GetByIdAsync(id, cancellationToken)
            ?? throw DomainException.NotFound("audit_not_found", "Khong tim thay nhat ky.");
        return new(ToView(log), AuditPayloadRedactor.Redact(log.BeforeJson), AuditPayloadRedactor.Redact(log.AfterJson));
    }

    private static AuditLogView ToView(AuditLogEntity item) => new(item.Id, item.ActorId, item.ActorRole, item.Action,
        item.ObjectType, item.ObjectId, item.CorrelationId, item.CreatedAt);
}

public static class ReadQueryGuard
{
    // Giới hạn trường và kích thước bộ lọc trước khi chúng được chuyển thành truy vấn dữ liệu.
    public static QueryFilter Validate(QueryFilter filter, IReadOnlySet<string> fields, string defaultSort)
    {
        if (filter.PageIndex < 1 || filter.PageIndex > 100000 || filter.PageSize is < 1 or > 200 ||
            filter.Conditions is null || filter.Sorts is null || filter.Conditions.Count > 20 || filter.Sorts.Count > 3 ||
            filter.Search?.Length > 120)
            throw new DomainException("invalid_query", "Bo loc hoac phan trang khong hop le.");
        foreach (var condition in filter.Conditions)
        {
            if (condition is null || string.IsNullOrWhiteSpace(condition.Field) || !fields.Contains(condition.Field) || !Enum.IsDefined(condition.Operator))
                throw new DomainException("invalid_filter_field", "Truong loc khong duoc ho tro.");
            // Chỉ so khớp chuỗi trên các trường văn bản được công khai rõ ràng.
            if (condition.Operator == FilterOperator.Contains && condition.Field.ToLowerInvariant() is not
                ("orderid" or "actorrole" or "action" or "objecttype" or "objectid" or "correlationid" or "currency" or "earningsstage"))
                throw new DomainException("invalid_filter_operator", "Phep loc khong hop le.");
            if (condition.Operator is FilterOperator.In or FilterOperator.Between)
            {
                var size = condition.Value switch
                {
                    JsonElement { ValueKind: JsonValueKind.Array } array => array.GetArrayLength(),
                    Array array => array.Length,
                    _ => -1
                };
                if (size is < 1 or > 200 || condition.Operator == FilterOperator.Between && size != 2)
                    throw new DomainException("invalid_filter_value", "Bo loc danh sach hoac khoang khong hop le.");
            }
        }
        if (filter.Sorts.Any(sort => sort is null || string.IsNullOrWhiteSpace(sort.Field) || !fields.Contains(sort.Field) || !Enum.IsDefined(sort.Direction)))
            throw new DomainException("invalid_sort", "Truong sap xep khong duoc ho tro.");
        return filter with { Sorts = filter.Sorts.Count == 0
            ? [new SortCondition(defaultSort, SortDirection.Desc), new SortCondition("Id", SortDirection.Desc)] : filter.Sorts };
    }
}

public static class PublisherAuditBusinessExtensions
{
    public static IServiceCollection AddPublisherAuditBusiness(this IServiceCollection services)
    {
        services.AddPublisherAuditDataAccess();
        services.AddScoped<IPublisherConversionBusiness, PublisherConversionBusiness>();
        services.AddScoped<IAuditSearchBusiness, AuditSearchBusiness>();
        return services;
    }
}
