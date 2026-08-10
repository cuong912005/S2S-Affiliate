using S2S.SharedKernel.Enums;

namespace S2S.Contracts.Reconciliations;

public sealed record CreateReconciliationRequest(
    Guid CampaignId,
    DateOnly FromDate,
    DateOnly ToDate,
    string FileName,
    string ObjectStorageKey);

public sealed record ReconciliationView(
    Guid Id,
    Guid CampaignId,
    DateOnly FromDate,
    DateOnly ToDate,
    AsyncTaskStatus Status,
    int TotalRows,
    int MatchedRows,
    int MismatchedRows,
    DateTime CreatedAt);

public sealed record ReconciliationItemView(
    Guid Id,
    string OrderId,
    string MatchStatus,
    string? Reason,
    decimal? SystemAmount,
    decimal? UploadedAmount);
