using System.Data;
using S2S.Core.Model.Invoices;
using S2S.SharedKernel.Enums;

namespace S2S.Core.DataAccess.Repositories.Invoices;

public interface IInvoiceRepository : IBaseRepository<InvoiceEntity, Guid>
{
    Task<InvoiceEntity?> GetByPublisherPeriodAsync(Guid publisherId, DateOnly periodFrom, DateOnly periodTo, CancellationToken cancellationToken = default);

    Task<int> ChangeStatusAsync(
        Guid invoiceId,
        InvoiceStatus status,
        DateTime? issuedAt,
        DateTime? paidAt,
        string? paymentReference,
        Guid? updatedBy,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default);
}
