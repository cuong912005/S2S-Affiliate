namespace S2S.Infrastructure.ObjectStorage;

public sealed record ObjectMetadata(long Size, string? ContentType, string? ETag);

public interface IObjectStorage
{
    Task<string> CreateUploadUrlAsync(string objectKey, TimeSpan lifetime, CancellationToken cancellationToken = default);
    Task<string> CreateDownloadUrlAsync(string objectKey, TimeSpan lifetime, CancellationToken cancellationToken = default);
    Task<ObjectMetadata?> HeadAsync(string objectKey, CancellationToken cancellationToken = default);
    Task<Stream> OpenReadAsync(string objectKey, CancellationToken cancellationToken = default);
    Task UploadAsync(string objectKey, Stream content, string? contentType, CancellationToken cancellationToken = default);
    Task DeleteAsync(string objectKey, CancellationToken cancellationToken = default);
}
