using S2S.SharedKernel.Enums;
using S2S.Contracts.Common;

namespace S2S.Contracts.Reconciliations;

public sealed record PrepareReconciliationUploadRequest(
    Guid CampaignId,
    DateOnly FromDate,
    DateOnly ToDate,
    Guid? ProfileId,
    string FileName,
    long FileSize);

public sealed record UploadCompleteRequest(string? ContentType = null, string? Sha256 = null);

public sealed record RetryReconciliationRequest(string? Phase = null);

// Trả task và URL trạng thái để client theo dõi từng lượt xử lý nền thay vì chờ HTTP kéo dài.
public sealed record ReconciliationJobResponse(
    Guid ReconciliationId,
    Guid TaskId,
    AsyncTaskStatus Status,
    ReconciliationStage Stage,
    string StatusUrl);

public sealed record ReconciliationStatusView(
    Guid ReconciliationId,
    AsyncTaskStatus Status,
    ReconciliationStage Stage,
    int ProgressPercent,
    int TotalRows,
    int ValidRows,
    int InvalidRows,
    int MatchedRows,
    int MismatchedRows,
    bool ResultAvailable,
    string? ErrorCode,
    string? ErrorMessage);

public sealed record ReconciliationResultView(
    Guid ReconciliationId,
    ReconciliationStage Stage,
    int TotalRows,
    int ValidRows,
    int InvalidRows,
    int MatchedRows,
    int MismatchedRows,
    int OnlyInSystemRows,
    int OnlyInAdvertiserRows,
    IReadOnlyDictionary<string, int> Outcomes,
    DateTime? SystemSnapshotAt,
    DateTime? CompletedAt,
    bool DownloadAvailable);

public sealed record ReconciliationView(
    Guid Id,
    Guid CampaignId,
    DateOnly FromDate,
    DateOnly ToDate,
    AsyncTaskStatus Status,
    ReconciliationStage Stage,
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

public sealed record ReconciliationItemDetailView(
    Guid Id,
    string OrderId,
    ReconciliationOutcome Outcome,
    string? ReasonCodes,
    Guid? ConversionId,
    int? SourceRowNumber,
    string? SystemStatus,
    string? UploadedStatus,
    decimal? SystemAmount,
    decimal? UploadedAmount,
    string? SystemCurrency,
    string? UploadedCurrency,
    DateTime? SystemConvertedAt,
    DateTime? UploadedConvertedAt,
    decimal? AmountDifference,
    string? SystemRowVersion = null);

public sealed record ReconciliationImportRowView(
    Guid Id,
    int RowNumber,
    string? OrderId,
    string? Status,
    decimal? OrderAmount,
    string? Currency,
    DateTime? ConvertedAt,
    string ValidationStatus,
    IReadOnlyList<string> ErrorCodes);

public sealed record UpsertReconciliationProfileRequest(
    Guid? AdvertiserId,
    string Name,
    IReadOnlyDictionary<string, string> ColumnMapping,
    IReadOnlyDictionary<string, string> StatusMapping,
    string Timezone = "UTC",
    string Culture = "en-US",
    decimal AmountTolerance = 0,
    int HeaderRow = 1,
    string? SheetName = null,
    bool IsActive = true) : VersionedRequest;

public sealed record ReconciliationProfileView(Guid Id, Guid AdvertiserId, string Name, IReadOnlyDictionary<string, string> ColumnMapping, IReadOnlyDictionary<string, string> StatusMapping, string Timezone, string Culture, decimal AmountTolerance, int HeaderRow, string? SheetName, int Version, bool IsActive) : VersionedView;
