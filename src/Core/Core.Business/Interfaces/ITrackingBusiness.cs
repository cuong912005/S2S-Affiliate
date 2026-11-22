using S2S.Contracts.Tracking;
using S2S.Core.Business.Tracking;
using S2S.Core.Model.Tracking;
using S2S.SharedKernel.Enums;

namespace S2S.Core.Business.Interfaces;

// Trả kết quả chuyển hướng sau khi ghi click để postback sau đó có mã tham chiếu hợp lệ.
public interface ITrackingBusiness : IBaseBusiness<TrackingLinkEntity, Guid, CreateTrackingLinkRequest, UpdateTrackingLinkRequest, TrackingLinkView>
{
    Task<ClickRedirectResult> TrackClickAsync(string trackingCode, ClickRequestContext context, CancellationToken cancellationToken = default);

    Task DisableAsync(Guid trackingLinkId, string? rowVersion, CancellationToken cancellationToken = default);
}
