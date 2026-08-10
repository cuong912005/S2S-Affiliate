using S2S.Contracts.Conversions;
using S2S.SharedKernel.Filtering;
using S2S.SharedKernel.Results;

namespace S2S.Core.Business.Interfaces;

public interface IConversionBusiness
{
    Task<ConversionView?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    Task<PagedResult<ConversionView>> GetPagedAsync(QueryFilter filter, CancellationToken cancellationToken = default);

    Task ApproveAsync(Guid id, ApproveConversionRequest request, CancellationToken cancellationToken = default);

    Task RejectAsync(Guid id, RejectConversionRequest request, CancellationToken cancellationToken = default);

    Task BulkApproveAsync(BulkApproveConversionsRequest request, CancellationToken cancellationToken = default);
}
