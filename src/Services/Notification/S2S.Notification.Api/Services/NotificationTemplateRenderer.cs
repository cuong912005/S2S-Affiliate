using S2S.Contracts.Notifications;
using S2S.Notification.Api.Models;

namespace S2S.Notification.Api.Services;

public sealed class NotificationTemplateRenderer
{
    public RenderedNotification Render(NotificationRequestedV1 request)
    {
        var data = request.TemplateData;
        return request.TemplateCode switch
        {
            "conversion.changed" => new RenderedNotification(
                "Trạng thái chuyển đổi đã thay đổi",
                $"Đơn hàng {Get(data, "orderId")} đã chuyển sang trạng thái {Get(data, "status")}.") ,
            "report.export.completed" => new RenderedNotification(
                "Báo cáo đã sẵn sàng",
                $"Báo cáo {Get(data, "reportType")} đã xuất xong."),
            "report.export.failed" => new RenderedNotification(
                "Xuất báo cáo thất bại",
                $"Không thể xuất báo cáo {Get(data, "reportType")}.") ,
            "reconciliation.completed" => new RenderedNotification(
                "Đối soát đã hoàn tất",
                "Phiên đối soát đã xử lý xong."),
            "reconciliation.failed" => new RenderedNotification(
                "Đối soát thất bại",
                "Phiên đối soát không thể hoàn tất."),
            "invoice.changed" => new RenderedNotification(
                "Hóa đơn đã cập nhật",
                $"Hóa đơn đã chuyển sang trạng thái {Get(data, "status")}.") ,
            "fraud.detected" => new RenderedNotification(
                "Phát hiện rủi ro gian lận",
                $"Đối tượng có điểm rủi ro {Get(data, "riskScore")}.") ,
            _ => throw new ArgumentException($"Unknown notification template '{request.TemplateCode}'.")
        };
    }

    public static string? ValidateActionUrl(string? actionUrl)
    {
        if (string.IsNullOrWhiteSpace(actionUrl))
        {
            return null;
        }

        if (!actionUrl.StartsWith("/", StringComparison.Ordinal)
            || actionUrl.StartsWith("//", StringComparison.Ordinal)
            || actionUrl.Length > 500)
        {
            throw new ArgumentException("ActionUrl must be an application-relative URL.");
        }

        return actionUrl;
    }

    private static string Get(IReadOnlyDictionary<string, string?> data, string key) =>
        data.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : "không xác định";
}
