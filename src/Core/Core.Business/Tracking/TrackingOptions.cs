namespace S2S.Core.Business.Tracking;

// URL công khai được cấu hình riêng vì địa chỉ redirect có thể khác địa chỉ nội bộ của API.
public sealed class TrackingOptions
{
    public string BaseUrl { get; set; } = "http://localhost:5001/click";
}
