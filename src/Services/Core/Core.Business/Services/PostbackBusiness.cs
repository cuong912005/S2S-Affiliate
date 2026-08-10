using System.Security.Cryptography;
using System.Text;
using S2S.Contracts.Events;
using S2S.Contracts.Postbacks;
using S2S.Core.DataAccess.Repositories;
using S2S.Core.Model.Campaigns;
using S2S.Core.Model.Conversions;
using S2S.Core.Model.Tracking;
using S2S.Infrastructure.Database;
using S2S.Infrastructure.Kafka;
using S2S.Security.Signatures;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Events;
using S2S.SharedKernel.Exceptions;

namespace S2S.Core.Business.Services;

public sealed class PostbackBusiness(
    ICampaignRepository campaignRepository,
    IClickRepository clickRepository,
    IConversionRepository conversionRepository,
    IUnitOfWorkFactory unitOfWorkFactory,
    IHmacSignatureService hmacSignatureService,
    IEnumerable<IEventPublisher> eventPublishers) : S2S.Core.Business.Interfaces.IPostbackBusiness
{
    private static readonly TimeSpan TimestampSkew = TimeSpan.FromMinutes(5);
    private readonly IEventPublisher? _eventPublisher = eventPublishers.FirstOrDefault();

    public async Task<PostbackConversionResponse> ReceiveConversionAsync(
        string campaignCode,
        string apiKey,
        PostbackConversionRequest request,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        var campaign = await campaignRepository.GetByCampaignCodeAsync(campaignCode, cancellationToken)
            ?? throw new DomainException("campaign_not_found", "Khong tim thay campaign code.");

        ValidateCampaignForPostback(campaign);
        ValidateApiKey(campaign, apiKey);
        ValidateTimestamp(request.Timestamp);
        ValidateSignature(campaign, request);

        var click = await clickRepository.GetByClickCodeAsync(request.ClickId, cancellationToken)
            ?? throw new DomainException("click_not_found", "Click id khong hop le.");

        if (click.CampaignId != campaign.Id)
        {
            throw new DomainException("click_campaign_mismatch", "Click id khong thuoc chien dich nay.");
        }

        var existed = await conversionRepository.GetByCampaignAndOrderAsync(campaign.Id, request.OrderId, cancellationToken);

        if (existed is not null)
        {
            return new PostbackConversionResponse(true, existed.Id, "duplicate_order", "Order da duoc ghi nhan truoc do.");
        }

        var conversion = CreateConversion(campaign, click, request);
        await using var unitOfWork = await unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);

        try
        {
            var id = await conversionRepository.InsertAsync(conversion, unitOfWork.Transaction, cancellationToken);
            conversion.Id = id;
            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }

        await PublishConversionCreatedAsync(conversion, correlationId, cancellationToken);
        return new PostbackConversionResponse(true, conversion.Id, "accepted", "Conversion da duoc ghi nhan.");
    }

    private void ValidateSignature(CampaignEntity campaign, PostbackConversionRequest request)
    {
        if (string.IsNullOrWhiteSpace(campaign.PostbackSecret))
        {
            throw new DomainException("postback_secret_missing", "Chien dich chua cau hinh postback secret.");
        }

        var payload = BuildSignaturePayload(request);

        if (!hmacSignatureService.Verify(payload, request.Signature, campaign.PostbackSecret))
        {
            throw new DomainException("invalid_signature", "Chu ky postback khong hop le.");
        }
    }

    private static void ValidateCampaignForPostback(CampaignEntity campaign)
    {
        if (campaign.Status != CampaignStatus.Active)
        {
            throw new DomainException("campaign_not_active", "Chien dich khong o trang thai hoat dong.");
        }

        if (string.IsNullOrWhiteSpace(campaign.PostbackApiKeyHash) || string.IsNullOrWhiteSpace(campaign.PostbackSecret))
        {
            throw new DomainException("postback_not_configured", "Chien dich chua cau hinh postback.");
        }
    }

    private static void ValidateApiKey(CampaignEntity campaign, string apiKey)
    {
        if (!string.Equals(campaign.PostbackApiKeyHash, Sha256Hex(apiKey), StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainException("invalid_api_key", "API key khong hop le.");
        }
    }

    private static void ValidateTimestamp(long timestamp)
    {
        var sentAt = DateTimeOffset.FromUnixTimeSeconds(timestamp);
        var diff = DateTimeOffset.UtcNow - sentAt;

        if (diff.Duration() > TimestampSkew)
        {
            throw new DomainException("invalid_timestamp", "Timestamp qua cu hoac qua xa hien tai.");
        }
    }

    private static ConversionEntity CreateConversion(CampaignEntity campaign, ClickEntity click, PostbackConversionRequest request)
    {
        if (!IsSuccessStatus(request.Status))
        {
            throw new DomainException("unsupported_conversion_status", "Trang thai conversion chua duoc ho tro.");
        }

        return new ConversionEntity
        {
            Id = Guid.NewGuid(),
            ClickId = click.Id,
            CampaignId = campaign.Id,
            PublisherId = click.PublisherId,
            OrderId = request.OrderId.Trim(),
            OrderAmount = request.OrderAmount,
            Currency = request.Currency.Trim().ToUpperInvariant(),
            CommissionAmount = CalculateCommission(campaign, request.OrderAmount),
            FraudScore = 0,
            Status = ConversionStatus.Pending,
            ConvertedAt = request.ConvertedAt,
            MetadataJson = request.MetadataJson,
            CreatedAt = DateTime.UtcNow
        };
    }

    private async Task PublishConversionCreatedAsync(ConversionEntity conversion, string correlationId, CancellationToken cancellationToken)
    {
        if (_eventPublisher is null)
        {
            return;
        }

        var message = new ConversionCreatedEvent(
            conversion.Id,
            conversion.ClickId,
            conversion.CampaignId,
            conversion.PublisherId,
            conversion.OrderId,
            conversion.OrderAmount,
            conversion.CommissionAmount,
            conversion.ConvertedAt)
        {
            CorrelationId = correlationId
        };

        await _eventPublisher.PublishAsync(KafkaTopics.ConversionCreated, message, conversion.Id.ToString(), cancellationToken);
    }

    private static string BuildSignaturePayload(PostbackConversionRequest request)
    {
        return string.Join(
            "|",
            request.ClickId,
            request.OrderId,
            request.OrderAmount.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture),
            request.Currency.ToUpperInvariant(),
            request.Status.ToLowerInvariant(),
            request.Timestamp.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    private static decimal CalculateCommission(CampaignEntity campaign, decimal orderAmount)
    {
        return campaign.CommissionType == CommissionType.Percent
            ? Math.Round(orderAmount * campaign.CommissionValue / 100, 2)
            : campaign.CommissionValue;
    }

    private static bool IsSuccessStatus(string status)
    {
        return status.Equals("success", StringComparison.OrdinalIgnoreCase)
            || status.Equals("approved", StringComparison.OrdinalIgnoreCase)
            || status.Equals("confirmed", StringComparison.OrdinalIgnoreCase)
            || status.Equals("paid", StringComparison.OrdinalIgnoreCase);
    }

    private static string Sha256Hex(string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
