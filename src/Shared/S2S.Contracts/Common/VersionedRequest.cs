namespace S2S.Contracts.Common;

// Client gửi lại phiên bản đã đọc để server phát hiện thao tác trên dữ liệu cũ.
public record VersionedRequest
{
    public string? RowVersion { get; init; }
}

public abstract record VersionedView
{
    public string? RowVersion { get; init; }
}
