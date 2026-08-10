using S2S.Contracts.Users;
using S2S.Core.Model.Users;

namespace S2S.Core.Business.Interfaces;

public interface IUserBusiness : IBaseBusiness<UserEntity, Guid, CreateUserRequest, UpdateUserRequest, UserView>
{
    Task ChangeRoleAsync(Guid userId, UpdateUserRolesRequest request, CancellationToken cancellationToken = default);

    Task LockAsync(Guid userId, CancellationToken cancellationToken = default);

    Task UnlockAsync(Guid userId, CancellationToken cancellationToken = default);
}
