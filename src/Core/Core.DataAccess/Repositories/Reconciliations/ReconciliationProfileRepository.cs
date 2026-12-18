using S2S.Core.Model.Reconciliations;
using S2S.Infrastructure.Database;
using System.Data;

namespace S2S.Core.DataAccess.Repositories.Reconciliations;

public sealed class ReconciliationProfileRepository(IDbExecutor db) : BaseRepository<ReconciliationProfileEntity, Guid>(db), IReconciliationProfileRepository
{
    public Task<ReconciliationProfileEntity?> GetActiveForAdvertiserAsync(Guid profileId, Guid advertiserId, CancellationToken cancellationToken = default)
        => db.QuerySingleAsync<ReconciliationProfileEntity>("select * from reconciliation_profiles where id=@profileId and advertiser_id=@advertiserId and is_active=true and is_deleted=false", new { profileId, advertiserId }, cancellationToken: cancellationToken);

    // Đọc các cấu hình ánh xạ đang hoạt động trong phạm vi yêu cầu.
    public Task<IReadOnlyList<ReconciliationProfileEntity>> GetActiveListAsync(Guid? advertiserId, CancellationToken cancellationToken = default)
        => db.QueryAsync<ReconciliationProfileEntity>("select * from reconciliation_profiles where is_active=true and is_deleted=false and (@advertiserId is null or advertiser_id=@advertiserId) order by name", new { advertiserId }, cancellationToken: cancellationToken);

    // Chèn cấu hình ánh xạ vào bảng profile đối soát.
    public async Task<Guid> InsertProfileAsync(ReconciliationProfileEntity entity, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
    {
        entity.Id = entity.Id == Guid.Empty ? Guid.NewGuid() : entity.Id;
        entity.CreatedAt = entity.CreatedAt == default ? DateTime.UtcNow : entity.CreatedAt;
        entity.RowVersion = System.Security.Cryptography.RandomNumberGenerator.GetBytes(16);
        const string sql = """
            insert into reconciliation_profiles
              (id,advertiser_id,name,mapping_json,status_mapping_json,timezone,culture,amount_tolerance,header_row,sheet_name,version,is_active,created_at,created_by,is_deleted,row_version)
            values (@Id,@AdvertiserId,@Name,cast(@MappingJson as jsonb),cast(@StatusMappingJson as jsonb),@Timezone,@Culture,@AmountTolerance,@HeaderRow,@SheetName,@Version,@IsActive,@CreatedAt,@CreatedBy,false,@RowVersion)
            returning id
            """;
        return (await db.QuerySingleAsync<Guid>(sql, entity, transaction, cancellationToken))!;
    }

    // Đổi row version ngay khi ghi để các màn hình đang giữ cấu hình cũ nhận xung đột.
    public async Task UpdateProfileAsync(ReconciliationProfileEntity entity, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
    {
        const string sql = """
            update reconciliation_profiles set name=@Name,mapping_json=cast(@MappingJson as jsonb),status_mapping_json=cast(@StatusMappingJson as jsonb),
              timezone=@Timezone,culture=@Culture,amount_tolerance=@AmountTolerance,header_row=@HeaderRow,sheet_name=@SheetName,
              version=@Version,is_active=@IsActive,updated_at=@UpdatedAt,updated_by=@UpdatedBy,row_version=@NextRowVersion
            where id=@Id and row_version is not distinct from @RowVersion and is_deleted=false
            """;
        entity.UpdatedAt = DateTime.UtcNow;
        var next = System.Security.Cryptography.RandomNumberGenerator.GetBytes(16);
        var changed = await db.ExecuteCommandAsync(sql, new { entity.Id, entity.Name, entity.MappingJson, entity.StatusMappingJson, entity.Timezone, entity.Culture, entity.AmountTolerance, entity.HeaderRow, entity.SheetName, entity.Version, entity.IsActive, entity.UpdatedAt, entity.UpdatedBy, entity.RowVersion, NextRowVersion = next }, transaction, cancellationToken);
        if (changed != 1) throw new S2S.SharedKernel.Exceptions.OptimisticConcurrencyException(nameof(ReconciliationProfileEntity), entity.Id);
        entity.RowVersion = next;
    }
}
