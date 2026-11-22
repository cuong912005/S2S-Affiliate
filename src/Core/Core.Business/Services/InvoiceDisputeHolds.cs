using System.Data;
using Dapper;

namespace S2S.Core.Business.Services;

// Khoản đang khiếu nại cần được giữ lại trước khi hóa đơn đi vào bước thanh toán.
internal static class InvoiceDisputeHolds
{
    internal static async Task<HashSet<Guid>> QueryDisputeHoldsAsync(this IDbConnection connection,Guid[] ids,IDbTransaction transaction,CancellationToken ct)
    {
        var held=await connection.QueryAsync<Guid>(new CommandDefinition("select distinct conversion_id from disputes where conversion_id=any(@ids) and hold_active",new { ids },transaction,cancellationToken:ct));
        return held.ToHashSet();
    }
}
