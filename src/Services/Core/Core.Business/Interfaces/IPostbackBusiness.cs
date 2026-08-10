using S2S.Contracts.Postbacks;

namespace S2S.Core.Business.Interfaces;

public interface IPostbackBusiness
{
    Task<PostbackConversionResponse> ReceiveConversionAsync(
        string campaignCode,
        string apiKey,
        PostbackConversionRequest request,
        string correlationId,
        CancellationToken cancellationToken = default);
}
