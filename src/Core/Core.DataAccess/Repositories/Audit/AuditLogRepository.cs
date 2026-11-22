using S2S.Core.Model.Audit;
using S2S.Infrastructure.Database;

namespace S2S.Core.DataAccess.Repositories.Audit;

// Audit dùng cùng cơ chế lưu trữ để có thể tham gia giao dịch của thao tác được ghi nhận.
public sealed class AuditLogRepository(IDbExecutor dbExecutor)
    : BaseRepository<AuditLogEntity, Guid>(dbExecutor), IAuditLogRepository;
