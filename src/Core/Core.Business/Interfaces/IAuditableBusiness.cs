using System.Data;
using S2S.Core.Business.Auditing;

namespace S2S.Core.Business.Interfaces;

public interface IAuditableBusiness
{
    Task WriteAuditAsync(AuditContext context, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
}
