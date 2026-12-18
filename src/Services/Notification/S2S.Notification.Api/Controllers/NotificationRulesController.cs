using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using S2S.Contracts.Common;
using S2S.Contracts.Notifications;
using S2S.Notification.Api.Persistence;
using S2S.Notification.Api.Rules;
using S2S.SharedKernel.Exceptions;

namespace S2S.Notification.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/notification-rules")]
public sealed class NotificationRulesController(
    NotificationRepository repository,
    NotificationRuleCatalog catalog) : ControllerBase
{
    // Trả danh mục quy tắc nhận thông báo được hỗ trợ.
    [HttpGet("catalog")]
    public ActionResult<ApiResponse<IReadOnlyList<NotificationRuleCatalogItem>>> GetCatalog() =>
        Ok(ApiResponse<IReadOnlyList<NotificationRuleCatalogItem>>.Ok(catalog.GetAll()));

    // Liệt kê quy tắc nhận thông báo của người dùng.
    [HttpGet]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<NotificationRuleView>>>> GetRulesAsync(CancellationToken cancellationToken)
    {
        var stored = await repository.GetRulesAsync(UserId(), cancellationToken);
        var views = new List<NotificationRuleView>();
        foreach (var item in catalog.GetAll())
        {
            var rule = stored.FirstOrDefault(candidate =>
                candidate.ScopeType == item.ScopeType && candidate.ScopeKey == item.ScopeKey);
            views.Add(rule is null
                ? new NotificationRuleView(
                    item.ScopeType, item.ScopeKey, item.DefaultInAppEnabled, item.DefaultRealtimeEnabled,
                    item.DefaultMinimumSeverity, EmptyConditions(), true, item.Mandatory)
                : ToView(rule, item.Mandatory));
        }

        views.AddRange(stored
            .Where(rule => views.All(view => view.ScopeType != rule.ScopeType || view.ScopeKey != rule.ScopeKey))
            .Select(rule => ToView(rule, false)));
        return Ok(ApiResponse<IReadOnlyList<NotificationRuleView>>.Ok(views));
    }

    // Kiểm tra quy tắc nhận thông báo trước khi lưu.
    [HttpPut("{scopeType}/{scopeKey}")]
    public async Task<ActionResult<ApiResponse<object?>>> UpsertAsync(
        string scopeType,
        string scopeKey,
        [FromBody] UpsertNotificationRuleRequest request,
        CancellationToken cancellationToken)
    {
        if (request.Conditions.ValueKind is not (JsonValueKind.Object or JsonValueKind.Undefined))
        {
            throw new DomainException("invalid_conditions", "Điều kiện phải là một JSON object.");
        }

        var keys = request.Conditions.ValueKind == JsonValueKind.Object
            ? request.Conditions.EnumerateObject().Select(property => property.Name).ToArray()
            : [];
        NotificationRuleCatalogItem item;
        try
        {
            item = catalog.Validate(scopeType, scopeKey, request.MinimumSeverity, keys);
        }
        catch (ArgumentException exception)
        {
            throw new DomainException("invalid_notification_rule", exception.Message);
        }

        if (item.Mandatory && (!request.InAppEnabled || !request.RealtimeEnabled))
        {
            throw new DomainException("mandatory_notification", "Thông báo bảo mật bắt buộc không thể tắt.");
        }

        var normalized = request with
        {
            Conditions = request.Conditions.ValueKind == JsonValueKind.Undefined ? EmptyConditions() : request.Conditions
        };
        await repository.UpsertRuleAsync(UserId(), scopeType, scopeKey, normalized, cancellationToken);
        return Ok(ApiResponse<object?>.Ok(null, "Đã lưu quy tắc thông báo."));
    }

    // Xóa tùy chọn riêng để áp dụng quy tắc còn hiệu lực.
    [HttpDelete("{scopeType}/{scopeKey}")]
    public async Task<ActionResult<ApiResponse<object?>>> DeleteAsync(
        string scopeType,
        string scopeKey,
        CancellationToken cancellationToken)
    {
        await repository.DeleteRuleAsync(UserId(), scopeType, scopeKey, cancellationToken);
        return Ok(ApiResponse<object?>.Ok(null, "Đã khôi phục quy tắc mặc định."));
    }

    private Guid UserId()
    {
        var value = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(value, out var userId)
            ? userId
            : throw new DomainException("unauthorized", "Người dùng chưa đăng nhập.", 401);
    }

    private static NotificationRuleView ToView(Models.StoredNotificationRule rule, bool mandatory)
    {
        using var document = JsonDocument.Parse(rule.ConditionsJson);
        return new NotificationRuleView(
            rule.ScopeType, rule.ScopeKey, rule.InAppEnabled, rule.RealtimeEnabled,
            rule.MinimumSeverity, document.RootElement.Clone(), false, mandatory);
    }

    private static JsonElement EmptyConditions()
    {
        using var document = JsonDocument.Parse("{}");
        return document.RootElement.Clone();
    }
}
