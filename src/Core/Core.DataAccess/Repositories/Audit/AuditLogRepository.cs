using S2S.Core.Model.Audit;
using S2S.Infrastructure.Database;

namespace S2S.Core.DataAccess.Repositories.Audit;

public sealed class AuditLogRepository(IDbExecutor dbExecutor)
    : BaseRepository<AuditLogEntity, Guid>(dbExecutor), IAuditLogRepository;
