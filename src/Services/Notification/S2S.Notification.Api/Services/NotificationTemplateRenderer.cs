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
            "dispute.changed" => new RenderedNotification(
                "Cập nhật khiếu nại",
                $"Khiếu nại {Get(data, "disputeId")}: {DisputeAction(Get(data, "action"))}."),
            "campaign.participation.changed" => new RenderedNotification(
                "Cập nhật tham gia chiến dịch",
                $"Chiến dịch {Get(data, "campaignName")}: {ParticipationAction(Get(data, "action"))}."),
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

    // Chỉ nhận đường dẫn điều hướng nội bộ để thông báo không dẫn người dùng tới trang ngoài tùy ý.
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

    private static string DisputeAction(string action) => action switch
    {
        "opened" or "create" or "created" => "đã được tiếp nhận",
        "message" => "có phản hồi mới",
        "assign" => "đã được phân công xử lý",
        "escalate" or "deadline" => "đã được chuyển cấp xử lý",
        "resolve" => "đã có kết luận; xem tình trạng áp dụng trong vụ việc",
        "withdraw" => "đã được rút",
        _ => "trạng thái đã thay đổi"
    };

    private static string ParticipationAction(string action) => action switch
    {
        "campaign.application.submitted" => "có đơn đăng ký mới",
        "campaign.application.approve" => "đơn đăng ký đã được chấp thuận",
        "campaign.application.reject" => "đơn đăng ký đã bị từ chối",
        "campaign.application.withdraw" => "đơn đăng ký đã được rút",
        "campaign.membership.joined" => "đã tham gia",
        "campaign.membership.suspend" => "quan hệ tham gia đã tạm ngưng",
        "campaign.membership.resume" => "quan hệ tham gia đã khôi phục",
        "campaign.membership.leave" => "đã rời chiến dịch",
        _ => "trạng thái tham gia đã thay đổi"
    };
}
