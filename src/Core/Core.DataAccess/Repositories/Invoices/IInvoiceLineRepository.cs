using System.Data;
using S2S.Core.Model.Invoices;

namespace S2S.Core.DataAccess.Repositories.Invoices;

// Giải phóng dòng hóa đơn trong giao dịch hủy để đơn được xét lại cho kỳ thanh toán sau.
public interface IInvoiceLineRepository : IBaseRepository<InvoiceLineEntity, Guid>
{
    Task<IReadOnlyList<InvoiceLineEntity>> GetByInvoiceIdAsync(Guid invoiceId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<InvoiceLineEntity>> GetForInvoiceAsync(Guid invoiceId, IDbTransaction transaction, CancellationToken cancellationToken = default);
    Task ReleaseAsync(Guid invoiceId, IDbTransaction transaction, CancellationToken cancellationToken = default);

    Task InsertManyAsync(IReadOnlyList<InvoiceLineEntity> lines, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
}
