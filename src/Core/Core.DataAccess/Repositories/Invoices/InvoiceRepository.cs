using System.Data;
using S2S.Core.Model.Invoices;
using S2S.Infrastructure.Database;
using S2S.SharedKernel.Enums;

namespace S2S.Core.DataAccess.Repositories.Invoices;

public sealed class InvoiceRepository : BaseRepository<InvoiceEntity, Guid>, IInvoiceRepository
{
    private readonly IDbExecutor _dbExecutor;

    public InvoiceRepository(IDbExecutor dbExecutor)
        : base(dbExecutor)
    {
        _dbExecutor = dbExecutor;
    }

    public async Task LockPublisherAsync(Guid publisherId, IDbTransaction transaction, CancellationToken cancellationToken = default)
    {
        // Các luồng tạo hóa đơn vẫn chạy tuần tự với nhau, còn tham chiếu khóa ngoại
        // từ khiếu nại có thể lấy khóa KEY SHARE mà không đảo thứ tự lấy khóa.
        await _dbExecutor.QuerySingleAsync<Guid>("select id from users where id = @publisherId for no key update", new { publisherId }, transaction, cancellationToken);
    }

    // Khóa dòng hóa đơn trước khi kiểm tra hoặc cập nhật trạng thái.
    public Task<InvoiceEntity?> GetForUpdateAsync(Guid id, IDbTransaction transaction, CancellationToken cancellationToken = default) =>
        _dbExecutor.QuerySingleAsync<InvoiceEntity>("select * from invoices where id = @id and not is_deleted for update", new { id }, transaction, cancellationToken);

    // Tách hóa đơn theo tiền tệ để không cộng các khoản hoa hồng khác đơn vị.
    public Task<InvoiceEntity?> GetByPublisherPeriodAsync(Guid publisherId, DateOnly periodFrom, DateOnly periodTo, string currency, IDbTransaction transaction, CancellationToken cancellationToken = default)
    {
        const string sql = """
            select *
            from invoices
            where publisher_id = @publisherId
              and period_from = @periodFrom
              and period_to = @periodTo
              and currency = @currency
              and status <> 4
              and is_deleted = false
            """;

        return _dbExecutor.QuerySingleAsync<InvoiceEntity>(sql, new { publisherId, periodFrom, periodTo, currency }, transaction, cancellationToken);
    }

    // Ghi trạng thái, mốc thời gian và thông tin thanh toán của hóa đơn.
    public Task<int> ChangeStatusAsync(
        Guid invoiceId,
        InvoiceStatus status,
        DateTime? issuedAt,
        DateTime? paidAt,
        string? paymentReference,
        Guid? updatedBy,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            update invoices
            set status = @status,
                issued_at = coalesce(@issuedAt, issued_at),
                paid_at = coalesce(@paidAt, paid_at),
                payment_reference = coalesce(@paymentReference, payment_reference),
                updated_at = @updatedAt,
                updated_by = @updatedBy,
                row_version = decode(md5(random()::text || clock_timestamp()::text), 'hex')
            where id = @invoiceId and not is_deleted
              and ((@status = 2 and status = 1) or (@status = 3 and status = 2) or (@status = 4 and status in (1, 2)))
            """;

        return _dbExecutor.ExecuteCommandAsync(
            sql,
            new
            {
                invoiceId,
                status,
                issuedAt,
                paidAt,
                paymentReference,
                updatedAt = DateTime.UtcNow,
                updatedBy
            },
            transaction,
            cancellationToken);
    }
}
