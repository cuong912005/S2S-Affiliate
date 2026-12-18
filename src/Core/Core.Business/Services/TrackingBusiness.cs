using System.Security.Cryptography;
using System.Data;
using System.Text.Json;
using S2S.Contracts.Events;
using S2S.Contracts.Tracking;
using S2S.Core.Business.Auditing;
using S2S.Core.Business.Concurrency;
using S2S.Core.Business.Contexts;
using S2S.Core.Business.Interfaces;
using S2S.Core.Business.Tracking;
using S2S.Core.DataAccess.Repositories.Audit;
using S2S.Core.DataAccess.Repositories.Campaigns;
using S2S.Core.DataAccess.Repositories.Tracking;
using S2S.Core.DataAccess.Repositories.Messaging;
using S2S.Core.Model.Messaging;
using S2S.Core.Model.Audit;
using S2S.Core.Model.Campaigns;
using S2S.Core.Model.Tracking;
using S2S.Infrastructure.Database;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Events;
using S2S.SharedKernel.Exceptions;
using Microsoft.Extensions.Options;
using S2S.Core.Business.Authorization;
using S2S.SharedKernel.Filtering;
using S2S.SharedKernel.Results;
using S2S.Core.Business.Participation;

namespace S2S.Core.Business.Services;

public sealed class TrackingBusiness : BaseBusiness<TrackingLinkEntity, Guid, CreateTrackingLinkRequest, UpdateTrackingLinkRequest, TrackingLinkView>, ITrackingBusiness
{
    private readonly ITrackingLinkRepository _trackingLinkRepository;
    private readonly IClickRepository _clickRepository;
    private readonly ICampaignRepository _campaignRepository;
    private readonly IUnitOfWorkFactory _unitOfWorkFactory;
    private readonly IUserContext _userContext;
    private readonly IOutboxMessageRepository _outboxMessageRepository;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly TrackingOptions _trackingOptions;
    private readonly PartnerAccess _access;
    private readonly CampaignParticipationBusiness _participation;

    public TrackingBusiness(
        ITrackingLinkRepository trackingLinkRepository,
        IClickRepository clickRepository,
        ICampaignRepository campaignRepository,
        IAuditLogRepository auditLogRepository,
        IUnitOfWorkFactory unitOfWorkFactory,
        IUserContext userContext,
        IOutboxMessageRepository outboxMessageRepository,
        IOptions<TrackingOptions> trackingOptions,
        PartnerAccess access,
        CampaignParticipationBusiness participation)
        : base(trackingLinkRepository, auditLogRepository, unitOfWorkFactory, userContext)
    {
        _trackingLinkRepository = trackingLinkRepository;
        _clickRepository = clickRepository;
        _campaignRepository = campaignRepository;
        _unitOfWorkFactory = unitOfWorkFactory;
        _userContext = userContext;
        _outboxMessageRepository = outboxMessageRepository;
        _trackingOptions = trackingOptions.Value;
        _access = access;
        _participation = participation;
    }

    // Lấy danh sách liên kết theo chủ sở hữu.
    public override Task<PagedResult<TrackingLinkView>> GetPagedAsync(QueryFilter filter, CancellationToken cancellationToken = default) =>
        base.GetPagedAsync(_access.Scope(filter, nameof(TrackingLinkEntity.PublisherId), SystemRole.Publisher), cancellationToken);

    protected override Task AuthorizeReadAsync(Guid id, CancellationToken cancellationToken) => EnsureOwnerAsync(id, cancellationToken);
    protected override Task AuthorizeUpdateAsync(Guid id, UpdateTrackingLinkRequest dto, CancellationToken cancellationToken) => EnsureOwnerAsync(id, cancellationToken);
    protected override Task AuthorizeDeleteAsync(Guid id, CancellationToken cancellationToken) => EnsureOwnerAsync(id, cancellationToken);

    private async Task EnsureOwnerAsync(Guid id, CancellationToken cancellationToken)
    {
        var entity = await _trackingLinkRepository.GetByIdAsync(id, cancellationToken)
            ?? throw DomainException.NotFound("tracking_link_not_found", "Khong tim thay tracking link.");
        await _access.EnsureOwnerAsync(entity.PublisherId, SystemRole.Publisher, "tracking_link_not_found");
    }

    protected override TrackingLinkEntity CreateEntity(CreateTrackingLinkRequest dto)
    {
        return new TrackingLinkEntity
        {
            Id = Guid.NewGuid(),
            CampaignId = dto.CampaignId,
            PublisherId = _userContext.UserId ?? throw new DomainException("unauthorized", "Nguoi dung chua dang nhap."),
            TrackingCode = CreateShortCode("tl"),
            Source = dto.Source,
            SubId = dto.SubId,
            Status = TrackingLinkStatus.Active
        };
    }

    protected override void ApplyUpdate(TrackingLinkEntity entity, UpdateTrackingLinkRequest dto)
    {
        entity.Source = dto.Source;
        entity.SubId = dto.SubId;
        entity.Status = dto.Status;
    }

    protected override TrackingLinkView ToViewDto(TrackingLinkEntity entity)
    {
        return new TrackingLinkView(
            entity.Id,
            entity.CampaignId,
            entity.PublisherId,
            entity.TrackingCode,
            BuildTrackingUrl(entity.TrackingCode),
            entity.Source,
            entity.Status,
            entity.CreatedAt,
            entity.SubId) { RowVersion = ConcurrencyGuard.Encode(entity.RowVersion) };
    }

    protected override async Task ValidateCreateAsync(CreateTrackingLinkRequest dto, CancellationToken cancellationToken)
    {
        _access.RequireRole(SystemRole.Publisher);
        var campaign = await _campaignRepository.GetByIdAsync(dto.CampaignId, cancellationToken)
            ?? throw new DomainException("campaign_not_found", "Khong tim thay chien dich.");

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (campaign.Status != CampaignStatus.Active || campaign.StartDate > today || campaign.EndDate < today)
        {
            throw new DomainException("campaign_not_active", "Chi tao duoc tracking link cho chien dich dang hoat dong.");
        }
    }

    // Kiểm tra lại tư cách tham gia trong giao dịch tạo liên kết.
    public override async Task<Guid> CreateAsync(CreateTrackingLinkRequest dto, CancellationToken cancellationToken = default)
    {
        await ValidateCreateAsync(dto, cancellationToken);
        await using var unitOfWork = await _unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);

        try
        {
            var entity = CreateEntity(dto);
            await _participation.EnsureTrackingAllowedAsync(entity.CampaignId, entity.PublisherId, unitOfWork.Transaction, cancellationToken);
            entity.TrackingCode = await CreateUniqueTrackingCodeAsync(cancellationToken);
            entity.CreatedAt = DateTime.UtcNow;
            entity.CreatedBy = _userContext.UserId;
            var id = await _trackingLinkRepository.InsertAsync(entity, unitOfWork.Transaction, cancellationToken);
            entity.Id = id;

            await WriteAuditAsync(
                new AuditContext(AuditActions.Create, nameof(TrackingLinkEntity), id.ToString(), null, ToViewDto(entity)),
                unitOfWork.Transaction,
                cancellationToken);

            await unitOfWork.CommitAsync(cancellationToken);
            return id;
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
    }

    // Chụp nguồn tại lúc click và ghi outbox trước khi redirect để không mất sự kiện khi phát Kafka lỗi.
    public async Task<ClickRedirectResult> TrackClickAsync(string trackingCode, ClickRequestContext context, CancellationToken cancellationToken = default)
    {
        var trackingLink = await GetTrackingLinkForClickAsync(trackingCode, cancellationToken);
        var campaign = await _campaignRepository.GetByIdAsync(trackingLink.CampaignId, cancellationToken)
            ?? throw new DomainException("campaign_not_found", "Khong tim thay chien dich.");

        ValidateClickTarget(trackingLink, campaign);
        var click = new ClickEntity
        {
            Id = Guid.NewGuid(),
            TrackingLinkId = trackingLink.Id,
            CampaignId = trackingLink.CampaignId,
            PublisherId = trackingLink.PublisherId,
            Source = trackingLink.Source,
            SubId = trackingLink.SubId,
            SourceSnapshotCaptured = true,
            ClickCode = await CreateUniqueClickCodeAsync(cancellationToken),
            IpAddress = context.IpAddress,
            UserAgent = context.UserAgent,
            Referrer = context.Referrer,
            Status = ClickStatus.Received,
            ClickedAt = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow
        };

        await using var unitOfWork = await _unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);
        await _participation.EnsureTrackingAllowedAsync(click.CampaignId, click.PublisherId, unitOfWork.Transaction, cancellationToken);
        await _clickRepository.InsertAsync(click, unitOfWork.Transaction, cancellationToken);
        await QueueClickReceivedAsync(click, context.CorrelationId, unitOfWork.Transaction, cancellationToken);
        await unitOfWork.CommitAsync(cancellationToken);
        var redirectUrl = AppendClickCode(campaign.LandingUrl, click.ClickCode);
        return new ClickRedirectResult(click.Id, click.ClickCode, redirectUrl);
    }

    // Kiểm tra chủ sở hữu và phiên bản rồi tắt liên kết.
    public async Task DisableAsync(Guid trackingLinkId, string? rowVersion, CancellationToken cancellationToken = default)
    {
        await EnsureOwnerAsync(trackingLinkId, cancellationToken);
        await using var unitOfWork = await _unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);

        try
        {
            var trackingLink = await _trackingLinkRepository.GetByIdAsync(trackingLinkId, cancellationToken)
                ?? throw new DomainException("tracking_link_not_found", "Khong tim thay tracking link.");
            ConcurrencyGuard.EnsureCurrent(trackingLink, rowVersion);
            var before = ToViewDto(trackingLink);
            trackingLink.Status = TrackingLinkStatus.Disabled;
            trackingLink.UpdatedBy = _userContext.UserId;
            await _trackingLinkRepository.UpdateAsync(trackingLink, unitOfWork.Transaction, cancellationToken);

            await WriteAuditAsync(
                new AuditContext(AuditActions.Pause, nameof(TrackingLinkEntity), trackingLinkId.ToString(), before, ToViewDto(trackingLink)),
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

    private async Task<TrackingLinkEntity> GetTrackingLinkForClickAsync(string trackingCode, CancellationToken cancellationToken)
    {
        // Đọc trạng thái, nguồn và SubId hiện hành từ bản ghi gốc
        // cho mỗi lượt nhấp, kể cả khi phiên bản cũ còn để lại bản sao trong bộ nhớ đệm.
        return await _trackingLinkRepository.GetByTrackingCodeAsync(trackingCode, cancellationToken)
            ?? throw new DomainException("tracking_link_not_found", "Tracking link khong hop le.");
    }

    // Mang snapshot nguồn trong event để xử lý trễ không lấy nhầm thông tin link đã sửa.
    private Task QueueClickReceivedAsync(ClickEntity click, string correlationId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var message = new ClickReceivedEvent(
            click.Id,
            click.TrackingLinkId,
            click.CampaignId,
            click.PublisherId,
            click.IpAddress,
            click.UserAgent,
            click.ClickedAt)
        {
            CorrelationId = correlationId,
            SchemaVersion = 2,
            Source = click.Source,
            SubId = click.SubId
        };

        return _outboxMessageRepository.AddAsync(new OutboxMessageEntity
        {
            Id = message.EventId,
            Topic = KafkaTopics.ClickReceived,
            MessageKey = click.Id.ToString(),
            PayloadJson = JsonSerializer.Serialize(message, JsonOptions),
            OccurredAt = message.OccurredAt,
            CreatedAt = message.OccurredAt
        }, transaction, cancellationToken);
    }

    private static void ValidateClickTarget(TrackingLinkEntity trackingLink, CampaignEntity campaign)
    {
        if (trackingLink.Status != TrackingLinkStatus.Active)
        {
            throw new DomainException("tracking_link_disabled", "Tracking link da bi tat.");
        }

        if (campaign.Status != CampaignStatus.Active)
        {
            throw new DomainException("campaign_not_active", "Chien dich khong o trang thai hoat dong.");
        }

        if (campaign.EndDate.HasValue && campaign.EndDate.Value < DateOnly.FromDateTime(DateTime.UtcNow))
        {
            throw new DomainException("campaign_expired", "Chien dich da het han.");
        }
    }

    private async Task<string> CreateUniqueTrackingCodeAsync(CancellationToken cancellationToken)
    {
        for (var i = 0; i < 5; i++)
        {
            var code = CreateShortCode("tl");

            if (!await _trackingLinkRepository.TrackingCodeExistsAsync(code, cancellationToken))
            {
                return code;
            }
        }

        throw new DomainException("tracking_code_conflict", "Khong tao duoc ma tracking duy nhat.");
    }

    // Giới hạn số lần thử khi va chạm mã để lỗi sinh mã không giữ request vô thời hạn.
    private async Task<string> CreateUniqueClickCodeAsync(CancellationToken cancellationToken)
    {
        for (var i = 0; i < 5; i++)
        {
            var code = CreateShortCode("clk");

            if (!await _clickRepository.ClickCodeExistsAsync(code, cancellationToken))
            {
                return code;
            }
        }

        throw new DomainException("click_code_conflict", "Khong tao duoc click id duy nhat.");
    }

    private static string CreateShortCode(string prefix)
    {
        return $"{prefix}_{Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant()}";
    }

    private string BuildTrackingUrl(string trackingCode)
    {
        return $"{_trackingOptions.BaseUrl.TrimEnd('/')}/{trackingCode}";
    }

    private static string AppendClickCode(string landingUrl, string clickCode)
    {
        var separator = landingUrl.Contains('?', StringComparison.Ordinal) ? "&" : "?";
        return $"{landingUrl}{separator}click_id={Uri.EscapeDataString(clickCode)}";
    }
}
