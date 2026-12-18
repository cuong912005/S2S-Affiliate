using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using S2S.Contracts.Notifications;
using S2S.Contracts.Participation;
using S2S.Core.Business.Authorization;
using S2S.Core.Business.Concurrency;
using S2S.Core.Business.Contexts;
using S2S.Core.DataAccess.Repositories.Audit;
using S2S.Core.DataAccess.Repositories.Messaging;
using S2S.Core.DataAccess.Repositories.Participation;
using S2S.Core.Model.Audit;
using S2S.Core.Model.Campaigns;
using S2S.Core.Model.Messaging;
using S2S.Core.Model.Participation;
using S2S.Infrastructure.Database;
using S2S.SharedKernel.Authorization;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Events;
using S2S.SharedKernel.Exceptions;
using S2S.SharedKernel.Results;

namespace S2S.Core.Business.Participation;

public sealed class CampaignParticipationBusiness(CampaignParticipationRepository repo, CampaignApplicationRepository applications,
    CampaignMembershipRepository memberships, IUnitOfWorkFactory units, PartnerAccess access, IUserContext user,
    IAuditLogRepository audit, IOutboxMessageRepository outbox)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly string _correlationId = user.CorrelationId;

    // Lấy nội dung điều khoản theo chiến dịch và phiên bản.
    public async Task<CampaignTermsView> GetTermsAsync(Guid id, int version, CancellationToken ct)
    {
        await GetAsync(id, ct);
        var content = await repo.TermsAsync(id, version, null, ct) ?? throw Missing();
        return new(id, version, content);
    }

    // Tổng hợp chế độ, điều khoản và tình trạng tham gia của chiến dịch.
    public async Task<CampaignParticipationView> GetAsync(Guid id, CancellationToken ct)
    {
        var campaign = await repo.CampaignAsync(id, null, false, ct) ?? throw Missing();
        var pid = access.Role == SystemRole.Publisher ? access.UserId : (Guid?)null;
        if (pid.HasValue)
        {
            Require(Permissions.CampaignParticipation.ReadOwn);
            var member = await repo.MembershipAsync(id, pid.Value, null, ct);
            var app = await repo.LatestApplicationAsync(id, pid.Value, null, ct);
            if (!IsActive(campaign) && member is null && app is null) throw Missing();
        }
        else { Require(Permissions.CampaignParticipation.ReadMemberships); await OwnerAsync(campaign); }
        return await ViewAsync(campaign, pid, null, ct);
    }

    // Lấy danh sách đơn tham gia theo bộ lọc và vai trò.
    public async Task<PagedResult<CampaignApplicationView>> SearchApplicationsAsync(ParticipationSearchRequest request, CancellationToken ct)
    {
        Require(access.Role == SystemRole.Publisher ? Permissions.CampaignParticipation.ReadOwn : Permissions.CampaignParticipation.Review);
        var (pid, aid) = Scope();
        if (request.CampaignId is { } cid) await AuthorizeSearchCampaignAsync(cid, ct);
        var status = ParseStatus<CampaignApplicationStatus>(request.Status);
        var result = await repo.SearchApplicationsAsync(request.CampaignId, pid, aid, status, Math.Max(1, request.PageIndex), Math.Clamp(request.PageSize, 1, 100), ct);
        return new(result.Items.Select(ApplicationView).ToArray(), result.PageIndex, result.PageSize, result.TotalItems);
    }

    // Lấy danh sách đối tác chiến dịch theo bộ lọc và vai trò.
    public async Task<PagedResult<CampaignMembershipView>> SearchMembershipsAsync(ParticipationSearchRequest request, CancellationToken ct)
    {
        Require(Permissions.CampaignParticipation.ReadMemberships);
        var (pid, aid) = Scope();
        if (request.CampaignId is { } cid) await AuthorizeSearchCampaignAsync(cid, ct);
        var result = await repo.SearchMembershipsAsync(request.CampaignId, pid, aid, ParseStatus<CampaignMembershipStatus>(request.Status), Math.Max(1, request.PageIndex), Math.Clamp(request.PageSize, 1, 100), ct);
        return new(result.Items.Select(MembershipView).ToArray(), result.PageIndex, result.PageSize, result.TotalItems);
    }

    // Gắn đơn đăng ký với phiên bản điều khoản đã chấp nhận để tránh đồng ý nhầm bản mới.
    public Task<CampaignParticipationView> SubmitAsync(Guid id, SubmitCampaignApplicationRequest request, CancellationToken ct)
    {
        access.RequireRole(SystemRole.Publisher); Require(Permissions.CampaignParticipation.Submit);
        if (!Uri.TryCreate(request.ChannelUrl, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http") || request.ChannelUrl.Length > 1000)
            throw new DomainException("invalid_channel_url", "Địa chỉ kênh quảng bá không hợp lệ.");
        if (string.IsNullOrWhiteSpace(request.TrafficType) || request.TrafficType.Length > 100)
            throw new DomainException("invalid_traffic_type", "Nhập loại nguồn truy cập (tối đa 100 ký tự).");
        return ExecuteAsync(id, access.UserId, "submit", request.IdempotencyKey, request, async (campaign, tx) =>
        {
            EnsureActive(campaign); EnsureTerms(campaign, request.TermsVersion);
            if (campaign.ParticipationMode != CampaignParticipationMode.ApprovalRequired) throw Conflict("campaign_is_open", "Chiến dịch mở, hãy tham gia trực tiếp.");
            var membership = await repo.MembershipAsync(id, access.UserId, tx, ct);
            if (membership?.Status is CampaignMembershipStatus.Active or CampaignMembershipStatus.Suspended) throw Conflict("membership_exists", "Quan hệ tham gia hiện tại không cho phép gửi đơn mới.");
            if ((await repo.LatestApplicationAsync(id, access.UserId, tx, ct))?.Status == CampaignApplicationStatus.Pending) throw Conflict("application_pending", "Đã có đơn đang chờ duyệt.");
            var app = new CampaignApplicationEntity { Id = Guid.NewGuid(), CampaignId = id, PublisherId = access.UserId,
                ChannelUrl = request.ChannelUrl.Trim(), TrafficType = request.TrafficType.Trim(), TermsVersion = request.TermsVersion,
                SubmittedAt = DateTime.UtcNow, CreatedBy = access.UserId };
            await applications.InsertAsync(app, tx, ct);
            await RecordAsync("campaign.application.submitted", app.Id, null, ApplicationView(app), campaign, app.PublisherId, tx, ct);
        }, ct);
    }

    // Kiểm tra điều khoản và tư cách trước khi cho tham gia chiến dịch mở.
    public Task<CampaignParticipationView> JoinAsync(Guid id, JoinCampaignRequest request, CancellationToken ct)
    {
        access.RequireRole(SystemRole.Publisher); Require(Permissions.CampaignParticipation.ManageOwn);
        return ExecuteAsync(id, access.UserId, "join", request.IdempotencyKey, request, async (campaign, tx) =>
        {
            EnsureActive(campaign); EnsureTerms(campaign, request.TermsVersion);
            if (campaign.ParticipationMode != CampaignParticipationMode.Open) throw Conflict("campaign_requires_approval", "Chiến dịch yêu cầu duyệt đơn tham gia.");
            var member = await repo.MembershipAsync(id, access.UserId, tx, ct);
            if (member?.Status == CampaignMembershipStatus.Suspended) throw Conflict("membership_suspended", "Quan hệ tham gia đang bị tạm ngưng; liên hệ nhà quảng cáo.");
            if (member?.Status == CampaignMembershipStatus.Active) return;
            var before = member is null ? null : MembershipView(member);
            if (member is null)
            {
                member = NewMember(campaign, access.UserId, "Open", access.UserId);
                await memberships.InsertAsync(member, tx, ct);
            }
            else
            {
                member.Status = CampaignMembershipStatus.Active; member.TermsVersion = campaign.TermsVersion;
                member.Reason = null; member.UpdatedBy = access.UserId;
                await memberships.UpdateAsync(member, tx, ct);
            }
            await RecordAsync("campaign.membership.joined", member.Id, before, MembershipView(member), campaign, member.PublisherId, tx, ct);
        }, ct);
    }

    // Áp dụng duyệt, từ chối hoặc rút khi đơn còn chờ xử lý.
    public async Task<CampaignParticipationView> ApplicationActionAsync(Guid id, string action, ParticipationCommandRequest request, CancellationToken ct)
    {
        var original = await repo.ApplicationAsync(id, null, ct) ?? throw Missing();
        if (action == "withdraw") { access.RequireRole(SystemRole.Publisher); Require(Permissions.CampaignParticipation.ManageOwn); if (original.PublisherId != access.UserId) throw Missing(); }
        else Require(Permissions.CampaignParticipation.Review);
        ValidateReason(request.Reason, action is "reject");
        return await ExecuteAsync(original.CampaignId, original.PublisherId, $"application:{id:D}:{action}", request.IdempotencyKey, request, async (campaign, tx) =>
        {
            if (action != "withdraw") await OwnerAsync(campaign);
            var app = await repo.ApplicationAsync(id, tx, ct) ?? throw Missing();
            ConcurrencyGuard.EnsureCurrent(app, request.RowVersion);
            if (app.Status != CampaignApplicationStatus.Pending) throw Conflict("application_not_pending", "Đơn không còn ở trạng thái chờ duyệt.");
            var before = ApplicationView(app);
            app.Status = action switch { "approve" => CampaignApplicationStatus.Approved, "reject" => CampaignApplicationStatus.Rejected, "withdraw" => CampaignApplicationStatus.Withdrawn, _ => throw new DomainException("invalid_action", "Thao tác không hợp lệ.") };
            app.ReviewedBy = access.UserId; app.ReviewedAt = DateTime.UtcNow; app.Reason = request.Reason?.Trim(); app.UpdatedBy = access.UserId;
            if (action == "approve")
            {
                var member = await repo.MembershipAsync(campaign.Id, app.PublisherId, tx, ct);
                if (member?.Status == CampaignMembershipStatus.Suspended) throw Conflict("membership_suspended", "Hãy khôi phục quan hệ tham gia bằng thao tác riêng.");
                if (member is null) { member = NewMember(campaign, app.PublisherId, "Application", access.UserId); member.TermsVersion = app.TermsVersion; await memberships.InsertAsync(member, tx, ct); }
                else { member.Status = CampaignMembershipStatus.Active; member.TermsVersion = app.TermsVersion; member.Reason = null; member.UpdatedBy = access.UserId; await memberships.UpdateAsync(member, tx, ct); }
            }
            await applications.UpdateAsync(app, tx, ct);
            await RecordAsync($"campaign.application.{action}", id, before, ApplicationView(app), campaign, app.PublisherId, tx, ct);
        }, ct);
    }

    // Kiểm tra quyền và trạng thái trước khi đình chỉ, khôi phục hoặc rời chiến dịch.
    public async Task<CampaignParticipationView> MembershipActionAsync(Guid id, string action, ParticipationCommandRequest request, CancellationToken ct)
    {
        var original = await repo.MembershipByIdAsync(id, ct) ?? throw Missing();
        if (action == "leave") { access.RequireRole(SystemRole.Publisher); Require(Permissions.CampaignParticipation.ManageOwn); if (original.PublisherId != access.UserId) throw Missing(); }
        else Require(Permissions.CampaignParticipation.Manage);
        ValidateReason(request.Reason, action == "suspend");
        return await ExecuteAsync(original.CampaignId, original.PublisherId, $"membership:{id:D}:{action}", request.IdempotencyKey, request, async (campaign, tx) =>
        {
            if (action != "leave") await OwnerAsync(campaign);
            var member = await repo.MembershipAsync(campaign.Id, original.PublisherId, tx, ct) ?? throw Missing();
            ConcurrencyGuard.EnsureCurrent(member, request.RowVersion);
            var expected = action == "resume" ? CampaignMembershipStatus.Suspended : CampaignMembershipStatus.Active;
            if (member.Status != expected) throw Conflict("invalid_membership_state", "Trạng thái tham gia không cho phép thao tác này.");
            var before = MembershipView(member);
            member.Status = action switch { "suspend" => CampaignMembershipStatus.Suspended, "resume" => CampaignMembershipStatus.Active, "leave" => CampaignMembershipStatus.Left, _ => throw new DomainException("invalid_action", "Thao tác không hợp lệ.") };
            member.Reason = request.Reason?.Trim(); member.UpdatedBy = access.UserId;
            await memberships.UpdateAsync(member, tx, ct);
            await RecordAsync($"campaign.membership.{action}", id, before, MembershipView(member), campaign, member.PublisherId, tx, ct);
        }, ct);
    }

    // Đổi chế độ tham gia và tạo phiên bản mới khi nội dung điều khoản thay đổi.
    public Task<CampaignParticipationView> ConfigureAsync(Guid id, ConfigureParticipationRequest request, CancellationToken ct)
    {
        Require(Permissions.CampaignParticipation.Configure);
        if (!Enum.IsDefined(request.ParticipationMode) || string.IsNullOrWhiteSpace(request.TermsContent) || request.TermsContent.Length > 20000)
            throw new DomainException("invalid_participation_configuration", "Chọn chế độ hợp lệ và nhập điều khoản (tối đa 20.000 ký tự).");
        return ExecuteAsync(id, null, "configure", request.IdempotencyKey, request, async (campaign, tx) =>
        {
            await OwnerAsync(campaign); ConcurrencyGuard.EnsureCurrent(campaign, request.RowVersion);
            var before = await ViewAsync(campaign, null, tx, ct);
            var terms = request.TermsContent.Trim();
            if (terms != await repo.TermsAsync(id, campaign.TermsVersion, tx, ct))
            {
                campaign.TermsVersion++;
                await repo.AddTermsAsync(id, campaign.TermsVersion, terms, access.UserId, tx, ct);
            }
            campaign.ParticipationMode = request.ParticipationMode;
            await repo.ConfigureAsync(campaign, access.UserId, tx, ct);
            await audit.InsertAsync(Audit("campaign.participation.configured", id, before, await ViewAsync(campaign, null, tx, ct)), tx, ct);
        }, ct, exclusive: true);
    }

    // Thao tác này chạy trong giao dịch ghi nhận lượt nhấp. Thao tác tạm ngưng giữ cùng khóa của thực thể
    // cho đến khi commit, nên lượt nhấp không thể đọc trạng thái Active cũ.
    // Kiểm tra quyền tham gia trong giao dịch ghi click hoặc link để không bỏ qua lệnh đình chỉ.
    public async Task EnsureTrackingAllowedAsync(Guid campaignId, Guid publisherId, IDbTransaction tx, CancellationToken ct)
    {
        var campaign = await repo.CampaignAsync(campaignId, tx, false, ct) ?? throw Missing();
        EnsureActive(campaign);
        await repo.LockPairAsync(campaignId, publisherId, tx, ct);
        var member = await repo.MembershipAsync(campaignId, publisherId, tx, ct);
        if (member is null && campaign.ParticipationMode == CampaignParticipationMode.Open)
        {
            member = NewMember(campaign, publisherId, "LegacyOpen", user.UserId);
            await memberships.InsertAsync(member, tx, ct);
            await audit.InsertAsync(Audit("campaign.membership.implicit-join", member.Id, null, MembershipView(member)), tx, ct);
        }
        if (member?.Status != CampaignMembershipStatus.Active)
            throw new DomainException("membership_not_active", "Bạn cần được chấp thuận tham gia chiến dịch trước khi tạo liên kết hoặc nhận lượt truy cập.", 403);
    }

    // Khóa và lưu kết quả theo idempotency key để retry không tạo thêm lần tham gia.
    private async Task<CampaignParticipationView> ExecuteAsync(Guid campaignId, Guid? publisherId, string action, string key, object request,
        Func<CampaignEntity, IDbTransaction, Task> mutate, CancellationToken ct, bool exclusive = false)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length > 100) throw new DomainException("idempotency_key_required", "Cần mã thao tác duy nhất (tối đa 100 ký tự).");
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { campaignId, publisherId, action, request }, Json))));
        await using var unit = await units.BeginAsync(cancellationToken: ct);
        await repo.LockCommandAsync(access.UserId, key, unit.Transaction, ct);
        var prior = await repo.CommandAsync(access.UserId, key, unit.Transaction, ct);
        if (prior is not null)
        {
            if (prior.RequestHash != hash) throw Conflict("idempotency_conflict", "Mã thao tác đã được dùng cho yêu cầu khác.");
            await unit.CommitAsync(ct);
            return JsonSerializer.Deserialize<CampaignParticipationView>(prior.ResponseJson, Json)!;
        }
        var campaign = await repo.CampaignAsync(campaignId, unit.Transaction, exclusive, ct) ?? throw Missing();
        if (publisherId is { } pid) await repo.LockPairAsync(campaignId, pid, unit.Transaction, ct);
        await mutate(campaign, unit.Transaction);
        var result = await ViewAsync(campaign, publisherId, unit.Transaction, ct);
        await repo.SaveCommandAsync(access.UserId, key, hash, JsonSerializer.Serialize(result, Json), unit.Transaction, ct);
        await unit.CommitAsync(ct);
        return result;
    }

    private async Task<CampaignParticipationView> ViewAsync(CampaignEntity campaign, Guid? pid, IDbTransaction? tx, CancellationToken ct)
    {
        var app = pid.HasValue ? await repo.LatestApplicationAsync(campaign.Id, pid.Value, tx, ct) : null;
        var member = pid.HasValue ? await repo.MembershipAsync(campaign.Id, pid.Value, tx, ct) : null;
        return new(campaign.Id, campaign.ParticipationMode, campaign.TermsVersion, await repo.TermsAsync(campaign.Id, campaign.TermsVersion, tx, ct) ?? "",
            app is null ? null : ApplicationView(app), member is null ? null : MembershipView(member)) { RowVersion = ConcurrencyGuard.Encode(campaign.RowVersion) };
    }

    private async Task RecordAsync(string action, Guid id, object? before, object after, CampaignEntity campaign, Guid publisherId, IDbTransaction tx, CancellationToken ct)
    {
        await audit.InsertAsync(Audit(action, id, before, after), tx, ct);
        var notification = new NotificationRequestedV1(Guid.NewGuid(), $"participation:{action}:{id:D}:{Guid.NewGuid():N}", action, "campaign", "info",
            [publisherId, campaign.AdvertiserId], "campaign.participation.changed",
            new Dictionary<string, string?> { ["campaignId"] = campaign.Id.ToString(), ["campaignName"] = campaign.Name, ["action"] = action },
            "/campaigns", "campaign", campaign.Id, DateTime.UtcNow, _correlationId);
        await outbox.AddAsync(new OutboxMessageEntity { Id = notification.EventId, Topic = KafkaTopics.NotificationRequested, MessageKey = campaign.Id.ToString(),
            PayloadJson = JsonSerializer.Serialize(notification, Json), OccurredAt = notification.OccurredAt, CreatedAt = notification.OccurredAt, CreatedBy = user.UserId }, tx, ct);
    }

    private AuditLogEntity Audit(string action, Guid id, object? before, object after) => new() { Id = Guid.NewGuid(), ActorId = user.UserId,
        ActorRole = string.IsNullOrWhiteSpace(user.Role) ? "System" : user.Role, Action = action, ObjectType = "CampaignParticipation", ObjectId = id.ToString(), BeforeJson = before is null ? null : JsonSerializer.Serialize(before, Json),
        AfterJson = JsonSerializer.Serialize(after, Json), CorrelationId = _correlationId, IpAddress = user.IpAddress, UserAgent = user.UserAgent, CreatedBy = user.UserId };
    private static CampaignMembershipEntity NewMember(CampaignEntity c, Guid pid, string origin, Guid? actor) => new() { Id = Guid.NewGuid(), CampaignId = c.Id, PublisherId = pid, TermsVersion = c.TermsVersion, Origin = origin, Status = CampaignMembershipStatus.Active, CreatedBy = actor };
    private static CampaignApplicationView ApplicationView(CampaignApplicationEntity a) => new(a.Id, a.CampaignId, a.PublisherId, a.ChannelUrl, a.TrafficType, a.TermsVersion, a.Status, a.SubmittedAt, a.ReviewedBy, a.ReviewedAt, a.Reason) { RowVersion = ConcurrencyGuard.Encode(a.RowVersion) };
    private static CampaignMembershipView MembershipView(CampaignMembershipEntity m) => new(m.Id, m.CampaignId, m.PublisherId, m.Status, m.Origin, m.TermsVersion, m.Reason, m.CreatedAt) { RowVersion = ConcurrencyGuard.Encode(m.RowVersion) };
    private Task OwnerAsync(CampaignEntity c) => access.EnsureOwnerAsync(c.AdvertiserId, SystemRole.Advertiser, "campaign_not_found");
    private void Require(string permission) { _ = access.UserId; if (!user.Permissions.Contains(permission)) throw new DomainException("forbidden", "Bạn không có quyền thực hiện thao tác này.", 403); }
    private (Guid?, Guid?) Scope() => access.Role switch { SystemRole.Publisher => (access.UserId, null), SystemRole.Advertiser => (null, access.UserId), SystemRole.Admin => (null, null), _ => throw new DomainException("forbidden", "Vai trò không hợp lệ.", 403) };
    private async Task AuthorizeSearchCampaignAsync(Guid id, CancellationToken ct) { var c = await repo.CampaignAsync(id, null, false, ct) ?? throw Missing(); if (access.Role != SystemRole.Publisher) await OwnerAsync(c); }
    private static int? ParseStatus<T>(string? status) where T : struct, Enum => string.IsNullOrWhiteSpace(status) ? null : Enum.TryParse<T>(status, true, out var value) && Enum.IsDefined(value) ? Convert.ToInt32(value) : throw new DomainException("invalid_status", "Trạng thái không hợp lệ.");
    private static bool IsActive(CampaignEntity c) { var today = DateOnly.FromDateTime(DateTime.UtcNow); return c.Status == CampaignStatus.Active && c.StartDate <= today && (!c.EndDate.HasValue || c.EndDate >= today); }
    private static void EnsureActive(CampaignEntity c) { if (!IsActive(c)) throw Conflict("campaign_not_active", "Chiến dịch không nhận đăng ký mới."); }
    // Buộc đọc lại khi điều khoản đã đổi kể từ lúc Publisher mở màn hình.
    private static void EnsureTerms(CampaignEntity c, int version) { if (version != c.TermsVersion) throw Conflict("terms_changed", "Điều khoản đã thay đổi. Hãy tải lại và đọc điều khoản mới."); }
    private static void ValidateReason(string? reason, bool required) { if ((required && string.IsNullOrWhiteSpace(reason)) || reason?.Length > 2000) throw new DomainException("invalid_reason", "Cần lý do hợp lệ (tối đa 2.000 ký tự)."); }
    private static DomainException Missing() => DomainException.NotFound("campaign_participation_not_found", "Không tìm thấy dữ liệu tham gia chiến dịch.");
    private static DomainException Conflict(string code, string text) => DomainException.Conflict(code, text);
}

public static class CampaignParticipationBusinessExtensions
{
    public static IServiceCollection AddCampaignParticipationBusiness(this IServiceCollection services)
    {
        services.AddCampaignParticipationDataAccess();
        services.AddScoped<CampaignParticipationBusiness>();
        return services;
    }
}
