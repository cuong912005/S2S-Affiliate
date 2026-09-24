using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;

namespace S2S.Infrastructure.ObjectStorage;

/// Local/private storage implementation used by development and tests. Production can replace it
/// with an S3/MinIO adapter without changing API or worker contracts.
public sealed class FileObjectStorage(IConfiguration configuration) : IObjectStorage
{
    private readonly string _root = Path.GetFullPath(configuration["ObjectStorage:Root"] ?? Path.Combine(AppContext.BaseDirectory, "objects"));
    public Task<string> CreateUploadUrlAsync(string objectKey, TimeSpan lifetime, CancellationToken cancellationToken = default) => Task.FromResult($"/api/v1/storage/upload/{Uri.EscapeDataString(objectKey)}?expires={DateTimeOffset.UtcNow.Add(lifetime).ToUnixTimeSeconds()}");
    public Task<string> CreateDownloadUrlAsync(string objectKey, TimeSpan lifetime, CancellationToken cancellationToken = default) => Task.FromResult($"/api/v1/storage/download/{Uri.EscapeDataString(objectKey)}?expires={DateTimeOffset.UtcNow.Add(lifetime).ToUnixTimeSeconds()}");
    public async Task<ObjectMetadata?> HeadAsync(string objectKey, CancellationToken cancellationToken = default)
    {
        var path = Resolve(objectKey); if (!File.Exists(path)) return null;
        var info = new FileInfo(path);
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken)).ToLowerInvariant();
        return new(info.Length, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", hash);
    }
    public Task<Stream> OpenReadAsync(string objectKey, CancellationToken cancellationToken = default) => Task.FromResult<Stream>(File.OpenRead(Resolve(objectKey)));
    public async Task UploadAsync(string objectKey, Stream content, string? contentType, CancellationToken cancellationToken = default)
    {
        var path = Resolve(objectKey); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".upload";
        try
        {
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
                await content.CopyToAsync(output, cancellationToken);
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    public Task DeleteAsync(string objectKey, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = Resolve(objectKey);
        if (File.Exists(path)) File.Delete(path);
        return Task.CompletedTask;
    }
    private string Resolve(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Contains("..", StringComparison.Ordinal) || Path.IsPathRooted(key)) throw new InvalidOperationException("Invalid object key.");
        var path = Path.GetFullPath(Path.Combine(_root, key.Replace('/', Path.DirectorySeparatorChar)));
        if (!path.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Invalid object key.");
        return path;
    }
}
