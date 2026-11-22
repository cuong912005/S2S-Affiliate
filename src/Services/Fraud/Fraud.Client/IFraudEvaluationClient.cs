using S2S.Fraud.Contracts.Evaluation;

namespace S2S.Fraud.Client;

// Tách hợp đồng gọi Fraud để nghiệp vụ không phụ thuộc giao thức triển khai dịch vụ.
public interface IFraudEvaluationClient
{
    Task<FraudEvaluationResponse> EvaluateAsync(
        FraudEvaluationRequest request,
        CancellationToken cancellationToken = default);
}
