using S2S.Contracts.Campaigns;
using S2S.Core.Business.Auditing;
using S2S.Core.Business.Contexts;
using S2S.Core.Business.Interfaces;
using S2S.Core.DataAccess.Repositories;
using S2S.Core.Model.Audit;
using S2S.Core.Model.Campaigns;
using S2S.Infrastructure.Database;
using S2S.Infrastructure.Redis;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Exceptions;
using System.Security.Cryptography;
using System.Text;

namespace S2S.Core.Business.Services;

public sealed class CampaignBusiness : BaseBusiness<CampaignEntity, Guid, CreateCampaignRequest, UpdateCampaignRequest, CampaignView>, ICampaignBusiness
{
    private readonly ICampaignRepository _campaignRepository;
    private readonly IUnitOfWorkFactory _unitOfWorkFactory;
    private readonly IUserContext _userContext;
    private readonly IRedisCacheService? _redisCacheService;

    public CampaignBusiness(
        ICampaignRepository campaignRepository,
        IAuditLogRepository auditLogRepository,
        IUnitOfWorkFactory unitOfWorkFactory,
        IUserContext userContext,
        IEnumerable<IRedisCacheService> redisCacheServices)
        : base(campaignRepository, auditLogRepository, unitOfWorkFactory, userContext)
    {
        _campaignRepository = campaignRepository;
        _unitOfWorkFactory = unitOfWorkFactory;
        _userContext = userContext;
        _redisCacheService = redisCacheServices.FirstOrDefault();
    }

    protected override CampaignEntity CreateEntity(CreateCampaignRequest dto)
    {
        return new CampaignEntity
        {
            Id = Guid.NewGuid(),
            AdvertiserId = _userContext.UserId ?? throw new DomainException("unauthorized", "Nguoi dung chua dang nhap."),
            CampaignCode = CreateSecret("cmp", 8),
            Name = dto.Name.Trim(),
            LandingUrl = dto.LandingUrl.Trim(),
            StartDate = dto.StartDate,
            EndDate = dto.EndDate,
            CommissionType = dto.CommissionType,
            CommissionValue = dto.CommissionValue,
            Status = CampaignStatus.Draft
        };
    }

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
            entity.EndDate);
    }

    protected override Task ValidateCreateAsync(CreateCampaignRequest dto, CancellationToken cancellationToken)
    {
        ValidateCampaignInfo(dto.Name, dto.LandingUrl, dto.StartDate, dto.EndDate);
        ValidateCommission(dto.CommissionType, dto.CommissionValue);
        return Task.CompletedTask;
    }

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

    public Task ActivateAsync(Guid campaignId, CancellationToken cancellationToken = default)
    {
        return ChangeStatusWithAuditAsync(campaignId, CampaignStatus.Active, AuditActions.Activate, cancellationToken);
    }

    public Task PauseAsync(Guid campaignId, CancellationToken cancellationToken = default)
    {
        return ChangeStatusWithAuditAsync(campaignId, CampaignStatus.Paused, AuditActions.Pause, cancellationToken);
    }

    public Task EndAsync(Guid campaignId, CancellationToken cancellationToken = default)
    {
        return ChangeStatusWithAuditAsync(campaignId, CampaignStatus.Ended, AuditActions.End, cancellationToken);
    }

    public async Task<CommissionView> UpdateCommissionAsync(Guid campaignId, UpdateCommissionRequest request, CancellationToken cancellationToken = default)
    {
        ValidateCommission(request.CommissionType, request.CommissionValue);
        await using var unitOfWork = await _unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);

        try
        {
            var campaign = await _campaignRepository.GetByIdAsync(campaignId, cancellationToken)
                ?? throw new DomainException("campaign_not_found", "Khong tim thay chien dich.");
            var before = ToViewDto(campaign);

            await _campaignRepository.UpdateCommissionAsync(
                campaignId,
                request.CommissionType,
                request.CommissionValue,
                unitOfWork.Transaction,
                cancellationToken);

            campaign.CommissionType = request.CommissionType;
            campaign.CommissionValue = request.CommissionValue;
            campaign.UpdatedAt = DateTime.UtcNow;

            await WriteAuditAsync(
                new AuditContext(AuditActions.ConfigureCommission, nameof(CampaignEntity), campaignId.ToString(), before, ToViewDto(campaign)),
                unitOfWork.Transaction,
                cancellationToken);

            await RemoveCampaignCacheAsync(campaignId, cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
            return new CommissionView(campaignId, request.CommissionType, request.CommissionValue, campaign.UpdatedAt.Value);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
    }

    public async Task<RotatePostbackCredentialResponse> RotatePostbackCredentialAsync(Guid campaignId, CancellationToken cancellationToken = default)
    {
        await using var unitOfWork = await _unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);

        try
        {
            var campaign = await _campaignRepository.GetByIdAsync(campaignId, cancellationToken)
                ?? throw new DomainException("campaign_not_found", "Khong tim thay chien dich.");
            var before = ToViewDto(campaign);
            var apiKey = CreateSecret("ak", 24);
            var secret = CreateSecret("sk", 32);
            var apiKeyHash = Sha256Hex(apiKey);

            await _campaignRepository.UpdatePostbackCredentialAsync(
                campaignId,
                apiKeyHash,
                secret,
                unitOfWork.Transaction,
                cancellationToken);

            campaign.PostbackApiKeyHash = apiKeyHash;
            campaign.PostbackSecret = "***";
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
        CancellationToken cancellationToken)
    {
        await using var unitOfWork = await _unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);

        try
        {
            var campaign = await _campaignRepository.GetByIdAsync(campaignId, cancellationToken)
                ?? throw new DomainException("campaign_not_found", "Khong tim thay chien dich.");
            ValidateStatusChange(campaign, status);
            var before = ToViewDto(campaign);

            await _campaignRepository.ChangeStatusAsync(campaignId, status, unitOfWork.Transaction, cancellationToken);
            campaign.Status = status;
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

    private static void ValidateCommission(CommissionType commissionType, decimal commissionValue)
    {
        if (commissionValue <= 0)
        {
            throw new DomainException("invalid_commission", "Hoa hong phai lon hon 0.");
        }

        if (commissionType == CommissionType.Percent && commissionValue > 100)
        {
            throw new DomainException("invalid_commission_percent", "Hoa hong phan tram khong duoc vuot qua 100.");
        }
    }

    private static void ValidateStatusChange(CampaignEntity campaign, CampaignStatus status)
    {
        if (campaign.Status == CampaignStatus.Ended && status != CampaignStatus.Ended)
        {
            throw new DomainException("campaign_ended", "Chien dich da ket thuc nen khong the mo lai.");
        }

        if (status == CampaignStatus.Active && campaign.EndDate.HasValue && campaign.EndDate.Value < DateOnly.FromDateTime(DateTime.UtcNow))
        {
            throw new DomainException("campaign_expired", "Chien dich da qua ngay ket thuc.");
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
