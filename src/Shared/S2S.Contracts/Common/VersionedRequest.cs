namespace S2S.Contracts.Common;

public record VersionedRequest
{
    public string? RowVersion { get; init; }
}

public abstract record VersionedView
{
    public string? RowVersion { get; init; }
}
