using S2S.Fraud.Contracts.Evaluation;

namespace S2S.Fraud.Client;

public interface IFraudEvaluationClient
{
    Task<FraudEvaluationResponse> EvaluateAsync(
        FraudEvaluationRequest request,
        CancellationToken cancellationToken = default);
}
