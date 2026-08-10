using S2S.Contracts.Users;
using S2S.Core.Business.Auditing;
using S2S.Core.Business.Contexts;
using S2S.Core.Business.Interfaces;
using S2S.Core.DataAccess.Repositories;
using S2S.Core.Model.Audit;
using S2S.Core.Model.Users;
using S2S.Infrastructure.Database;
using S2S.Security.Password;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Exceptions;

namespace S2S.Core.Business.Services;

public sealed class UserBusiness : BaseBusiness<UserEntity, Guid, CreateUserRequest, UpdateUserRequest, UserView>, IUserBusiness
{
    private readonly IUserRepository _userRepository;
    private readonly IUnitOfWorkFactory _unitOfWorkFactory;
    private readonly IUserContext _userContext;
    private readonly IPasswordHasher _passwordHasher;

    public UserBusiness(
        IUserRepository userRepository,
        IAuditLogRepository auditLogRepository,
        IUnitOfWorkFactory unitOfWorkFactory,
        IUserContext userContext,
        IPasswordHasher passwordHasher)
        : base(userRepository, auditLogRepository, unitOfWorkFactory, userContext)
    {
        _userRepository = userRepository;
        _unitOfWorkFactory = unitOfWorkFactory;
        _userContext = userContext;
        _passwordHasher = passwordHasher;
    }

    protected override UserEntity CreateEntity(CreateUserRequest dto)
    {
        return new UserEntity
        {
            Id = Guid.NewGuid(),
            Email = dto.Email.Trim().ToLowerInvariant(),
            PasswordHash = _passwordHasher.Hash(dto.Password),
            Role = dto.Role,
            DisplayName = dto.DisplayName,
            Status = UserStatus.Active
        };
    }

    protected override void ApplyUpdate(UserEntity entity, UpdateUserRequest dto)
    {
        entity.DisplayName = dto.DisplayName;
        entity.Status = dto.Status;
        entity.LockedUntil = dto.Status == UserStatus.Locked ? DateTime.UtcNow.AddMinutes(3) : null;
    }

    protected override UserView ToViewDto(UserEntity entity)
    {
        return new UserView(
            entity.Id,
            entity.Email,
            entity.DisplayName,
            entity.Role,
            entity.Status,
            entity.FailedLoginCount,
            entity.LockedUntil,
            entity.CreatedAt);
    }

    protected override async Task ValidateCreateAsync(CreateUserRequest dto, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(dto.Email) || !dto.Email.Contains('@', StringComparison.Ordinal))
        {
            throw new DomainException("invalid_email", "Email khong hop le.");
        }

        if (string.IsNullOrWhiteSpace(dto.Password) || dto.Password.Length < 6)
        {
            throw new DomainException("invalid_password", "Mat khau phai co it nhat 6 ky tu.");
        }

        var existed = await _userRepository.GetByEmailAsync(dto.Email, cancellationToken);

        if (existed is not null)
        {
            throw new DomainException("email_exists", "Email da ton tai.");
        }
    }

    protected override Task ValidateUpdateAsync(Guid id, UpdateUserRequest dto, CancellationToken cancellationToken)
    {
        if (_userContext.UserId == id && dto.Status is UserStatus.Locked or UserStatus.Deleted)
        {
            throw new DomainException("cannot_lock_self", "Khong the tu khoa hoac xoa tai khoan dang dang nhap.");
        }

        return Task.CompletedTask;
    }

    public async Task ChangeRoleAsync(Guid userId, UpdateUserRolesRequest request, CancellationToken cancellationToken = default)
    {
        await using var unitOfWork = await _unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);

        try
        {
            var user = await _userRepository.GetByIdAsync(userId, cancellationToken)
                ?? throw new DomainException("user_not_found", "Khong tim thay nguoi dung.");
            var before = ToViewDto(user);
            await _userRepository.ChangeRoleAsync(userId, request.Role, unitOfWork.Transaction, cancellationToken);
            user.Role = request.Role;
            await WriteAuditAsync(
                new AuditContext(AuditActions.Update, nameof(UserEntity), userId.ToString(), before, ToViewDto(user)),
                unitOfWork.Transaction,
                cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
    }

    public Task LockAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        return ChangeStatusWithAuditAsync(userId, UserStatus.Locked, DateTime.UtcNow.AddMinutes(3), AuditActions.Lock, cancellationToken);
    }

    public Task UnlockAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        return ChangeStatusWithAuditAsync(userId, UserStatus.Active, null, AuditActions.Unlock, cancellationToken);
    }

    private async Task ChangeStatusWithAuditAsync(
        Guid userId,
        UserStatus status,
        DateTime? lockedUntil,
        string action,
        CancellationToken cancellationToken)
    {
        if (_userContext.UserId == userId && status is UserStatus.Locked or UserStatus.Deleted)
        {
            throw new DomainException("cannot_lock_self", "Khong the tu khoa tai khoan dang dang nhap.");
        }

        await using var unitOfWork = await _unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);

        try
        {
            var user = await _userRepository.GetByIdAsync(userId, cancellationToken)
                ?? throw new DomainException("user_not_found", "Khong tim thay nguoi dung.");
            var before = ToViewDto(user);
            await _userRepository.ChangeStatusAsync(userId, status, lockedUntil, unitOfWork.Transaction, cancellationToken);
            user.Status = status;
            user.LockedUntil = lockedUntil;
            await WriteAuditAsync(
                new AuditContext(action, nameof(UserEntity), userId.ToString(), before, ToViewDto(user)),
                unitOfWork.Transaction,
                cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
    }
}
