using System.Data;
using S2S.Core.Model.Users;

namespace S2S.Core.DataAccess.Repositories.Users;

public interface IUserSettingsRepository
{
    Task<UserSettingsEntity?> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken = default);
    Task UpsertAsync(UserSettingsEntity settings, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
}
