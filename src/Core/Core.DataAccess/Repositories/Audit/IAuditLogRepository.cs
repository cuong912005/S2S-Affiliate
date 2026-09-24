using S2S.Core.Model.Audit;

namespace S2S.Core.DataAccess.Repositories.Audit;

public interface IAuditLogRepository : IBaseRepository<AuditLogEntity, Guid>
{
}
