using S2S.Contracts.Tracking;
using S2S.Core.Business.Tracking;
using S2S.Core.Model.Tracking;
using S2S.SharedKernel.Enums;

namespace S2S.Core.Business.Interfaces;

public interface ITrackingBusiness : IBaseBusiness<TrackingLinkEntity, Guid, CreateTrackingLinkRequest, UpdateTrackingLinkRequest, TrackingLinkView>
{
    Task<ClickRedirectResult> TrackClickAsync(string trackingCode, ClickRequestContext context, CancellationToken cancellationToken = default);

    Task DisableAsync(Guid trackingLinkId, string? rowVersion, CancellationToken cancellationToken = default);
}
