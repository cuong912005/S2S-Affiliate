using S2S.Core.Model.Conversions;
using S2S.SharedKernel.Enums;

namespace S2S.Core.Business.Reconciliations;

public sealed record ReconciliationMatchResult(ReconciliationOutcome Outcome, string Reason, decimal? AmountDifference);

public interface IReconciliationMatcher
{
    ReconciliationMatchResult Match(NormalizedImportRow? uploaded, ConversionEntity? system, DateTime fromUtc, DateTime toUtc, decimal tolerance);
}

public sealed class ReconciliationMatcher : IReconciliationMatcher
{
    // Dung sai tiền và cận ngày trên loại trừ giúp so sánh nhất quán giữa các kỳ đối soát.
    public ReconciliationMatchResult Match(NormalizedImportRow? uploaded, ConversionEntity? system, DateTime fromUtc, DateTime toUtc, decimal tolerance)
    {
        if (uploaded is null) return new(ReconciliationOutcome.OnlyInSystem, "only_in_system", null);
        if (!uploaded.IsValid) return new(ReconciliationOutcome.InvalidRow, string.Join(',', uploaded.Errors), null);
        if (system is null) return new(uploaded.IsDuplicate ? ReconciliationOutcome.DuplicateInFile : ReconciliationOutcome.OnlyInAdvertiser, uploaded.IsDuplicate ? "duplicate_in_file" : "only_in_advertiser", null);
        var differences = new List<string>();
        var diff = uploaded.OrderAmount - system.OrderAmount;
        if (!string.Equals(uploaded.Status, system.Status.ToString(), StringComparison.OrdinalIgnoreCase)) differences.Add("status");
        if (!string.Equals(uploaded.Currency, system.Currency, StringComparison.OrdinalIgnoreCase)) differences.Add("currency");
        if (diff.HasValue && Math.Abs(diff.Value) > tolerance) differences.Add("amount");
        if (uploaded.ConvertedAt is null || uploaded.ConvertedAt < fromUtc || uploaded.ConvertedAt >= toUtc) differences.Add("date");
        if (differences.Count == 0) return new(ReconciliationOutcome.Matched, "matched", 0);
        if (differences.Count > 1) return new(ReconciliationOutcome.MultipleDifferences, string.Join(',', differences), diff);
        return differences[0] switch { "amount" => new(ReconciliationOutcome.AmountMismatch, "amount_mismatch", diff), "status" => new(ReconciliationOutcome.StatusMismatch, "status_mismatch", diff), "currency" => new(ReconciliationOutcome.CurrencyMismatch, "currency_mismatch", diff), _ => new(ReconciliationOutcome.DateOutOfRange, "date_out_of_range", diff) };
    }
}
