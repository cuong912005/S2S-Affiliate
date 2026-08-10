namespace S2S.Core.Business.Tracking;

public sealed record ClickRedirectResult(Guid ClickId, string ClickCode, string RedirectUrl);
