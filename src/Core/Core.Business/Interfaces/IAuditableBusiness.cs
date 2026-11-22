using System.Data;
using S2S.Core.Business.Auditing;

namespace S2S.Core.Business.Interfaces;

// Cho phép audit tham gia giao dịch nghiệp vụ để không lưu lịch sử cho thay đổi bị rollback.
public interface IAuditableBusiness
{
    Task WriteAuditAsync(AuditContext context, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
}
