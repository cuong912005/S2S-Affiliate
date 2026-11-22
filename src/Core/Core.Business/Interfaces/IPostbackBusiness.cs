using S2S.Contracts.Postbacks;

namespace S2S.Core.Business.Interfaces;

// Giữ khóa chiến dịch và correlation cùng yêu cầu để xác thực và truy vết lần gửi từ đối tác.
public interface IPostbackBusiness
{
    Task<PostbackConversionResponse> ReceiveConversionAsync(
        string campaignCode,
        string apiKey,
        PostbackConversionRequest request,
        string correlationId,
        CancellationToken cancellationToken = default);
}
