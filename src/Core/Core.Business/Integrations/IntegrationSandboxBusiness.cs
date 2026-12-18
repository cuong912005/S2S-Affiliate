using System.Diagnostics;
using System.Security.Cryptography;
using S2S.Contracts.Integrations;
using S2S.Contracts.Postbacks;
using S2S.Core.Business.Authorization;
using S2S.Core.Business.Postbacks;
using S2S.Core.DataAccess.Repositories.Campaigns;
using S2S.Core.DataAccess.Repositories.Dictionaries;
using S2S.Core.DataAccess.Repositories.Integrations;
using S2S.Core.Model.Campaigns;
using S2S.Core.Model.Integrations;
using S2S.Infrastructure.Database;
using S2S.Security.Signatures;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Exceptions;

namespace S2S.Core.Business.Integrations;

public sealed class IntegrationSandboxBusiness(IIntegrationSandboxRepository repository, ICampaignRepository campaigns,
    IProductRepository products, IConversionTypeRepository conversionTypes, PartnerAccess access,
    IUnitOfWorkFactory unitOfWorkFactory, IHmacSignatureService hmac) : IIntegrationSandboxBusiness
{
    // Giới hạn thời gian và chiến dịch sở hữu để khóa thử không trở thành quyền truy cập lâu dài.
    public async Task<IntegrationSessionCreated> CreateSessionAsync(Guid campaignId, CreateIntegrationSessionRequest request, CancellationToken ct)
    {
        var campaign = await OwnCampaignAsync(campaignId, ct);
        ValidateKey(request.IdempotencyKey);
        if (request.ExpiresInMinutes is < 5 or > 1440) throw new DomainException("invalid_session_expiry", "Thoi han session tu 5 den 1440 phut.");
        await using var unit = await unitOfWorkFactory.BeginAsync(cancellationToken: ct);
        await repository.LockCreationAsync(campaignId, access.UserId, request.IdempotencyKey, unit.Transaction, ct);
        var existed = await repository.FindSessionAsync(campaignId, access.UserId, request.IdempotencyKey, unit.Transaction, ct);
        if (existed is not null)
        {
            if (existed.ExpiryMinutes != request.ExpiresInMinutes) throw DomainException.Conflict("idempotency_conflict", "Key da dung voi thoi han khac.");
            await unit.CommitAsync(ct);
            return new(View(existed, campaign.CampaignCode), null, null, true);
        }
        var apiKey = "sbk_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        var session = new IntegrationSessionEntity
        {
            Id = Guid.NewGuid(), CampaignId = campaignId, IdempotencyKey = request.IdempotencyKey,
            ApiKeyHash = LegacyPostbackProtocol.HashKey(apiKey), Secret = secret, CreatedAt = DateTime.UtcNow,
            CreatedBy = access.UserId, ExpiresAt = DateTime.UtcNow.AddMinutes(request.ExpiresInMinutes), ExpiryMinutes = request.ExpiresInMinutes,
            CommissionType = campaign.CommissionType, CommissionValue = campaign.CommissionValue
        };
        await repository.InsertSessionAsync(session, unit.Transaction, ct);
        await unit.CommitAsync(ct);
        return new(View(session, campaign.CampaignCode), apiKey, secret, false);
    }

    // Lấy danh sách phiên sandbox của chiến dịch.
    public async Task<IReadOnlyList<IntegrationSessionView>> ListSessionsAsync(Guid campaignId, CancellationToken ct)
    {
        var campaign = await OwnCampaignAsync(campaignId, ct);
        return (await repository.ListSessionsAsync(campaignId, ct)).Select(s => View(s, campaign.CampaignCode)).ToArray();
    }

    // Xác minh quyền rồi thu hồi phiên thử tích hợp.
    public async Task RevokeSessionAsync(Guid sessionId, CancellationToken ct)
    {
        await using var unit = await unitOfWorkFactory.BeginAsync(cancellationToken: ct);
        var session = await repository.GetSessionAsync(sessionId, unit.Transaction, ct) ?? throw NotFound();
        await OwnCampaignAsync(session.CampaignId, ct);
        await repository.RevokeAsync(sessionId, unit.Transaction, ct);
        await unit.CommitAsync(ct);
    }

    // Kiểm tra hiệu lực của phiên trước khi tạo lượt nhấp thử.
    public async Task<SandboxClickView> CreateClickAsync(Guid sessionId, CreateSandboxClickRequest request, CancellationToken ct)
    {
        ValidateKey(request.IdempotencyKey);
        await using var unit = await unitOfWorkFactory.BeginAsync(cancellationToken: ct);
        var session = await repository.GetSessionAsync(sessionId, unit.Transaction, ct) ?? throw NotFound();
        await OwnCampaignAsync(session.CampaignId, ct);
        EnsureActive(session);
        var click = await repository.CreateClickAsync(sessionId, request.IdempotencyKey, unit.Transaction, ct);
        await unit.CommitAsync(ct);
        return click;
    }

    // Giữ quy tắc xác thực giống postback thật nhưng ghi kết quả trong phạm vi sandbox.
    public async Task<SandboxPostbackResult> PostbackAsync(Guid sessionId, string apiKey, PostbackConversionRequest request, string correlationId, CancellationToken ct)
    {
        var timer = Stopwatch.StartNew();
        await using var unit = await unitOfWorkFactory.BeginAsync(cancellationToken: ct);
        // Khóa dòng phiên tuần tự hóa postback trùng, lượt nhấp và thao tác thu hồi mà không dùng khóa dữ liệu production.
        var session = await repository.GetSessionAsync(sessionId, unit.Transaction, ct) ?? throw NotFound();
        var campaign = await OwnCampaignAsync(session.CampaignId, ct);
        EnsureActive(session);
        var steps = new List<IntegrationStep>();
        Guid? orderId = null;
        decimal? commission = null;
        string? currency = null;
        string code = "accepted";
        var currentStep = "api_key";
        try
        {
            LegacyPostbackProtocol.ValidateApiKey(session.ApiKeyHash, apiKey);
            steps.Add(new(currentStep, true, "ok")); currentStep = "timestamp";
            LegacyPostbackProtocol.ValidateTimestamp(request.Timestamp);
            steps.Add(new(currentStep, true, "ok")); currentStep = "signature";
            LegacyPostbackProtocol.ValidateSignature(session.Secret, request, hmac);
            steps.Add(new(currentStep, true, "ok")); currentStep = "click";
            var click = await repository.FindClickAsync(sessionId, request.ClickId, unit.Transaction, ct)
                ?? throw new DomainException("click_not_found", "Click khong thuoc sandbox session nay.");
            steps.Add(new(currentStep, true, "ok")); currentStep = "duplicate_order";
            var payloadHash = PostbackPayloadFingerprint.Compute(request);
            var duplicate = await repository.FindOrderAsync(sessionId, request.OrderId.Trim(), unit.Transaction, ct);
            if (duplicate is not null)
            {
                if (duplicate.PayloadHash != payloadHash) throw DomainException.Conflict("duplicate_order_payload_mismatch", "Order da ton tai voi du lieu khac.");
                code = "duplicate_order"; orderId = duplicate.Id; commission = duplicate.CommissionAmount; currency = duplicate.Currency;
                steps.Add(new(currentStep, true, code));
            }
            else
            {
                steps.Add(new(currentStep, true, "new_order")); currentStep = "payload_and_commission";
                // Dùng mức hoa hồng chụp tại thời điểm tạo phiên để lần thử lại ổn định khi chiến dịch thật thay đổi giữa chừng.
                var snapshot = new CampaignEntity { CommissionType = session.CommissionType, CommissionValue = session.CommissionValue };
                commission = LegacyPostbackProtocol.ValidateAndCalculate(snapshot, request);
                await ValidateCatalogAsync(campaign, request, ct);
                currency = request.Currency.Trim().ToUpperInvariant(); orderId = Guid.NewGuid();
                await repository.InsertOrderAsync(orderId.Value, sessionId, click.Id, request.OrderId.Trim(), payloadHash,
                    request.OrderAmount, commission.Value, currency, unit.Transaction, ct);
                steps.Add(new(currentStep, true, "ok"));
            }
        }
        catch (DomainException error)
        {
            code = error.Code; orderId = null; commission = null; currency = null;
            steps.Add(new(currentStep, false, code));
        }
        var accepted = code is "accepted" or "duplicate_order";
        var attempt = PostbackAttemptWriter.Create(campaign.Id, sessionId, code, accepted, correlationId, request.OrderId, timer.ElapsedMilliseconds);
        await repository.AddAttemptAsync(attempt, unit.Transaction, ct);
        await unit.CommitAsync(ct);
        return new(accepted, orderId, code, commission, currency, steps, attempt.Id);
    }

    // Tìm nhật ký nhận postback của chiến dịch theo bộ lọc.
    public async Task<IntegrationPage<PostbackAttemptView>> SearchAttemptsAsync(Guid campaignId, PostbackAttemptSearch request, CancellationToken ct)
    {
        await OwnCampaignAsync(campaignId, ct);
        if (request.PageIndex is < 1 or > 100000 || request.PageSize is < 1 or > 100 || request.Code?.Length > 100 ||
            (request.From.HasValue && request.From.Value.Kind != DateTimeKind.Utc) ||
            (request.To.HasValue && request.To.Value.Kind != DateTimeKind.Utc) ||
            (request.From.HasValue && request.To.HasValue && request.From >= request.To))
            throw new DomainException("invalid_attempt_filter", "Phan trang/thoi gian filter khong hop le; dung UTC va khoang [from,to).");
        return await repository.SearchAttemptsAsync(campaignId, request, ct);
    }

    // Không cho dữ liệu thử tham chiếu sản phẩm hoặc loại chuyển đổi của chiến dịch khác.
    private async Task ValidateCatalogAsync(CampaignEntity campaign, PostbackConversionRequest request, CancellationToken ct)
    {
        if (request.ConversionTypeId is { } typeId)
        {
            var type = await conversionTypes.GetByIdAsync(typeId, ct);
            if (type is null || type.AdvertiserId != campaign.AdvertiserId || !type.IsActive)
                throw new DomainException("conversion_type_not_available", "Loai chuyen doi khong kha dung.");
        }
        var lines = request.Items?.ToArray() ?? [];
        if (lines.Length > 100) throw new DomainException("too_many_conversion_items", "Toi da 100 dong hang.");
        if (lines.Length == 0 && (request.ProductId.HasValue || !string.IsNullOrWhiteSpace(request.ProductSku) ||
            !string.IsNullOrWhiteSpace(request.ProductName) || request.UnitPrice.HasValue))
            lines = [new(request.ProductId, request.ProductSku, request.ProductName, null, request.Quantity, request.UnitPrice ?? request.OrderAmount, 0, request.Currency)];
        foreach (var item in lines)
        {
            var product = item.ProductId is { } id ? await products.GetByIdAsync(id, ct) : null;
            if (item.ProductId.HasValue && (product is null || product.AdvertiserId != campaign.AdvertiserId || !product.IsActive))
                throw new DomainException("product_not_available", "San pham khong kha dung.");
            LegacyPostbackProtocol.ValidateItem(item, product?.Sku ?? item.Sku?.Trim(), product?.Name ?? item.Name?.Trim(), item.Currency?.Trim() ?? request.Currency.Trim());
        }
        // Hệ thống production vẫn tra cứu ProductId cấp đơn kể cả khi đã có các dòng sản phẩm.
        if (request.ProductId is { } productId)
        {
            var product = await products.GetByIdAsync(productId, ct);
            if (product is null || product.AdvertiserId != campaign.AdvertiserId || !product.IsActive)
                throw new DomainException("product_not_available", "San pham khong kha dung.");
        }
    }

    private async Task<CampaignEntity> OwnCampaignAsync(Guid id, CancellationToken ct)
    {
        if (access.Role is not (SystemRole.Admin or SystemRole.Advertiser)) throw new DomainException("forbidden", "Khong co quyen.", 403);
        var campaign = await campaigns.GetByIdAsync(id, ct) ?? throw NotFound();
        await access.EnsureOwnerAsync(campaign.AdvertiserId, SystemRole.Advertiser, "integration_not_found");
        return campaign;
    }
    private static void EnsureActive(IntegrationSessionEntity session)
    {
        if (session.Revoked || session.ExpiresAt <= DateTime.UtcNow)
            throw DomainException.Conflict("sandbox_session_expired", "Session da het han hoac bi thu hoi. Tao session moi.");
    }
    private static void ValidateKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length > 100 || !key.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'))
            throw new DomainException("invalid_idempotency_key", "Idempotency key phai tu 1 den 100 ky tu ASCII chu/so/._-.");
    }
    private static IntegrationSessionView View(IntegrationSessionEntity session, string code) =>
        new(session.Id, session.CampaignId, code, session.CreatedAt, session.ExpiresAt, session.Revoked,
            "legacy-hmac-sha256", session.CommissionType.ToString(), session.CommissionValue);
    private static DomainException NotFound() => DomainException.NotFound("integration_not_found", "Khong tim thay du lieu tich hop.");
}
