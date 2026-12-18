using S2S.Contracts.Campaigns;
using S2S.Core.Business.Auditing;
using S2S.Core.Business.Concurrency;
using S2S.Core.Business.Contexts;
using S2S.Core.Business.Interfaces;
using S2S.Core.DataAccess.Repositories.Audit;
using S2S.Core.DataAccess.Repositories.Campaigns;
using S2S.Core.Model.Audit;
using S2S.Core.Model.Campaigns;
using S2S.Infrastructure.Database;
using S2S.Infrastructure.Redis;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Exceptions;
using System.Security.Cryptography;
using System.Text;
using S2S.Core.Business.Authorization;
using S2S.SharedKernel.Filtering;
using S2S.SharedKernel.Results;

namespace S2S.Core.Business.Services;

public sealed class CampaignBusiness : BaseBusiness<CampaignEntity, Guid, CreateCampaignRequest, UpdateCampaignRequest, CampaignView>, ICampaignBusiness
{
    private readonly ICampaignRepository _campaignRepository;
    private readonly IUnitOfWorkFactory _unitOfWorkFactory;
    private readonly IUserContext _userContext;
    private readonly IRedisCacheService? _redisCacheService;
    private readonly PartnerAccess _access;

    public CampaignBusiness(
        ICampaignRepository campaignRepository,
        IAuditLogRepository auditLogRepository,
        IUnitOfWorkFactory unitOfWorkFactory,
        IUserContext userContext,
        IEnumerable<IRedisCacheService> redisCacheServices,
        PartnerAccess access)
        : base(campaignRepository, auditLogRepository, unitOfWorkFactory, userContext)
    {
        _campaignRepository = campaignRepository;
        _unitOfWorkFactory = unitOfWorkFactory;
        _userContext = userContext;
        _redisCacheService = redisCacheServices.FirstOrDefault();
        _access = access;
    }

    // Lấy danh sách chiến dịch theo vai trò và bộ lọc.
    public override async Task<PagedResult<CampaignView>> GetPagedAsync(QueryFilter filter, CancellationToken cancellationToken = default)
    {
        if (_access.Role != SystemRole.Publisher)
            return await base.GetPagedAsync(_access.Scope(filter, nameof(CampaignEntity.AdvertiserId), SystemRole.Advertiser), cancellationToken);

        var result = await _campaignRepository.GetPublisherCatalogAsync(filter, cancellationToken);
        return new(result.Items.Select(ToViewDto).ToArray(), result.PageIndex, result.PageSize, result.TotalItems);
    }

    protected override async Task AuthorizeReadAsync(Guid id, CancellationToken cancellationToken)
    {
        var entity = await _campaignRepository.GetByIdAsync(id, cancellationToken)
            ?? throw DomainException.NotFound("campaign_not_found", "Khong tim thay chien dich.");
        if (_access.Role == SystemRole.Publisher)
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            if (entity.Status != CampaignStatus.Active || entity.StartDate > today || entity.EndDate < today)
                throw DomainException.NotFound("campaign_not_found", "Khong tim thay chien dich.");
            return;
        }
        await _access.EnsureOwnerAsync(entity.AdvertiserId, SystemRole.Advertiser, "campaign_not_found");
    }

    protected override Task AuthorizeUpdateAsync(Guid id, UpdateCampaignRequest dto, CancellationToken cancellationToken) => EnsureOwnerAsync(id, cancellationToken);
    protected override Task AuthorizeDeleteAsync(Guid id, CancellationToken cancellationToken) => EnsureOwnerAsync(id, cancellationToken);

    private async Task EnsureOwnerAsync(Guid id, CancellationToken cancellationToken)
    {
        var entity = await _campaignRepository.GetByIdAsync(id, cancellationToken)
            ?? throw DomainException.NotFound("campaign_not_found", "Khong tim thay chien dich.");
        await _access.EnsureOwnerAsync(entity.AdvertiserId, SystemRole.Advertiser, "campaign_not_found");
    }

    // Lấy Advertiser từ phiên đăng nhập để client không tự gán chiến dịch cho tài khoản khác.
    protected override CampaignEntity CreateEntity(CreateCampaignRequest dto)
    {
        var campaign = new CampaignEntity
        {
            Id = Guid.NewGuid(),
            AdvertiserId = _userContext.UserId ?? throw new DomainException("unauthorized", "Nguoi dung chua dang nhap."),
            CampaignCode = CreateSecret("cmp", 8),
            Name = dto.Name.Trim(),
            LandingUrl = dto.LandingUrl.Trim(),
            StartDate = dto.StartDate,
            EndDate = dto.EndDate,
            Status = CampaignStatus.Draft
        };
        campaign.ConfigureCommission(dto.CommissionType, dto.CommissionValue);
        return campaign;
    }

    // Chỉ áp dụng trường được phép sửa; thông tin xác thực tích hợp có luồng quản lý riêng.
    protected override void ApplyUpdate(CampaignEntity entity, UpdateCampaignRequest dto)
    {
        entity.Name = dto.Name.Trim();
        entity.LandingUrl = dto.LandingUrl.Trim();
        entity.StartDate = dto.StartDate;
        entity.EndDate = dto.EndDate;
    }

    protected override CampaignView ToViewDto(CampaignEntity entity)
    {
        return new CampaignView(
            entity.Id,
            entity.AdvertiserId,
            entity.CampaignCode,
            entity.Name,
            entity.LandingUrl,
            entity.Status,
            entity.CommissionType,
            entity.CommissionValue,
            entity.StartDate,
            entity.EndDate) { RowVersion = ConcurrencyGuard.Encode(entity.RowVersion), ParticipationMode = entity.ParticipationMode, TermsVersion = entity.TermsVersion };
    }

    // Kiểm tra vai trò, URL đích và thời gian trước khi tạo chiến dịch.
    protected override Task ValidateCreateAsync(CreateCampaignRequest dto, CancellationToken cancellationToken)
    {
        _access.RequireRole(SystemRole.Advertiser);
        ValidateCampaignInfo(dto.Name, dto.LandingUrl, dto.StartDate, dto.EndDate);
        return Task.CompletedTask;
    }

    // Kiểm tra thông tin chiến dịch trước khi cập nhật.
    protected override Task ValidateUpdateAsync(Guid id, UpdateCampaignRequest dto, CancellationToken cancellationToken)
    {
        ValidateCampaignInfo(dto.Name, dto.LandingUrl, dto.StartDate, dto.EndDate);
        return Task.CompletedTask;
    }

    protected override async Task AfterCreateAsync(CampaignEntity entity, System.Data.IDbTransaction transaction, CancellationToken cancellationToken)
    {
        await RemoveCampaignCacheAsync(entity.Id, cancellationToken);
    }

    protected override async Task AfterUpdateAsync(CampaignEntity entity, System.Data.IDbTransaction transaction, CancellationToken cancellationToken)
    {
        await RemoveCampaignCacheAsync(entity.Id, cancellationToken);
    }

    protected override async Task AfterDeleteAsync(CampaignEntity entity, System.Data.IDbTransaction transaction, CancellationToken cancellationToken)
    {
        await RemoveCampaignCacheAsync(entity.Id, cancellationToken);
    }

    // Yêu cầu chuyển chiến dịch sang trạng thái hoạt động.
    public Task ActivateAsync(Guid campaignId, string? rowVersion, CancellationToken cancellationToken = default)
    {
        return ChangeStatusWithAuditAsync(campaignId, CampaignStatus.Active, AuditActions.Activate, rowVersion, cancellationToken);
    }

    // Yêu cầu tạm dừng chiến dịch theo trạng thái hiện tại.
    public Task PauseAsync(Guid campaignId, string? rowVersion, CancellationToken cancellationToken = default)
    {
        return ChangeStatusWithAuditAsync(campaignId, CampaignStatus.Paused, AuditActions.Pause, rowVersion, cancellationToken);
    }

    // Yêu cầu kết thúc chiến dịch theo quy tắc chuyển trạng thái.
    public Task EndAsync(Guid campaignId, string? rowVersion, CancellationToken cancellationToken = default)
    {
        return ChangeStatusWithAuditAsync(campaignId, CampaignStatus.Ended, AuditActions.End, rowVersion, cancellationToken);
    }

    // Kiểm tra phiên bản và mức hoa hồng trước khi đổi cấu hình.
    public async Task<CommissionView> UpdateCommissionAsync(Guid campaignId, UpdateCommissionRequest request, CancellationToken cancellationToken = default)
    {
        await EnsureOwnerAsync(campaignId, cancellationToken);
        await using var unitOfWork = await _unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);

        try
        {
            var campaign = await _campaignRepository.GetByIdAsync(campaignId, cancellationToken)
                ?? throw DomainException.NotFound("campaign_not_found", "Khong tim thay chien dich.");
            ConcurrencyGuard.EnsureCurrent(campaign, request.RowVersion);
            var before = ToViewDto(campaign);
            campaign.ConfigureCommission(request.CommissionType, request.CommissionValue);

            campaign.UpdatedBy = _userContext.UserId;
            await _campaignRepository.UpdateAsync(campaign, unitOfWork.Transaction, cancellationToken);

            campaign.UpdatedAt = DateTime.UtcNow;

            await WriteAuditAsync(
                new AuditContext(AuditActions.ConfigureCommission, nameof(CampaignEntity), campaignId.ToString(), before, ToViewDto(campaign)),
                unitOfWork.Transaction,
                cancellationToken);

            await RemoveCampaignCacheAsync(campaignId, cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
            return new CommissionView(campaignId, campaign.CommissionType, campaign.CommissionValue, campaign.UpdatedAt.Value);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
    }

    // Cấp thông tin xác thực postback mới và lưu thay đổi chiến dịch.
    public async Task<RotatePostbackCredentialResponse> RotatePostbackCredentialAsync(Guid campaignId, string? rowVersion, CancellationToken cancellationToken = default)
    {
        await EnsureOwnerAsync(campaignId, cancellationToken);
        await using var unitOfWork = await _unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);

        try
        {
            var campaign = await _campaignRepository.GetByIdAsync(campaignId, cancellationToken)
                ?? throw DomainException.NotFound("campaign_not_found", "Khong tim thay chien dich.");
            ConcurrencyGuard.EnsureCurrent(campaign, rowVersion);
            var before = ToViewDto(campaign);
            var apiKey = CreateSecret("ak", 24);
            var secret = CreateSecret("sk", 32);
            var apiKeyHash = Sha256Hex(apiKey);

            campaign.PostbackApiKeyHash = apiKeyHash;
            campaign.PostbackSecret = secret;
            campaign.UpdatedBy = _userContext.UserId;
            await _campaignRepository.UpdateAsync(campaign, unitOfWork.Transaction, cancellationToken);
            campaign.UpdatedAt = DateTime.UtcNow;

            await WriteAuditAsync(
                new AuditContext("rotate-postback-credential", nameof(CampaignEntity), campaignId.ToString(), before, ToViewDto(campaign)),
                unitOfWork.Transaction,
                cancellationToken);

            await unitOfWork.CommitAsync(cancellationToken);
            return new RotatePostbackCredentialResponse(campaignId, campaign.CampaignCode, apiKey, secret, campaign.UpdatedAt.Value);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
    }

    private async Task ChangeStatusWithAuditAsync(
        Guid campaignId,
        CampaignStatus status,
        string action,
        string? rowVersion,
        CancellationToken cancellationToken)
    {
        await EnsureOwnerAsync(campaignId, cancellationToken);
        await using var unitOfWork = await _unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);

        try
        {
            var campaign = await _campaignRepository.GetByIdAsync(campaignId, cancellationToken)
                ?? throw DomainException.NotFound("campaign_not_found", "Khong tim thay chien dich.");
            ConcurrencyGuard.EnsureCurrent(campaign, rowVersion);
            var before = ToViewDto(campaign);

            campaign.TransitionTo(status, DateOnly.FromDateTime(DateTime.UtcNow));

            campaign.UpdatedBy = _userContext.UserId;
            await _campaignRepository.UpdateAsync(campaign, unitOfWork.Transaction, cancellationToken);
            campaign.UpdatedAt = DateTime.UtcNow;

            await WriteAuditAsync(
                new AuditContext(action, nameof(CampaignEntity), campaignId.ToString(), before, ToViewDto(campaign)),
                unitOfWork.Transaction,
                cancellationToken);

            await RemoveCampaignCacheAsync(campaignId, cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
    }

    private static void ValidateCampaignInfo(string name, string landingUrl, DateOnly startDate, DateOnly? endDate)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new DomainException("campaign_name_required", "Ten chien dich khong duoc de trong.");
        }

        if (!Uri.TryCreate(landingUrl, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            throw new DomainException("invalid_landing_url", "Duong dan landing page khong hop le.");
        }

        if (endDate.HasValue && endDate.Value < startDate)
        {
            throw new DomainException("invalid_campaign_date", "Ngay ket thuc phai lon hon hoac bang ngay bat dau.");
        }
    }

    private async Task RemoveCampaignCacheAsync(Guid campaignId, CancellationToken cancellationToken)
    {
        if (_redisCacheService is null)
        {
            return;
        }

        await _redisCacheService.RemoveAsync($"campaign:active:{campaignId}", cancellationToken);
    }

    private static string CreateSecret(string prefix, int byteCount)
    {
        return $"{prefix}_{Convert.ToHexString(RandomNumberGenerator.GetBytes(byteCount)).ToLowerInvariant()}";
    }

    private static string Sha256Hex(string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
