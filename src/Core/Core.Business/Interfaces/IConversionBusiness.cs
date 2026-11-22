using S2S.Contracts.Conversions;
using S2S.SharedKernel.Filtering;
using S2S.SharedKernel.Results;

namespace S2S.Core.Business.Interfaces;

// Điều chỉnh đơn đi qua lệnh chuyên biệt để kiểm soát trạng thái, số tiền và lý do.
public interface IConversionBusiness
{
    Task<ConversionView?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    Task<PagedResult<ConversionView>> GetPagedAsync(QueryFilter filter, CancellationToken cancellationToken = default);

    Task ApproveAsync(Guid id, ApproveConversionRequest request, CancellationToken cancellationToken = default);

    Task RejectAsync(Guid id, RejectConversionRequest request, CancellationToken cancellationToken = default);

    Task MarkFraudAsync(Guid id, MarkFraudConversionRequest request, CancellationToken cancellationToken = default);

    Task CancelAsync(Guid id, CancelConversionRequest request, CancellationToken cancellationToken = default);

    Task RefundAsync(Guid id, RefundConversionRequest request, CancellationToken cancellationToken = default);

    Task AdjustRevenueAsync(Guid id, AdjustConversionAmountRequest request, CancellationToken cancellationToken = default);

    Task AdjustSaleAmountAsync(Guid id, AdjustConversionAmountRequest request, CancellationToken cancellationToken = default);

    Task BulkApproveAsync(BulkApproveConversionsRequest request, CancellationToken cancellationToken = default);
}
