using S2S.Core.Model.Audit;

namespace S2S.Core.DataAccess.Repositories.Audit;

// Cho phép caller truyền giao dịch để audit không tồn tại riêng khi nghiệp vụ rollback.
public interface IAuditLogRepository : IBaseRepository<AuditLogEntity, Guid>
{
}
