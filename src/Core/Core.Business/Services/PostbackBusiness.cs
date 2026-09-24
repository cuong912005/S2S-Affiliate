using System.Security.Cryptography;
using System.Text;
using S2S.Contracts.Events;
using S2S.Contracts.Postbacks;
using S2S.Core.DataAccess.Repositories.Campaigns;
using S2S.Core.DataAccess.Repositories.Conversions;
using S2S.Core.DataAccess.Repositories.Dictionaries;
using S2S.Core.DataAccess.Repositories.Tracking;
using S2S.Core.Model.Campaigns;
using S2S.Core.Model.Conversions;
using S2S.Core.Model.Dictionaries;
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
    IConversionItemRepository conversionItemRepository,
    IProductRepository productRepository,
    IConversionTypeRepository conversionTypeRepository,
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
            var existingItems = await conversionItemRepository.GetByConversionIdsAsync([existed.Id], cancellationToken);
            return new PostbackConversionResponse(true, existed.Id, "duplicate_order", "Order da duoc ghi nhan truoc do.", existingItems.Count);
        }

        var items = await CreateItemsAsync(campaign, request, cancellationToken);
        var product = await ResolveProductAsync(campaign, request.ProductId, cancellationToken);
        var conversionType = await ResolveConversionTypeAsync(campaign, request.ConversionTypeId, cancellationToken);
        var conversion = CreateConversion(campaign, click, request, product, conversionType, items.FirstOrDefault());
        foreach (var item in items)
        {
            item.ConversionId = conversion.Id;
        }
        await using var unitOfWork = await unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);

        try
        {
            var id = await conversionRepository.InsertAsync(conversion, unitOfWork.Transaction, cancellationToken);
            conversion.Id = id;
            await conversionItemRepository.InsertManyAsync(items, unitOfWork.Transaction, cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }

        await PublishConversionCreatedAsync(conversion, correlationId, cancellationToken);
        return new PostbackConversionResponse(true, conversion.Id, "accepted", "Conversion da duoc ghi nhan.", items.Count);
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

    private static ConversionEntity CreateConversion(
        CampaignEntity campaign,
        ClickEntity click,
        PostbackConversionRequest request,
        ProductEntity? product,
        ConversionTypeEntity? conversionType,
        ConversionItemEntity? firstItem)
    {
        if (!IsSuccessStatus(request.Status))
        {
            throw new DomainException("unsupported_conversion_status", "Trang thai conversion chua duoc ho tro.");
        }

        if (request.Quantity <= 0)
        {
            throw new DomainException("invalid_quantity", "So luong san pham phai lon hon 0.");
        }

        if (request.UnitPrice < 0)
        {
            throw new DomainException("invalid_unit_price", "Don gia khong duoc am.");
        }

        return new ConversionEntity
        {
            Id = Guid.NewGuid(),
            ConversionTypeId = conversionType?.Id,
            ProductId = firstItem?.ProductId ?? product?.Id,
            ClickId = click.Id,
            CampaignId = campaign.Id,
            PublisherId = click.PublisherId,
            OrderId = request.OrderId.Trim(),
            ProductSku = firstItem?.Sku ?? product?.Sku ?? Clean(request.ProductSku),
            ProductName = firstItem?.ProductName ?? product?.Name ?? Clean(request.ProductName),
            Quantity = firstItem?.Quantity ?? request.Quantity,
            UnitPrice = firstItem?.UnitPrice ?? request.UnitPrice ?? product?.UnitPrice,
            OrderAmount = request.OrderAmount,
            Currency = request.Currency.Trim().ToUpperInvariant(),
            CommissionAmount = campaign.CalculateCommission(request.OrderAmount),
            FraudScore = 0,
            Status = ConversionStatus.Pending,
            ConvertedAt = request.ConvertedAt,
            MetadataJson = request.MetadataJson,
            CreatedAt = DateTime.UtcNow
        };
    }

    private async Task<IReadOnlyList<ConversionItemEntity>> CreateItemsAsync(
        CampaignEntity campaign,
        PostbackConversionRequest request,
        CancellationToken cancellationToken)
    {
        var payloadItems = request.Items?.Where(item => item is not null).ToArray() ?? [];
        if (payloadItems.Length > 100)
        {
            throw new DomainException("too_many_conversion_items", "Moi conversion chi duoc toi da 100 dong hang.");
        }

        if (payloadItems.Length == 0 &&
            (request.ProductId.HasValue || !string.IsNullOrWhiteSpace(request.ProductSku) ||
             !string.IsNullOrWhiteSpace(request.ProductName) || request.UnitPrice.HasValue))
        {
            payloadItems = [new PostbackProductItemRequest(
                request.ProductId, request.ProductSku, request.ProductName, null,
                request.Quantity, request.UnitPrice ?? request.OrderAmount, 0, request.Currency)];
        }

        var result = new List<ConversionItemEntity>(payloadItems.Length);
        foreach (var payload in payloadItems)
        {
            var product = await ResolveProductAsync(campaign, payload.ProductId, cancellationToken);
            var sku = product?.Sku ?? Clean(payload.Sku);
            var name = product?.Name ?? Clean(payload.Name);
            var currency = Clean(payload.Currency)?.ToUpperInvariant() ?? request.Currency.Trim().ToUpperInvariant();

            if (string.IsNullOrWhiteSpace(sku) || string.IsNullOrWhiteSpace(name))
            {
                throw new DomainException("product_identity_required", "Moi dong hang phai co productId hoac SKU va ten san pham.");
            }


            if (sku.Length > 100 || name.Length > 250 || (payload.Category?.Trim().Length ?? 0) > 150 || currency.Length is < 3 or > 10)
            {
                throw new DomainException("invalid_conversion_item_text", "SKU, ten, danh muc hoac ma tien te cua dong hang vuot qua gioi han.");
            }

            if (payload.Quantity <= 0 || payload.UnitPrice < 0 || payload.DiscountAmount < 0)
            {
                throw new DomainException("invalid_conversion_item", "So luong, don gia hoac giam gia cua dong hang khong hop le.");
            }

            var grossAmount = payload.Quantity * payload.UnitPrice;
            if (payload.DiscountAmount > grossAmount)
            {
                throw new DomainException("invalid_item_discount", "Giam gia khong duoc lon hon thanh tien truoc giam.");
            }

            result.Add(new ConversionItemEntity
            {
                Id = Guid.NewGuid(),
                ProductId = product?.Id,
                Sku = sku,
                ProductName = name,
                Category = product?.Category ?? Clean(payload.Category),
                Quantity = payload.Quantity,
                UnitPrice = payload.UnitPrice,
                DiscountAmount = payload.DiscountAmount,
                LineAmount = grossAmount - payload.DiscountAmount,
                Currency = currency,
                CreatedAt = DateTime.UtcNow
            });
        }

        return result;
    }

    private async Task<ProductEntity?> ResolveProductAsync(
        CampaignEntity campaign, Guid? productId, CancellationToken cancellationToken)
    {
        if (!productId.HasValue)
        {
            return null;
        }

        var product = await productRepository.GetByIdAsync(productId.Value, cancellationToken);
        if (product is null || product.AdvertiserId != campaign.AdvertiserId || !product.IsActive)
        {
            throw new DomainException("product_not_available", "San pham khong ton tai, khong hoat dong hoac khong thuoc nha quang cao.");
        }

        return product;
    }

    private async Task<ConversionTypeEntity?> ResolveConversionTypeAsync(
        CampaignEntity campaign, Guid? conversionTypeId, CancellationToken cancellationToken)
    {
        if (!conversionTypeId.HasValue)
        {
            return null;
        }

        var conversionType = await conversionTypeRepository.GetByIdAsync(conversionTypeId.Value, cancellationToken);
        if (conversionType is null || conversionType.AdvertiserId != campaign.AdvertiserId || !conversionType.IsActive)
        {
            throw new DomainException("conversion_type_not_available", "Loai chuyen doi khong ton tai, khong hoat dong hoac khong thuoc nha quang cao.");
        }

        return conversionType;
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
        var legacyPayload = string.Join(
            "|",
            request.ClickId,
            request.OrderId,
            request.OrderAmount.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture),
            request.Currency.ToUpperInvariant(),
            request.Status.ToLowerInvariant(),
            request.Timestamp.ToString(System.Globalization.CultureInfo.InvariantCulture));

        if (request.ConversionTypeId is null && request.ProductId is null &&
            string.IsNullOrWhiteSpace(request.ProductSku) && string.IsNullOrWhiteSpace(request.ProductName) &&
            request.Quantity == 1 && request.UnitPrice is null && (request.Items is null || request.Items.Count == 0))
        {
            return legacyPayload;
        }

        var extendedPayload = string.Join("|", legacyPayload, request.ConversionTypeId, request.ProductId,
            request.ProductSku?.Trim(), request.ProductName?.Trim(), request.Quantity,
            request.UnitPrice?.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));

        if (request.Items is null || request.Items.Count == 0)
        {
            return extendedPayload;
        }

        var itemsPayload = string.Join(";", request.Items.Select(item => string.Join(",",
            item.ProductId, item.Sku?.Trim(), item.Name?.Trim(), item.Category?.Trim(), item.Quantity,
            item.UnitPrice.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture),
            item.DiscountAmount.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture),
            item.Currency?.Trim().ToUpperInvariant())));
        return $"{extendedPayload}|{itemsPayload}";
    }

    private static bool IsSuccessStatus(string status)
    {
        return status.Equals("success", StringComparison.OrdinalIgnoreCase)
            || status.Equals("approved", StringComparison.OrdinalIgnoreCase)
            || status.Equals("confirmed", StringComparison.OrdinalIgnoreCase)
            || status.Equals("paid", StringComparison.OrdinalIgnoreCase);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string Sha256Hex(string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
