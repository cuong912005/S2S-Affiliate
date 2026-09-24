using S2S.Core.Model.Conversions;
using S2S.SharedKernel.Enums;
using System.Data;

namespace S2S.Core.DataAccess.Repositories.Conversions;

public interface IConversionRepository : IBaseRepository<ConversionEntity, Guid>
{
    Task<ConversionEntity?> GetByCampaignAndOrderAsync(Guid campaignId, string orderId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ConversionEntity>> GetByIdsAsync(IReadOnlyList<Guid> ids, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ConversionEntity>> GetApprovedUnpaidByPublisherAsync(
        Guid publisherId,
        DateOnly periodFrom,
        DateOnly periodTo,
        CancellationToken cancellationToken = default);

    Task<int> ChangeStatusAsync(
        Guid conversionId,
        ConversionStatus status,
        Guid? reviewedBy,
        string? approvalNote,
        string? rejectionReason,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default);

    Task<int> MarkPaidAsync(IReadOnlyList<Guid> conversionIds, Guid? updatedBy, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
}
