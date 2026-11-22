using S2S.Core.Model.Tracking;

namespace S2S.Core.DataAccess.Repositories.Tracking;

// Mã click công khai dùng để nối postback với click nội bộ mà đối tác không cần biết khóa DB.
public interface IClickRepository : IBaseRepository<ClickEntity, Guid>
{
    Task<ClickEntity?> GetByClickCodeAsync(string clickCode, CancellationToken cancellationToken = default);

    Task<bool> ClickCodeExistsAsync(string clickCode, CancellationToken cancellationToken = default);
}
