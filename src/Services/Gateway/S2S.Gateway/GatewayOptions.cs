namespace S2S.Gateway;

public sealed class GatewayOptions
{
    public string ManagementUrl { get; set; } = "http://localhost:8083";

    public string DashboardUrl { get; set; } = "http://localhost:8084";

    public string TrackingUrl { get; set; } = "http://localhost:8081";

    public string PostbackUrl { get; set; } = "http://localhost:8082";

    public string FraudUrl { get; set; } = "http://localhost:8088";

    public string NotificationUrl { get; set; } = "http://localhost:8089";
}
