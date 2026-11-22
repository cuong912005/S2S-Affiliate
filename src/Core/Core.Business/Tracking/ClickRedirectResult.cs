namespace S2S.Core.Business.Tracking;

// Giữ mã click cùng URL đích để HTTP chỉ chuyển hướng sau khi nghiệp vụ ghi nhận thành công.
public sealed record ClickRedirectResult(Guid ClickId, string ClickCode, string RedirectUrl);
