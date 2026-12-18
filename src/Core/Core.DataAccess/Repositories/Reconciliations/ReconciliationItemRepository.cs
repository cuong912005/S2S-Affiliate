using S2S.Core.Model.Reconciliations;
using S2S.Infrastructure.Database;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Filtering;
using S2S.SharedKernel.Results;
using System.Data;

namespace S2S.Core.DataAccess.Repositories.Reconciliations;

public sealed class ReconciliationItemRepository : BaseRepository<ReconciliationItemEntity, Guid>, IReconciliationItemRepository
{
    private readonly IDbExecutor _dbExecutor;

    public ReconciliationItemRepository(IDbExecutor dbExecutor)
        : base(dbExecutor)
    {
        _dbExecutor = dbExecutor;
    }

    // Đọc các dòng kết quả theo mã phiên đối soát.
    public Task<IReadOnlyList<ReconciliationItemEntity>> GetByReconciliationIdAsync(Guid reconciliationId, CancellationToken cancellationToken = default)
    {
        const string sql = """
            select *
            from reconciliation_items
            where reconciliation_id = @reconciliationId
              and is_deleted = false
            order by created_at asc
            """;

        return _dbExecutor.QueryAsync<ReconciliationItemEntity>(sql, new { reconciliationId }, cancellationToken: cancellationToken);
    }

    // Lấy dữ liệu phân trang kết quả so sánh của phiên.
    public async Task<PagedResult<ReconciliationItemEntity>> GetPagedAsync(Guid reconciliationId, QueryFilter filter, CancellationToken cancellationToken = default)
    {
        var pageSize = Math.Clamp(filter.PageSize, 1, 200);
        var pageIndex = Math.Max(1, filter.PageIndex);
        var offset = (pageIndex - 1) * pageSize;
        var outcomeValue = filter.Conditions.FirstOrDefault(x => x.Field.Equals("outcome", StringComparison.OrdinalIgnoreCase))?.Value?.ToString();
        int? outcome = Enum.TryParse<ReconciliationOutcome>(outcomeValue, true, out var parsed) ? (int)parsed : null;
        const string where = "reconciliation_id=@reconciliationId and is_deleted=false and (@outcome is null or outcome=@outcome) and (@search is null or order_id ilike @search or reason ilike @search)";
        var parameters = new { reconciliationId, outcome, search = string.IsNullOrWhiteSpace(filter.Search) ? null : $"%{filter.Search.Trim()}%", pageSize, offset };
        var items = await _dbExecutor.QueryAsync<ReconciliationItemEntity>($"select * from reconciliation_items where {where} order by source_row_number nulls last, order_id limit @pageSize offset @offset", parameters, cancellationToken: cancellationToken);
        var total = await _dbExecutor.QuerySingleAsync<long>($"select count(*) from reconciliation_items where {where}", parameters, cancellationToken: cancellationToken);
        return new(items, pageIndex, pageSize, total);
    }

    // Đếm kết quả theo từng nhóm sai lệch của phiên.
    public async Task<IReadOnlyDictionary<string, int>> GetOutcomeCountsAsync(Guid reconciliationId, CancellationToken cancellationToken = default)
    {
        var rows = await _dbExecutor.QueryAsync<OutcomeCount>("select outcome, count(*)::integer count from reconciliation_items where reconciliation_id=@reconciliationId and is_deleted=false group by outcome", new { reconciliationId }, cancellationToken: cancellationToken);
        return rows.ToDictionary(x => Enum.IsDefined(typeof(ReconciliationOutcome), x.Outcome) ? ((ReconciliationOutcome)x.Outcome).ToString() : x.Outcome.ToString(), x => x.Count);
    }

    // Xóa và dựng kết quả cùng giao dịch để retry không trộn snapshot của hai lần so sánh.
    public async Task ReplaceComparisonResultsAsync(Guid reconciliationId, IDbTransaction transaction, CancellationToken cancellationToken = default)
    {
        await _dbExecutor.ExecuteCommandAsync("delete from reconciliation_items where reconciliation_id=@reconciliationId", new { reconciliationId }, transaction, cancellationToken);
        const string sql = """
            with session as (
                select r.id, r.campaign_id,
                       (r.from_date::timestamp at time zone coalesce(nullif(r.profile_snapshot_json::jsonb->>'Timezone',''),'UTC')) as from_utc,
                       ((r.to_date + 1)::timestamp at time zone coalesce(nullif(r.profile_snapshot_json::jsonb->>'Timezone',''),'UTC')) as to_utc,
                       coalesce((r.profile_snapshot_json::jsonb->>'AmountTolerance')::numeric,0) as tolerance
                from reconciliations r
                where r.id=@reconciliationId
            ),
            system_rows as (
                select c.id conversion_id,c.row_version system_row_version,c.order_id,c.order_amount,c.currency,c.converted_at,
                       case c.status when 1 then 'Pending' when 2 then 'Approved' when 3 then 'Rejected'
                         when 4 then 'Fraud' when 5 then 'Paid' when 6 then 'Cancelled'
                         when 7 then 'Refunded' when 8 then 'PartiallyRefunded' else c.status::text end system_status
                from conversions c cross join session s
                where c.campaign_id=s.campaign_id and c.converted_at>=s.from_utc and c.converted_at<s.to_utc and c.is_deleted=false
            ),
            upload_rows as (
                select i.* from reconciliation_import_rows i
                where i.reconciliation_id=@reconciliationId and i.validation_status='Valid' and i.is_deleted=false
            ),
            joined as (
                select s.conversion_id,s.system_row_version,u.row_number,coalesce(s.order_id,u.normalized_order_id,'') order_id,
                       s.system_status,u.normalized_status uploaded_status,s.order_amount system_amount,u.normalized_amount uploaded_amount,
                       s.currency system_currency,u.normalized_currency uploaded_currency,s.converted_at system_converted_at,
                       u.normalized_converted_at uploaded_converted_at,(u.normalized_amount-s.order_amount) amount_difference,
                       s.conversion_id is null only_advertiser,u.id is null only_system,
                       s.system_status is distinct from u.normalized_status status_diff,
                       upper(s.currency) is distinct from upper(u.normalized_currency) currency_diff,
                       abs(coalesce(u.normalized_amount,0)-coalesce(s.order_amount,0)) > cfg.tolerance amount_diff,
                       (u.normalized_converted_at < cfg.from_utc or u.normalized_converted_at >= cfg.to_utc) date_diff
                from system_rows s full outer join upload_rows u on u.normalized_order_id=s.order_id cross join session cfg
            ),
            classified as (
                select *,case
                    when only_system then 6 when only_advertiser then 7
                    when ((status_diff::int)+(currency_diff::int)+(amount_diff::int)+(date_diff::int))=0 then 1
                    when ((status_diff::int)+(currency_diff::int)+(amount_diff::int)+(date_diff::int))>1 then 10
                    when amount_diff then 2 when status_diff then 3 when currency_diff then 4 else 5 end outcome,
                    array_remove(array[
                      case when only_system then 'only_in_system' end,case when only_advertiser then 'only_in_advertiser' end,
                      case when status_diff and not only_system and not only_advertiser then 'status_mismatch' end,
                      case when amount_diff and not only_system and not only_advertiser then 'amount_mismatch' end,
                      case when currency_diff and not only_system and not only_advertiser then 'currency_mismatch' end,
                      case when date_diff and not only_system and not only_advertiser then 'date_out_of_range' end
                    ],null) reasons
                from joined
            )
            insert into reconciliation_items
              (id,reconciliation_id,order_id,conversion_id,system_row_version,source_row_number,outcome,reason_codes,match_status,reason,
               system_amount,uploaded_amount,system_status,uploaded_status,system_currency,uploaded_currency,
               system_converted_at,uploaded_converted_at,amount_difference,created_at,is_deleted,row_version)
            select gen_random_uuid(),@reconciliationId,order_id,conversion_id,system_row_version,row_number,outcome,to_jsonb(reasons),
              case outcome when 1 then 'Matched' when 2 then 'AmountMismatch' when 3 then 'StatusMismatch'
                when 4 then 'CurrencyMismatch' when 5 then 'DateOutOfRange' when 6 then 'OnlyInSystem'
                when 7 then 'OnlyInAdvertiser' else 'MultipleDifferences' end,
              array_to_string(reasons,','),system_amount,uploaded_amount,system_status,uploaded_status,
              system_currency,uploaded_currency,system_converted_at,uploaded_converted_at,amount_difference,now(),false,uuid_send(gen_random_uuid())
            from classified;

            insert into reconciliation_items
              (id,reconciliation_id,order_id,source_row_number,outcome,reason_codes,match_status,reason,
               uploaded_amount,uploaded_status,uploaded_currency,uploaded_converted_at,created_at,is_deleted,row_version)
            select gen_random_uuid(),@reconciliationId,coalesce(normalized_order_id,''),row_number,
              case when error_codes ? 'duplicate_order_id' then 8 else 9 end,error_codes,
              case when error_codes ? 'duplicate_order_id' then 'DuplicateInFile' else 'InvalidRow' end,
              (select string_agg(value,',') from jsonb_array_elements_text(coalesce(error_codes,'[]'::jsonb))),
              normalized_amount,normalized_status,normalized_currency,normalized_converted_at,now(),false,uuid_send(gen_random_uuid())
            from reconciliation_import_rows
            where reconciliation_id=@reconciliationId and validation_status='Invalid' and is_deleted=false;
            """;
        await _dbExecutor.ExecuteScriptAsync(sql, new { reconciliationId }, transaction, cancellationToken);
    }

    private sealed record OutcomeCount(int Outcome, int Count);
}
