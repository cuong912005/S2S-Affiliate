using S2S.Core.Model.Reconciliations;
using S2S.Infrastructure.Database;
using S2S.SharedKernel.Filtering;
using S2S.SharedKernel.Results;
using System.Data;
namespace S2S.Core.DataAccess.Repositories.Reconciliations;
public sealed class ReconciliationImportRowRepository(IDbExecutor db) : BaseRepository<ReconciliationImportRowEntity, Guid>(db), IReconciliationImportRowRepository
{
    // Bỏ qua dòng đã lưu theo số dòng gốc để việc phát lại batch không nhân bản dữ liệu nhập.
    public async Task InsertBatchAsync(Guid reconciliationId, IReadOnlyList<ReconciliationImportRowEntity> rows, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
    {
        if (rows.Count == 0) return;
        const string sql = """
            insert into reconciliation_import_rows
                (id,reconciliation_id,row_number,normalized_order_id,normalized_status,normalized_amount,
                 normalized_currency,normalized_converted_at,validation_status,error_codes,raw_json,
                 created_at,created_by,is_deleted,row_version)
            select id,@reconciliationId,row_number,order_id,status,amount,currency,converted_at,
                   validation_status,cast(error_codes as jsonb),cast(raw_json as jsonb),created_at,created_by,false,row_version
            from unnest(@ids::uuid[],@rowNumbers::integer[],@orderIds::text[],@statuses::text[],@amounts::numeric[],
                        @currencies::text[],@convertedAts::timestamptz[],@validationStatuses::text[],
                        @errorCodes::text[],@rawJson::text[],@createdAts::timestamptz[],@createdBys::uuid[],@rowVersions::bytea[])
              as x(id,row_number,order_id,status,amount,currency,converted_at,validation_status,error_codes,raw_json,created_at,created_by,row_version)
            on conflict (reconciliation_id,row_number) do nothing
            """;
        await db.ExecuteCommandAsync(sql, new
        {
            reconciliationId,
            ids = rows.Select(x => x.Id == Guid.Empty ? Guid.NewGuid() : x.Id).ToArray(),
            rowNumbers = rows.Select(x => x.RowNumber).ToArray(),
            orderIds = rows.Select(x => x.NormalizedOrderId).ToArray(),
            statuses = rows.Select(x => x.NormalizedStatus).ToArray(),
            amounts = rows.Select(x => x.NormalizedAmount).ToArray(),
            currencies = rows.Select(x => x.NormalizedCurrency).ToArray(),
            convertedAts = rows.Select(x => x.NormalizedConvertedAt).ToArray(),
            validationStatuses = rows.Select(x => x.ValidationStatus).ToArray(),
            errorCodes = rows.Select(x => x.ErrorCodes ?? "[]").ToArray(),
            rawJson = rows.Select(x => x.RawJson ?? "null").ToArray(),
            createdAts = rows.Select(x => x.CreatedAt == default ? DateTime.UtcNow : x.CreatedAt).ToArray(),
            createdBys = rows.Select(x => x.CreatedBy).ToArray(),
            rowVersions = rows.Select(_ => System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)).ToArray()
        }, transaction, cancellationToken);
    }

    // Lấy dữ liệu phân trang các dòng đã đọc từ tệp đối soát.
    public async Task<PagedResult<ReconciliationImportRowEntity>> GetPagedAsync(Guid reconciliationId, QueryFilter filter, CancellationToken cancellationToken = default)
    {
        var pageSize = Math.Clamp(filter.PageSize, 1, 200);
        var pageIndex = Math.Max(1, filter.PageIndex);
        var offset = (pageIndex - 1) * pageSize;
        var validation = filter.Conditions.FirstOrDefault(x => x.Field.Equals("validationStatus", StringComparison.OrdinalIgnoreCase))?.Value?.ToString();
        const string where = "reconciliation_id=@reconciliationId and is_deleted=false and (@validation is null or validation_status=@validation) and (@search is null or normalized_order_id ilike @search)";
        var parameters = new { reconciliationId, validation, search = string.IsNullOrWhiteSpace(filter.Search) ? null : $"%{filter.Search.Trim()}%", pageSize, offset };
        var items = await db.QueryAsync<ReconciliationImportRowEntity>($"select * from reconciliation_import_rows where {where} order by row_number limit @pageSize offset @offset", parameters, cancellationToken: cancellationToken);
        var total = await db.QuerySingleAsync<long>($"select count(*) from reconciliation_import_rows where {where}", parameters, cancellationToken: cancellationToken);
        return new(items, pageIndex, pageSize, total);
    }

    public Task DeleteByReconciliationIdAsync(Guid reconciliationId, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
        => db.ExecuteCommandAsync("delete from reconciliation_import_rows where reconciliation_id=@reconciliationId", new { reconciliationId }, transaction, cancellationToken);
}
