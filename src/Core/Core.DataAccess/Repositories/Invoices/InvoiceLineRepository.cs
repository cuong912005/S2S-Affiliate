using System.Data;
using S2S.Core.Model.Invoices;
using S2S.Infrastructure.Database;

namespace S2S.Core.DataAccess.Repositories.Invoices;

public sealed class InvoiceLineRepository : BaseRepository<InvoiceLineEntity, Guid>, IInvoiceLineRepository
{
    private readonly IDbExecutor _dbExecutor;

    public InvoiceLineRepository(IDbExecutor dbExecutor)
        : base(dbExecutor)
    {
        _dbExecutor = dbExecutor;
    }

    public Task<IReadOnlyList<InvoiceLineEntity>> GetByInvoiceIdAsync(Guid invoiceId, CancellationToken cancellationToken = default)
    {
        const string sql = """
            select *
            from invoice_lines
            where invoice_id = @invoiceId
              and is_deleted = false
            order by created_at asc
            """;

        return _dbExecutor.QueryAsync<InvoiceLineEntity>(sql, new { invoiceId }, cancellationToken: cancellationToken);
    }

    public async Task InsertManyAsync(IReadOnlyList<InvoiceLineEntity> lines, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
    {
        foreach (var line in lines)
        {
            await InsertAsync(line, transaction, cancellationToken);
        }
    }
}
