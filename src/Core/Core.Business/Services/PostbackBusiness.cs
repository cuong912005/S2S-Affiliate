using System.Text.Json;
using System.Data;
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
using S2S.Core.Model.Messaging;
using S2S.Core.DataAccess.Repositories.Messaging;
using S2S.Core.Business.Postbacks;
using S2S.Core.Business.Integrations;
using System.Diagnostics;
using S2S.Infrastructure.Database;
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
    IOutboxMessageRepository outboxMessageRepository,
    IPostbackAttemptWriter? attemptWriter = null) : S2S.Core.Business.Interfaces.IPostbackBusiness
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    // Tìm chiến dịch, xử lý postback và ghi kết quả tiếp nhận.
    public async Task<PostbackConversionResponse> ReceiveConversionAsync(
        string campaignCode,
        string apiKey,
        PostbackConversionRequest request,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        var timer = Stopwatch.StartNew();
        CampaignEntity? campaign = null;
        var code = "internal_error";
        var accepted = false;
        try
        {
            campaign = await campaignRepository.GetByCampaignCodeAsync(campaignCode, cancellationToken)
                ?? throw new DomainException("campaign_not_found", "Khong tim thay campaign code.");
            var result = await ReceiveCoreAsync(campaign, apiKey, request, correlationId, cancellationToken);
            code = result.Code; accepted = result.Accepted;
            return result;
        }
        catch (DomainException error) { code = error.Code; throw; }
        finally
        {
            if (campaign is not null && attemptWriter is not null)
            {
                try { await attemptWriter.WriteAsync(campaign.Id, code, accepted, correlationId, request.OrderId, timer.ElapsedMilliseconds); }
                catch (Exception) { PostbackAttemptWriter.LogFailures.Add(1); }
            }
        }
    }

    // Validate id đơn hàng, signature để retry không ghi nhận hoặc thay đổi đơn hai lần.
    private async Task<PostbackConversionResponse> ReceiveCoreAsync(CampaignEntity campaign, string apiKey,
        PostbackConversionRequest request, string correlationId, CancellationToken cancellationToken)
    {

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

        var payloadHash = PostbackPayloadFingerprint.Compute(request);
        await using var unitOfWork = await unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);
        try
        {
            var existed = await conversionRepository.GetByCampaignAndOrderForUpdateAsync(
                campaign.Id, request.OrderId.Trim(), unitOfWork.Transaction, cancellationToken);
            if (existed is not null)
            {
                // Các bản ghi cũ chưa có mã băm đầu vào ban đầu. Khi nhận yêu cầu trùng,
                // trả lại phản hồi như trước và giữ nguyên dữ liệu lịch sử.
                if (existed.PostbackPayloadHash is not null && existed.PostbackPayloadHash != payloadHash)
                    throw DomainException.Conflict("duplicate_order_payload_mismatch", "Order da ton tai voi du lieu postback khac.");
                var existingItems = await conversionItemRepository.GetByConversionIdsAsync([existed.Id], cancellationToken);
                await unitOfWork.CommitAsync(cancellationToken);
                return new PostbackConversionResponse(true, existed.Id, "duplicate_order", "Order da duoc ghi nhan truoc do.", existingItems.Count);
            }

            var items = await CreateItemsAsync(campaign, request, cancellationToken);
            var product = await ResolveProductAsync(campaign, request.ProductId, cancellationToken);
            var conversionType = await ResolveConversionTypeAsync(campaign, request.ConversionTypeId, cancellationToken);
            var conversion = CreateConversion(campaign, click, request, product, conversionType, items.FirstOrDefault());
            conversion.PostbackPayloadHash = payloadHash;
            foreach (var item in items) item.ConversionId = conversion.Id;
            var id = await conversionRepository.InsertAsync(conversion, unitOfWork.Transaction, cancellationToken);
            conversion.Id = id;
            await conversionItemRepository.InsertManyAsync(items, unitOfWork.Transaction, cancellationToken);
            await QueueConversionCreatedAsync(conversion, click, correlationId, unitOfWork.Transaction, cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
            return new PostbackConversionResponse(true, conversion.Id, "accepted", "Conversion da duoc ghi nhan.", items.Count);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }

    }

    private void ValidateSignature(CampaignEntity campaign, PostbackConversionRequest request)
    {
        LegacyPostbackProtocol.ValidateSignature(campaign.PostbackSecret!, request, hmacSignatureService);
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
        LegacyPostbackProtocol.ValidateApiKey(campaign.PostbackApiKeyHash!, apiKey);
    }

    private static void ValidateTimestamp(long timestamp)
    {
        LegacyPostbackProtocol.ValidateTimestamp(timestamp);
    }

    // Chụp thông tin hoa hồng tại lúc nhận đơn để thay đổi chiến dịch không sửa số liệu lịch sử.
    private static ConversionEntity CreateConversion(
        CampaignEntity campaign,
        ClickEntity click,
        PostbackConversionRequest request,
        ProductEntity? product,
        ConversionTypeEntity? conversionType,
        ConversionItemEntity? firstItem)
    {
        var commission = LegacyPostbackProtocol.ValidateAndCalculate(campaign, request);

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
            CommissionAmount = commission,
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

            LegacyPostbackProtocol.ValidateItem(payload, sku, name, currency);
            var grossAmount = payload.Quantity * payload.UnitPrice;

            result.Add(new ConversionItemEntity
            {
                Id = Guid.NewGuid(),
                ProductId = product?.Id,
                Sku = sku!,
                ProductName = name!,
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

    // Lưu sự kiện cùng giao dịch tạo đơn để Fraud và báo cáo không nhận đơn chưa commit.
    private Task QueueConversionCreatedAsync(ConversionEntity conversion, ClickEntity click, string correlationId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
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
            CorrelationId = correlationId,
            SchemaVersion = 2,
            ClickedAt = click.ClickedAt,
            IpAddress = click.IpAddress,
            UserAgent = click.UserAgent,
            Currency = conversion.Currency,
            Source = click.SourceSnapshotCaptured ? click.Source : null,
            SubId = click.SourceSnapshotCaptured ? click.SubId : null,
            SignatureValid = true
        };

        return outboxMessageRepository.AddAsync(new OutboxMessageEntity
        {
            Id = message.EventId,
            Topic = KafkaTopics.ConversionCreated,
            MessageKey = conversion.Id.ToString(),
            PayloadJson = JsonSerializer.Serialize(message, JsonOptions),
            OccurredAt = message.OccurredAt,
            CreatedAt = message.OccurredAt
        }, transaction, cancellationToken);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
