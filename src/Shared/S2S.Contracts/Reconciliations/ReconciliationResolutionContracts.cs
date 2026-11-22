using System.Text.Json.Serialization;

namespace S2S.Contracts.Reconciliations;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ReconciliationResolutionAction { ApproveMatched, AdjustMismatch, Ignore, RequestInvestigation }

// Phiên bản đơn là bản tại lúc so sánh để quyết định không áp lên dữ liệu đã đổi.
public sealed record ReconciliationResolutionLineRequest(
    Guid ItemId,
    ReconciliationResolutionAction Action,
    string IdempotencyKey,
    string? ExpectedConversionVersion = null,
    string? Reason = null,
    decimal? SaleAmount = null,
    decimal? CommissionAmount = null);

public sealed record ApplyReconciliationResolutionsRequest(IReadOnlyList<ReconciliationResolutionLineRequest> Lines);

public sealed record ReconciliationConversionSnapshot(string Status, decimal OrderAmount, decimal CommissionAmount, string Currency, string RowVersion);

public sealed record ReconciliationResolutionView(
    Guid Id,
    Guid ReconciliationId,
    Guid ItemId,
    Guid? ConversionId,
    ReconciliationResolutionAction Action,
    string Status,
    string? ErrorCode,
    string? ErrorMessage,
    ReconciliationConversionSnapshot? Before,
    ReconciliationConversionSnapshot? After,
    DateTime CreatedAt,
    bool Replayed = false,
    bool Retryable = false);
