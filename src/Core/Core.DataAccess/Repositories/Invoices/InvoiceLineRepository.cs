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

    // Vẫn hiển thị dòng đã giải phóng của hóa đơn hủy để giữ lịch sử số liệu gốc.
    public Task<IReadOnlyList<InvoiceLineEntity>> GetByInvoiceIdAsync(Guid invoiceId, CancellationToken cancellationToken = default)
    {
        const string sql = """
            select il.*
            from invoice_lines il join invoices i on i.id = il.invoice_id
            where il.invoice_id = @invoiceId
              and (il.is_deleted = false or i.status = 4)
            order by il.created_at asc
            """;

        return _dbExecutor.QueryAsync<InvoiceLineEntity>(sql, new { invoiceId }, cancellationToken: cancellationToken);
    }

    // Chèn các dòng giữ chỗ cho các đơn trong hóa đơn.
    public async Task InsertManyAsync(IReadOnlyList<InvoiceLineEntity> lines, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
    {
        foreach (var line in lines)
        {
            await InsertAsync(line, transaction, cancellationToken);
        }
    }

    public Task<IReadOnlyList<InvoiceLineEntity>> GetForInvoiceAsync(Guid invoiceId, IDbTransaction transaction, CancellationToken cancellationToken = default) =>
        _dbExecutor.QueryAsync<InvoiceLineEntity>("select * from invoice_lines where invoice_id = @invoiceId and not is_deleted order by conversion_id", new { invoiceId }, transaction, cancellationToken);

    // Xóa mềm liên kết để đơn có thể lập hóa đơn lại mà lịch sử kỳ cũ vẫn truy vết được.
    public async Task ReleaseAsync(Guid invoiceId, IDbTransaction transaction, CancellationToken cancellationToken = default)
    {
        await _dbExecutor.ExecuteCommandAsync("update invoice_lines set is_deleted = true, updated_at = clock_timestamp() where invoice_id = @invoiceId and not is_deleted", new { invoiceId }, transaction, cancellationToken);
    }
}
