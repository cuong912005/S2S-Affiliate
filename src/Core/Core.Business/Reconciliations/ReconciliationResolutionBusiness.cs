using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using S2S.Contracts.Reconciliations;
using S2S.Core.Business.Concurrency;
using S2S.Core.Business.Contexts;
using S2S.Core.Business.Conversions;
using S2S.Core.DataAccess.Repositories.Audit;
using S2S.Core.DataAccess.Repositories.Conversions;
using S2S.Core.DataAccess.Repositories.Reconciliations;
using S2S.Core.Model.Audit;
using S2S.Core.Model.Conversions;
using S2S.Core.Model.Reconciliations;
using S2S.Infrastructure.Database;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Exceptions;
using S2S.SharedKernel.Filtering;
using S2S.SharedKernel.Results;

namespace S2S.Core.Business.Reconciliations;

public static class ReconciliationResolutionServices
{
    public static IServiceCollection AddReconciliationResolutions(this IServiceCollection services) => services
        .AddScoped<IConversionMutationExecutor, ConversionMutationExecutor>()
        .AddScoped<ReconciliationResolutionRepository>()
        .AddScoped<ReconciliationResolutionBusiness>();
}

public sealed class ReconciliationResolutionBusiness(
    ReconciliationResolutionRepository repository, IConversionRepository conversions,
    IConversionMutationExecutor executor, IUnitOfWorkFactory units, IDbExecutor db,
    IAuditLogRepository audits, IUserContext user)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // Mỗi dòng có khóa chống lặp riêng để gửi lại một phần batch không áp quyết định lần nữa.
    public async Task<IReadOnlyList<ReconciliationResolutionView>> ApplyAsync(Guid sessionId, ApplyReconciliationResolutionsRequest request, CancellationToken ct = default)
    {
        Require("reconciliations.resolve");
        _ = await SessionAsync(sessionId, null, ct);
        if (request.Lines is null || request.Lines.Count is < 1 or > 100)
            throw new DomainException("resolution_batch_size", "Moi yeu cau can tu 1 den 100 dong.");
        if (request.Lines.Select(x => x.ItemId).Distinct().Count() != request.Lines.Count
            || request.Lines.Select(x => x.IdempotencyKey).Distinct(StringComparer.Ordinal).Count() != request.Lines.Count)
            throw new DomainException("duplicate_resolution_line", "Khong lap dong hoac idempotency key trong cung yeu cau.");
        foreach (var line in request.Lines)
        {
            Validate(line);
            if (line.Action == ReconciliationResolutionAction.ApproveMatched) Require("conversions.approve");
            if (line.Action == ReconciliationResolutionAction.AdjustMismatch) Require("conversions.adjust");
            var existing = await repository.ByKeyAsync(sessionId, line.IdempotencyKey, null, ct);
            if (existing is not null && existing.RequestHash != Hash(line))
                throw DomainException.Conflict("idempotency_conflict", "Idempotency key da duoc dung voi noi dung khac.");
        }
        var result = new List<ReconciliationResolutionView>();
        foreach (var line in request.Lines) result.Add(await ApplyLineAsync(sessionId, line, ct));
        return result;
    }

    // Lấy danh sách quyết định đối soát theo bộ lọc.
    public async Task<PagedResult<ReconciliationResolutionView>> SearchAsync(Guid sessionId, QueryFilter filter, CancellationToken ct = default)
    {
        Require("reconciliations.read");
        _ = await SessionAsync(sessionId, null, ct);
        if (filter.PageIndex < 1 || filter.PageSize is < 1 or > 200 || filter.PageIndex > 100000)
            throw new DomainException("invalid_paging", "Trang khong hop le.");
        Guid? itemId = null;
        string? status = null;
        foreach (var condition in filter.Conditions)
        {
            if (condition.Operator != FilterOperator.Equal) throw new DomainException("invalid_filter", "Chi ho tro loc Equal.");
            if (condition.Field.Equals("itemId", StringComparison.OrdinalIgnoreCase) && Guid.TryParse(condition.Value?.ToString(), out var parsed)) itemId = parsed;
            else if (condition.Field.Equals("status", StringComparison.OrdinalIgnoreCase) && condition.Value?.ToString() is { } value && value is "Applied" or "Conflict" or "Rejected") status = value;
            else throw new DomainException("invalid_filter", "Bo loc khong duoc ho tro.");
        }
        if (filter.Sorts.Any(x => !x.Field.Equals("createdAt", StringComparison.OrdinalIgnoreCase) || x.Direction != SortDirection.Desc))
            throw new DomainException("invalid_sort", "Chi ho tro thu tu tao moi nhat.");
        var page = await repository.SearchAsync(sessionId, filter.PageIndex, filter.PageSize, itemId, status, ct);
        return new(page.Items.Select(Read).ToArray(), page.PageIndex, page.PageSize, page.TotalItems);
    }

    // Kiểm tra phiên bản lúc so sánh và lúc áp dụng để không điều chỉnh đơn đã thay đổi.
    private async Task<ReconciliationResolutionView> ApplyLineAsync(Guid sessionId, ReconciliationResolutionLineRequest line, CancellationToken ct)
    {
        await using var uow = await units.BeginAsync(cancellationToken: ct);
        var session = await SessionAsync(sessionId, uow.Transaction, ct);
        await repository.LockAsync(sessionId, line.IdempotencyKey, line.ItemId, uow.Transaction, ct);
        var hash = Hash(line);
        var sameKey = await repository.ByKeyAsync(sessionId, line.IdempotencyKey, uow.Transaction, ct);
        if (sameKey is not null)
        {
            if (sameKey.RequestHash != hash) throw DomainException.Conflict("idempotency_conflict", "Idempotency key da duoc dung voi noi dung khac.");
            await uow.CommitAsync(ct);
            return Read(sameKey) with { Replayed = true };
        }
        var item = await repository.GetItemAsync(sessionId, line.ItemId, uow.Transaction, ct)
            ?? throw DomainException.NotFound("reconciliation_item_not_found", "Khong tim thay dong doi soat.");
        var applied = await repository.AppliedAsync(item.Id, uow.Transaction, ct);
        if (applied is not null && applied.RequestHash == hash)
        {
            await uow.CommitAsync(ct);
            return Read(applied) with { Replayed = true };
        }
        var id = Guid.NewGuid();
        var at = DateTime.UtcNow;
        ReconciliationConversionSnapshot? before = null, after = null;
        var status = "Applied";
        string? code = null, message = null;
        await db.ExecuteCommandAsync("savepoint resolution_mutation", transaction: uow.Transaction, cancellationToken: ct);
        try
        {
            if (applied is not null) throw DomainException.Conflict("resolution_already_applied", "Dong da co quyet dinh. Tao phien doi soat moi neu can xu ly tiep.");
            if (session.Stage != ReconciliationStage.Completed)
                throw DomainException.Conflict("comparison_not_completed", "Phien doi soat chua hoan tat.");
            var money = line.Action is ReconciliationResolutionAction.ApproveMatched or ReconciliationResolutionAction.AdjustMismatch;
            if (money)
            {
                if (item.ConversionId is not { } conversionId)
                    throw new DomainException("missing_conversion", "Khong tu tao conversion tu dong thieu.");
                if (item.SystemRowVersion is null)
                    throw DomainException.Conflict("comparison_version_missing", "Ket qua cu khong co version. Hay tao phien doi soat moi.");
                var snapshotVersion = ConcurrencyGuard.Encode(item.SystemRowVersion);
                ConcurrencyGuard.EnsureCurrent(line.ExpectedConversionVersion, snapshotVersion, "ComparisonSnapshot", item.Id);
                var conversion = (await conversions.GetForUpdateAsync([conversionId], uow.Transaction, ct)).SingleOrDefault()
                    ?? throw DomainException.NotFound("conversion_not_found", "Khong tim thay conversion.");
                if (conversion.CampaignId != session.CampaignId)
                    throw DomainException.NotFound("conversion_not_found", "Khong tim thay conversion.");
                ConcurrencyGuard.EnsureCurrent(conversion, snapshotVersion);
                before = Snapshot(conversion);
                var actor = ConversionMutationActor.From(user);
                if (line.Action == ReconciliationResolutionAction.ApproveMatched)
                {
                    if (item.Outcome != ReconciliationOutcome.Matched)
                        throw new DomainException("matched_required", "Chi duyet truc tiep dong khop.");
                    conversion = await executor.ExecuteAsync(new(conversionId, ConversionMutationAction.Approve, snapshotVersion, line.Reason), actor, uow.Transaction, ct);
                }
                else
                {
                    if (item.Outcome is not (ReconciliationOutcome.AmountMismatch or ReconciliationOutcome.MultipleDifferences))
                        throw new DomainException("amount_mismatch_required", "Chi dieu chinh dong co sai lech so tien.");
                    if (!string.Equals(item.SystemCurrency, item.UploadedCurrency, StringComparison.OrdinalIgnoreCase))
                        throw new DomainException("currency_mismatch", "Khong dieu chinh tien giua hai loai tien te.");
                    if (line.SaleAmount.HasValue)
                        conversion = await executor.ExecuteAsync(new(conversionId, ConversionMutationAction.AdjustSaleAmount, snapshotVersion, line.Reason, line.SaleAmount), actor, uow.Transaction, ct);
                    if (line.CommissionAmount.HasValue)
                        conversion = await executor.ExecuteAsync(new(conversionId, ConversionMutationAction.AdjustRevenue, ConcurrencyGuard.Encode(conversion.RowVersion), line.Reason, line.CommissionAmount), actor, uow.Transaction, ct);
                }
                after = Snapshot(conversion);
            }
        }
        catch (DomainException ex)
        {
            await db.ExecuteCommandAsync("rollback to savepoint resolution_mutation", transaction: uow.Transaction, cancellationToken: ct);
            status = ex.StatusCode == 409 ? "Conflict" : "Rejected";
            code = ex.Code;
            message = ex.Message;
            after = null;
        }
        var view = new ReconciliationResolutionView(id, sessionId, item.Id, item.ConversionId, line.Action, status, code, message, before, after, at);
        var json = JsonSerializer.Serialize(view, Json);
        await repository.InsertAsync(id, sessionId, item.Id, item.ConversionId, line.Action.ToString(), line.ExpectedConversionVersion,
            line.IdempotencyKey, hash, status, code, json, user.UserId!.Value, at, uow.Transaction, ct);
        // Ghi nhật ký xử lý thành công và mọi thay đổi trong cùng giao dịch. Khi có xung đột, không ghi nhận thành công.
        if (status == "Applied") await audits.InsertAsync(new AuditLogEntity
        {
            Id = Guid.NewGuid(), ActorId = user.UserId, ActorRole = user.Role, Action = "reconciliation.resolve",
            ObjectType = "ReconciliationResolution", ObjectId = id.ToString(), BeforeJson = before is null ? null : JsonSerializer.Serialize(before, Json),
            AfterJson = JsonSerializer.Serialize(new { resolutionId = id, sessionId, itemId = item.Id, action = line.Action.ToString(), after }, Json),
            CorrelationId = user.CorrelationId, IpAddress = user.IpAddress, UserAgent = user.UserAgent, CreatedAt = at, CreatedBy = user.UserId
        }, uow.Transaction, ct);
        await uow.CommitAsync(ct);
        return view;
    }

    private async Task<ReconciliationEntity> SessionAsync(Guid id, IDbTransaction? transaction, CancellationToken ct)
    {
        var session = await repository.GetSessionAsync(id, transaction, ct)
            ?? throw DomainException.NotFound("reconciliation_not_found", "Khong tim thay doi soat.");
        var owner = await repository.GetAdvertiserAsync(session.CampaignId, transaction, ct);
        if (owner is null || (user.Role == nameof(SystemRole.Advertiser) && owner != user.UserId))
            throw DomainException.NotFound("reconciliation_not_found", "Khong tim thay doi soat.");
        return session;
    }

    private void Require(string permission)
    {
        if (user.UserId is null || (user.Role != nameof(SystemRole.Admin) && user.Role != nameof(SystemRole.Advertiser)) || !user.Permissions.Contains(permission))
            throw new DomainException("forbidden", "Khong co quyen doi soat.", 403);
    }

    private static void Validate(ReconciliationResolutionLineRequest line)
    {
        if (!Enum.IsDefined(line.Action) || line.ItemId == Guid.Empty || string.IsNullOrWhiteSpace(line.IdempotencyKey) || line.IdempotencyKey.Length > 120)
            throw new DomainException("invalid_resolution", "Dong hoac idempotency key khong hop le.");
        if (line.Reason?.Length > 500 || (line.Action != ReconciliationResolutionAction.ApproveMatched && string.IsNullOrWhiteSpace(line.Reason)))
            throw new DomainException("resolution_reason_required", "Can ly do toi da 500 ky tu.");
        if (line.Action == ReconciliationResolutionAction.AdjustMismatch && line.SaleAmount is null && line.CommissionAmount is null)
            throw new DomainException("resolution_amount_required", "Nhap gia tri don hang hoac hoa hong dich.");
        if (line.Action != ReconciliationResolutionAction.AdjustMismatch && (line.SaleAmount.HasValue || line.CommissionAmount.HasValue))
            throw new DomainException("unexpected_resolution_amount", "Thao tac nay khong nhan so tien.");
        if (line.SaleAmount is <= 0 || line.CommissionAmount is < 0
            || line.SaleAmount is > 9999999999999999.99m || line.CommissionAmount is > 9999999999999999.99m
            || (line.SaleAmount.HasValue && decimal.Round(line.SaleAmount.Value, 2) != line.SaleAmount.Value)
            || (line.CommissionAmount.HasValue && decimal.Round(line.CommissionAmount.Value, 2) != line.CommissionAmount.Value))
            throw new DomainException("invalid_resolution_amount", "So tien khong hop le hoac qua hai chu so thap phan.");
    }

    private static string Hash(ReconciliationResolutionLineRequest line) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        JsonSerializer.Serialize(new { line.ItemId, line.Action, line.ExpectedConversionVersion, Reason = line.Reason?.Trim(), line.SaleAmount, line.CommissionAmount }, Json)))).ToLowerInvariant();
    private static ReconciliationResolutionView Read(ReconciliationResolutionRecord row) => JsonSerializer.Deserialize<ReconciliationResolutionView>(row.ResultJson, Json)!;
    private static ReconciliationConversionSnapshot Snapshot(ConversionEntity c) => new(c.Status.ToString(), c.OrderAmount, c.CommissionAmount, c.Currency, ConcurrencyGuard.Encode(c.RowVersion));
}
