using S2S.Contracts.Users;
using S2S.Core.Business.Auditing;
using S2S.Core.Business.Concurrency;
using S2S.Core.Business.Contexts;
using S2S.Core.Business.Interfaces;
using S2S.Core.DataAccess.Repositories.Audit;
using S2S.Core.DataAccess.Repositories.Users;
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
    private readonly IUserSettingsRepository _userSettingsRepository;

    public UserBusiness(
        IUserRepository userRepository,
        IAuditLogRepository auditLogRepository,
        IUnitOfWorkFactory unitOfWorkFactory,
        IUserContext userContext,
        IPasswordHasher passwordHasher,
        IUserSettingsRepository userSettingsRepository)
        : base(userRepository, auditLogRepository, unitOfWorkFactory, userContext)
    {
        _userRepository = userRepository;
        _unitOfWorkFactory = unitOfWorkFactory;
        _userContext = userContext;
        _passwordHasher = passwordHasher;
        _userSettingsRepository = userSettingsRepository;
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
        if (entity.Status != dto.Status)
        {
            entity.TokenVersion++;
        }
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
            entity.CreatedAt) { RowVersion = ConcurrencyGuard.Encode(entity.RowVersion) };
    }

    // Kiểm tra mật khẩu và bảo đảm email hợp lệ, chưa được sử dụng.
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

    // Đổi quyền cần đồng bộ dữ liệu phiên để JWT cũ không giữ vai trò trước đó.
    public async Task ChangeRoleAsync(Guid userId, UpdateUserRolesRequest request, CancellationToken cancellationToken = default)
    {
        await using var unitOfWork = await _unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);

        try
        {
            var user = await _userRepository.GetByIdAsync(userId, cancellationToken)
                ?? throw new DomainException("user_not_found", "Khong tim thay nguoi dung.");
            ConcurrencyGuard.EnsureCurrent(user, request.RowVersion);
            var before = ToViewDto(user);
            user.Role = request.Role;
            user.TokenVersion++;
            user.UpdatedBy = _userContext.UserId;
            await _userRepository.UpdateAsync(user, unitOfWork.Transaction, cancellationToken);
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

    // Khóa tạm tài khoản và ghi nhật ký thao tác.
    public Task LockAsync(Guid userId, string? rowVersion, CancellationToken cancellationToken = default)
    {
        return ChangeStatusWithAuditAsync(userId, UserStatus.Locked, DateTime.UtcNow.AddMinutes(3), AuditActions.Lock, rowVersion, cancellationToken);
    }

    // Mở khóa tài khoản và ghi nhật ký thao tác.
    public Task UnlockAsync(Guid userId, string? rowVersion, CancellationToken cancellationToken = default)
    {
        return ChangeStatusWithAuditAsync(userId, UserStatus.Active, null, AuditActions.Unlock, rowVersion, cancellationToken);
    }

    // Tạo dữ liệu hồ sơ từ tài khoản đang đăng nhập.
    public async Task<UserProfileView> GetMyProfileAsync(CancellationToken cancellationToken = default)
    {
        var user = await GetCurrentUserAsync(cancellationToken);
        return ToProfileView(user);
    }

    // Kiểm tra phiên bản rồi cập nhật các trường hồ sơ được phép sửa.
    public async Task UpdateMyProfileAsync(UpdateUserProfileRequest request, CancellationToken cancellationToken = default)
    {
        ValidateProfile(request);
        var user = await GetCurrentUserAsync(cancellationToken);
        ConcurrencyGuard.EnsureCurrent(user, request.RowVersion);
        await using var unitOfWork = await _unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);
        try
        {
            var before = ToProfileView(user);
            user.DisplayName = Normalize(request.DisplayName);
            user.PhoneNumber = Normalize(request.PhoneNumber);
            user.CompanyName = Normalize(request.CompanyName);
            user.UpdatedBy = _userContext.UserId;
            await _userRepository.UpdateAsync(user, unitOfWork.Transaction, cancellationToken);
            await WriteAuditAsync(new AuditContext(AuditActions.Update, "UserProfile", user.Id.ToString(), before, ToProfileView(user)), unitOfWork.Transaction, cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
    }

    // Đọc tùy chọn cá nhân và dùng mặc định nếu chưa có dữ liệu.
    public async Task<UserSettingsView> GetMySettingsAsync(CancellationToken cancellationToken = default)
    {
        var user = await GetCurrentUserAsync(cancellationToken);
        var settings = await _userSettingsRepository.GetByUserIdAsync(user.Id, cancellationToken);
        return settings is null ? DefaultSettings() : ToSettingsView(settings);
    }

    // Kiểm tra ngôn ngữ, múi giờ và phiên bản trước khi lưu tùy chọn.
    public async Task UpdateMySettingsAsync(UpdateUserSettingsRequest request, CancellationToken cancellationToken = default)
    {
        if (request.Locale is not ("vi-VN" or "en-US"))
        {
            throw new DomainException("invalid_locale", "Ngon ngu khong duoc ho tro.");
        }
        if (string.IsNullOrWhiteSpace(request.Timezone) || request.Timezone.Length > 80)
        {
            throw new DomainException("invalid_timezone", "Mui gio khong hop le.");
        }

        var user = await GetCurrentUserAsync(cancellationToken);
        var before = await GetMySettingsAsync(cancellationToken);
        var existing = await _userSettingsRepository.GetByUserIdAsync(user.Id, cancellationToken);
        ConcurrencyGuard.EnsureCurrent(request.RowVersion, existing is null ? "new" : ConcurrencyGuard.Encode(existing.RowVersion), nameof(UserSettingsEntity), user.Id);
        var settings = new UserSettingsEntity
        {
            Id = existing?.Id ?? Guid.NewGuid(), RowVersion = existing?.RowVersion,
            UserId = user.Id, Locale = request.Locale, Timezone = request.Timezone.Trim(),
            EmailNotificationsEnabled = request.EmailNotificationsEnabled, WeeklyReportEnabled = request.WeeklyReportEnabled,
            ProductUpdatesEnabled = request.ProductUpdatesEnabled, CreatedAt = DateTime.UtcNow, CreatedBy = user.Id,
            UpdatedAt = DateTime.UtcNow, UpdatedBy = user.Id
        };

        await using var unitOfWork = await _unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);
        try
        {
            await _userSettingsRepository.UpsertAsync(settings, unitOfWork.Transaction, cancellationToken);
            await WriteAuditAsync(new AuditContext(AuditActions.Update, "UserSettings", user.Id.ToString(), before, ToSettingsView(settings)), unitOfWork.Transaction, cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
    }

    // Xác minh mật khẩu hiện tại trước khi đổi và thu hồi thông tin phiên cũ.
    public async Task ChangeMyPasswordAsync(ChangePasswordRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.NewPassword) || request.NewPassword.Length < 8)
        {
            throw new DomainException("invalid_password", "Mat khau moi phai co it nhat 8 ky tu.");
        }
        var user = await GetCurrentUserAsync(cancellationToken);
        if (!_passwordHasher.Verify(request.CurrentPassword, user.PasswordHash))
        {
            throw new DomainException("invalid_current_password", "Mat khau hien tai khong dung.");
        }

        await using var unitOfWork = await _unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);
        try
        {
            user.PasswordHash = _passwordHasher.Hash(request.NewPassword);
            user.RefreshTokenHash = null;
            user.RefreshTokenExpiresAt = null;
            user.TokenVersion++;
            user.UpdatedBy = _userContext.UserId;
            await _userRepository.UpdateAsync(user, unitOfWork.Transaction, cancellationToken);
            await WriteAuditAsync(new AuditContext(AuditActions.Update, "UserPassword", user.Id.ToString(), new { Changed = false }, new { Changed = true }), unitOfWork.Transaction, cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
    }

    private async Task<UserEntity> GetCurrentUserAsync(CancellationToken cancellationToken)
    {
        var userId = _userContext.UserId ?? throw new DomainException("unauthorized", "Nguoi dung chua dang nhap.", 401);
        return await _userRepository.GetByIdAsync(userId, cancellationToken)
            ?? throw new DomainException("user_not_found", "Khong tim thay nguoi dung.", 404);
    }

    private static UserProfileView ToProfileView(UserEntity user) => new(user.Id, user.Email, user.DisplayName, user.PhoneNumber, user.CompanyName, user.Role, user.LastLoginAt) { RowVersion = ConcurrencyGuard.Encode(user.RowVersion) };
    private static UserSettingsView ToSettingsView(UserSettingsEntity settings) => new(settings.Locale, settings.Timezone, settings.EmailNotificationsEnabled, settings.WeeklyReportEnabled, settings.ProductUpdatesEnabled) { RowVersion = ConcurrencyGuard.Encode(settings.RowVersion) };
    // Token new phân biệt cấu hình mặc định chưa lưu với bản ghi đã có phiên bản.
    private static UserSettingsView DefaultSettings() => new("vi-VN", "Asia/Ho_Chi_Minh", true, true, false) { RowVersion = "new" };
    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static void ValidateProfile(UpdateUserProfileRequest request)
    {
        if (request.DisplayName?.Length > 200 || request.PhoneNumber?.Length > 30 || request.CompanyName?.Length > 200)
        {
            throw new DomainException("invalid_profile", "Thong tin ho so vuot qua do dai cho phep.");
        }
    }

    // Chặn tự khóa để người đang quản trị không vô tình mất quyền xử lý tài khoản.
    private async Task ChangeStatusWithAuditAsync(
        Guid userId,
        UserStatus status,
        DateTime? lockedUntil,
        string action,
        string? rowVersion,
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
            ConcurrencyGuard.EnsureCurrent(user, rowVersion);
            var before = ToViewDto(user);
            user.Status = status;
            user.LockedUntil = lockedUntil;
            user.TokenVersion++;
            user.UpdatedBy = _userContext.UserId;
            await _userRepository.UpdateAsync(user, unitOfWork.Transaction, cancellationToken);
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
