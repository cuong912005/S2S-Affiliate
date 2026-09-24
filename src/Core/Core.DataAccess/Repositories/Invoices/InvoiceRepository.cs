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

    public Task<InvoiceEntity?> GetByPublisherPeriodAsync(Guid publisherId, DateOnly periodFrom, DateOnly periodTo, CancellationToken cancellationToken = default)
    {
        const string sql = """
            select *
            from invoices
            where publisher_id = @publisherId
              and period_from = @periodFrom
              and period_to = @periodTo
              and is_deleted = false
            """;

        return _dbExecutor.QuerySingleAsync<InvoiceEntity>(sql, new { publisherId, periodFrom, periodTo }, cancellationToken: cancellationToken);
    }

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
                updated_by = @updatedBy
            where id = @invoiceId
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
