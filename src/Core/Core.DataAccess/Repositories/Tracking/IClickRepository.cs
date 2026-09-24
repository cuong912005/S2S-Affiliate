using S2S.Core.Model.Tracking;

namespace S2S.Core.DataAccess.Repositories.Tracking;

public interface IClickRepository : IBaseRepository<ClickEntity, Guid>
{
    Task<ClickEntity?> GetByClickCodeAsync(string clickCode, CancellationToken cancellationToken = default);

    Task<bool> ClickCodeExistsAsync(string clickCode, CancellationToken cancellationToken = default);
}
