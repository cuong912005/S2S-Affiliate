using S2S.Contracts.Invoices;
using S2S.SharedKernel.Filtering;
using S2S.SharedKernel.Results;

namespace S2S.Core.Business.Interfaces;

// Tách lập, phát hành và trả tiền để hóa đơn không bỏ qua bước kiểm tra dữ liệu chốt.
public interface IInvoiceBusiness
{
    Task<InvoiceView?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    Task<PagedResult<InvoiceView>> GetPagedAsync(QueryFilter filter, CancellationToken cancellationToken = default);

    Task<Guid> GenerateAsync(GenerateInvoiceRequest request, CancellationToken cancellationToken = default);

    Task IssueAsync(Guid id, CancellationToken cancellationToken = default);

    Task MarkPaidAsync(Guid id, MarkInvoicePaidRequest request, CancellationToken cancellationToken = default);

    Task CancelAsync(Guid id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<InvoiceLineView>> GetLinesAsync(Guid id, CancellationToken cancellationToken = default);
}
