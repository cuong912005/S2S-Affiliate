using System.Data;
using S2S.Core.Model.Users;

namespace S2S.Core.DataAccess.Repositories.Users;

// Upsert dùng phiên bản để lần lưu cấu hình đồng thời không ghi đè lựa chọn mới hơn.
public interface IUserSettingsRepository
{
    Task<UserSettingsEntity?> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken = default);
    Task UpsertAsync(UserSettingsEntity settings, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
}
