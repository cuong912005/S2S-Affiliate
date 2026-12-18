using S2S.Contracts.Conversions;
using S2S.Core.Business.Contexts;
using S2S.Core.Business.Concurrency;
using S2S.Core.Business.Conversions;
using S2S.Core.Business.Interfaces;
using S2S.Core.DataAccess.Repositories.Campaigns;
using S2S.Core.DataAccess.Repositories.Conversions;
using S2S.Core.Model.Conversions;
using S2S.Infrastructure.Database;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Exceptions;
using S2S.SharedKernel.Filtering;
using S2S.SharedKernel.Results;

namespace S2S.Core.Business.Services;

public sealed class ConversionBusiness(
    IConversionRepository conversionRepository,
    IConversionItemRepository conversionItemRepository,
    ICampaignRepository campaignRepository,
    IUnitOfWorkFactory unitOfWorkFactory,
    IUserContext userContext,
    IConversionMutationExecutor mutationExecutor) : IConversionBusiness
{
    // Lấy chi tiết chuyển đổi và các dòng hàng liên quan.
    public async Task<ConversionView?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var conversion = await conversionRepository.GetByIdAsync(id, cancellationToken);
        if (conversion is not null)
        {
            await EnsureCanAccessAsync(conversion, cancellationToken);
        }

        if (conversion is null)
        {
            return null;
        }

        var items = await conversionItemRepository.GetByConversionIdsAsync([conversion.Id], cancellationToken);
        return ToView(conversion, items);
    }

    // Lấy dữ liệu phân trang chuyển đổi.
    public async Task<PagedResult<ConversionView>> GetPagedAsync(QueryFilter filter, CancellationToken cancellationToken = default)
    {
        var result = await conversionRepository.GetPagedAsync(await ScopeFilterAsync(filter, cancellationToken), cancellationToken);
        var items = await conversionItemRepository.GetByConversionIdsAsync(result.Items.Select(item => item.Id).ToArray(), cancellationToken);
        var itemsByConversion = items.ToLookup(item => item.ConversionId);
        return new PagedResult<ConversionView>(
            result.Items.Select(item => ToView(item, itemsByConversion[item.Id])).ToArray(),
            result.PageIndex,
            result.PageSize,
            result.TotalItems);
    }

    // Tạo lệnh duyệt chuyển đổi với phiên bản đã đọc.
    public Task ApproveAsync(Guid id, ApproveConversionRequest request, CancellationToken cancellationToken = default) =>
        MutateAsync(new(id, ConversionMutationAction.Approve, request.RowVersion!, request.Note, null), cancellationToken);

    // Tạo lệnh từ chối chuyển đổi kèm lý do.
    public Task RejectAsync(Guid id, RejectConversionRequest request, CancellationToken cancellationToken = default) =>
        MutateAsync(new(id, ConversionMutationAction.Reject, request.RowVersion!, request.Reason, null), cancellationToken);

    // Tạo lệnh đánh dấu gian lận kèm lý do xử lý.
    public Task MarkFraudAsync(Guid id, MarkFraudConversionRequest request, CancellationToken cancellationToken = default) =>
        MutateAsync(new(id, ConversionMutationAction.MarkFraud, request.RowVersion!, request.Reason, null), cancellationToken);

    // Tạo lệnh hủy chuyển đổi theo phiên bản được gửi.
    public Task CancelAsync(Guid id, CancelConversionRequest request, CancellationToken cancellationToken = default) =>
        MutateAsync(new(id, ConversionMutationAction.Cancel, request.RowVersion!, request.Reason, null), cancellationToken);

    // Tạo lệnh hoàn số tiền đã yêu cầu cho chuyển đổi.
    public Task RefundAsync(Guid id, RefundConversionRequest request, CancellationToken cancellationToken = default) =>
        MutateAsync(new(id, ConversionMutationAction.Refund, request.RowVersion!, request.Reason, request.RefundAmount), cancellationToken);

    // Tạo lệnh đặt lại số tiền hoa hồng của chuyển đổi.
    public Task AdjustRevenueAsync(Guid id, AdjustConversionAmountRequest request, CancellationToken cancellationToken = default) =>
        MutateAsync(new(id, ConversionMutationAction.AdjustRevenue, request.RowVersion!, request.Reason, request.Amount), cancellationToken);

    // Tạo lệnh đặt lại giá trị đơn hàng của chuyển đổi.
    public Task AdjustSaleAmountAsync(Guid id, AdjustConversionAmountRequest request, CancellationToken cancellationToken = default) =>
        MutateAsync(new(id, ConversionMutationAction.AdjustSaleAmount, request.RowVersion!, request.Reason, request.Amount), cancellationToken);

    // Dùng chung một bộ xử lý để kiểm tra quyền, trạng thái và ghi nhật ký khi sửa đơn.
    private async Task MutateAsync(ConversionMutationCommand command, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);
        await mutationExecutor.ExecuteAsync(command, ConversionMutationActor.From(userContext), uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
    }

    // Duyệt batch trong một giao dịch để một đơn không hợp lệ không để lại kết quả dở dang.
    public async Task BulkApproveAsync(BulkApproveConversionsRequest request, CancellationToken cancellationToken = default)
    {
        if (request.ConversionIds.Count == 0)
            throw new DomainException("conversion_ids_required", "Danh sach conversion khong duoc de trong.");
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);
        // Khóa mọi bản ghi đích theo thứ tự cố định trước khi xử lý. Một lỗi sẽ hoàn tác cả lô.
        var rows = await conversionRepository.GetForUpdateAsync(request.ConversionIds, uow.Transaction, cancellationToken);
        if (request.ConversionIds.Except(rows.Select(x => x.Id)).Any())
            throw DomainException.NotFound("conversion_not_found", "Co conversion khong ton tai.");
        var actor = ConversionMutationActor.From(userContext);
        foreach (var row in rows)
        {
            string? version = null;
            request.RowVersions?.TryGetValue(row.Id, out version);
            await mutationExecutor.ExecuteAsync(new(row.Id, ConversionMutationAction.Approve, version!, request.Note), actor, uow.Transaction, cancellationToken);
        }
        await uow.CommitAsync(cancellationToken);
    }

    // Advertiser chỉ đọc đơn thuộc chiến dịch của mình kể cả khi tự sửa bộ lọc gửi lên.
    private async Task<QueryFilter> ScopeFilterAsync(QueryFilter filter, CancellationToken cancellationToken)
    {
        if (IsAdmin())
        {
            return filter;
        }

        var campaigns = await campaignRepository.GetByAdvertiserAsync(RequireUserId(), cancellationToken);
        var campaignIds = campaigns.Select(item => item.Id).ToArray();
        if (campaignIds.Length == 0)
        {
            campaignIds = [Guid.Empty];
        }

        return filter with
        {
            Conditions = filter.Conditions.Concat([
                new FilterCondition(nameof(ConversionEntity.CampaignId), FilterOperator.In, campaignIds)
            ]).ToArray()
        };
    }

    private async Task EnsureCanAccessAsync(ConversionEntity conversion, CancellationToken cancellationToken)
    {
        if (IsAdmin())
        {
            return;
        }

        var campaign = await campaignRepository.GetByIdAsync(conversion.CampaignId, cancellationToken);
        if (campaign is null || campaign.AdvertiserId != RequireUserId())
        {
            throw DomainException.NotFound("conversion_not_found", "Khong tim thay conversion.");
        }
    }

    private bool IsAdmin() => Enum.TryParse<SystemRole>(userContext.Role, true, out var role) && role == SystemRole.Admin;
    private Guid RequireUserId() => userContext.UserId ?? throw new DomainException("unauthorized", "Nguoi dung chua dang nhap.");

    private static ConversionView ToView(ConversionEntity entity, IEnumerable<ConversionItemEntity>? items = null) =>
        new(
            entity.Id,
            entity.ClickId,
            entity.CampaignId,
            entity.PublisherId,
            entity.ConversionTypeId,
            entity.ProductId,
            entity.OrderId,
            entity.ProductSku,
            entity.ProductName,
            entity.Quantity,
            entity.UnitPrice,
            entity.OrderAmount,
            entity.Currency,
            entity.CommissionAmount,
            entity.RefundedAmount,
            entity.FraudScore,
            entity.Status,
            entity.ConvertedAt,
            entity.MetadataJson,
            entity.ApprovalNote,
            entity.RejectionReason,
            entity.ReviewedBy,
            entity.ReviewedAt,
            entity.LastChangeReason,
            items?.Select(ToItemView).ToArray()) { RowVersion = ConcurrencyGuard.Encode(entity.RowVersion) };

    private static ConversionItemView ToItemView(ConversionItemEntity item) => new(
        item.Id,
        item.ProductId,
        item.Sku,
        item.ProductName,
        item.Category,
        item.Quantity,
        item.UnitPrice,
        item.DiscountAmount,
        item.LineAmount,
        item.Currency);

}
