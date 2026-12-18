using System.Security.Cryptography;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;

namespace S2S.Infrastructure.ObjectStorage;

/// Lưu trữ cục bộ và riêng tư dùng khi phát triển và kiểm thử. Môi trường production có thể thay
/// bằng bộ tích hợp S3 hoặc MinIO mà vẫn giữ giao diện của API và worker.
public sealed class FileObjectStorage(IConfiguration configuration) : IObjectStorage
{
    private readonly string _root = Path.GetFullPath(configuration["ObjectStorage:Root"] ?? Path.Combine(AppContext.BaseDirectory, "objects"));
    private const string MetadataDirectory = ".s2s-metadata";
    public Task<string> CreateUploadUrlAsync(string objectKey, TimeSpan lifetime, CancellationToken cancellationToken = default) => Task.FromResult($"/api/v1/storage/upload/{Uri.EscapeDataString(objectKey)}?expires={DateTimeOffset.UtcNow.Add(lifetime).ToUnixTimeSeconds()}");
    public Task<string> CreateDownloadUrlAsync(string objectKey, TimeSpan lifetime, CancellationToken cancellationToken = default) => Task.FromResult($"/api/v1/storage/download/{Uri.EscapeDataString(objectKey)}?expires={DateTimeOffset.UtcNow.Add(lifetime).ToUnixTimeSeconds()}");
    public async Task<ObjectMetadata?> HeadAsync(string objectKey, CancellationToken cancellationToken = default)
    {
        var path = Resolve(objectKey); if (!File.Exists(path)) return null;
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var size = stream.Length;
        var hash = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken)).ToLowerInvariant();
        var contentType = InferContentType(path);
        var metadataPath = MetadataPath(path);
        if (File.Exists(metadataPath))
        {
            try
            {
                var metadata = JsonSerializer.Deserialize<StoredMetadata>(await File.ReadAllTextAsync(metadataPath, cancellationToken));
                // Sự cố hoặc tải lên đồng thời có thể để lại siêu dữ liệu của nội dung cũ hơn.
                if (metadata?.ETag == hash && MediaTypeHeaderValue.TryParse(metadata.ContentType, out var parsed))
                    contentType = parsed.ToString();
            }
            catch (FileNotFoundException) { } // Việc xóa đồng thời được xử lý an toàn.
            catch (JsonException) { } // Nếu siêu dữ liệu cũ hoặc bị hỏng, suy ra kiểu tệp từ phần mở rộng.
        }
        return new(size, contentType, hash);
    }
    public Task<Stream> OpenReadAsync(string objectKey, CancellationToken cancellationToken = default) => Task.FromResult<Stream>(File.OpenRead(Resolve(objectKey)));
    // Ghi qua tệp tạm trước khi thay thế để người đọc không thấy nội dung mới ghi một phần.
    public async Task UploadAsync(string objectKey, Stream content, string? contentType, CancellationToken cancellationToken = default)
    {
        var path = Resolve(objectKey); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var storedContentType = string.IsNullOrWhiteSpace(contentType) ? InferContentType(path) : ParseContentType(contentType);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".upload";
        var metadataPath = MetadataPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(metadataPath)!);
        var temporaryMetadata = metadataPath + "." + Guid.NewGuid().ToString("N") + ".upload";
        try
        {
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
                await content.CopyToAsync(output, cancellationToken);
            string hash;
            await using (var uploaded = File.OpenRead(temporary))
                hash = Convert.ToHexString(await SHA256.HashDataAsync(uploaded, cancellationToken)).ToLowerInvariant();
            await File.WriteAllTextAsync(temporaryMetadata, JsonSerializer.Serialize(new StoredMetadata(hash, storedContentType)), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, path, true);
            File.Move(temporaryMetadata, metadataPath, true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
            if (File.Exists(temporaryMetadata)) File.Delete(temporaryMetadata);
        }
    }
    public Task DeleteAsync(string objectKey, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = Resolve(objectKey);
        if (File.Exists(path)) File.Delete(path);
        var metadataPath = MetadataPath(path);
        if (File.Exists(metadataPath)) File.Delete(metadataPath);
        return Task.CompletedTask;
    }
    // Giới hạn đường dẫn trong thư mục lưu trữ để object key không truy cập tệp ngoài phạm vi.
    private string Resolve(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Contains("..", StringComparison.Ordinal) || Path.IsPathRooted(key)
            || key.Split('/', '\\').Contains(MetadataDirectory, StringComparer.OrdinalIgnoreCase)) throw new InvalidOperationException("Invalid object key.");
        var path = Path.GetFullPath(Path.Combine(_root, key.Replace('/', Path.DirectorySeparatorChar)));
        if (!path.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Invalid object key.");
        return path;
    }

    private string MetadataPath(string path)
    {
        var relative = Path.GetRelativePath(_root, path).Replace('\\', '/');
        var name = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(relative))).ToLowerInvariant();
        return Path.Combine(_root, MetadataDirectory, name + ".json");
    }

    private static string ParseContentType(string value) => value.Length <= 256 && !value.Any(char.IsControl)
        && MediaTypeHeaderValue.TryParse(value, out var parsed)
            ? parsed.ToString() : throw new ArgumentException("Invalid object content type.", nameof(value));

    private static string InferContentType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        ".csv" => "text/csv",
        ".json" => "application/json",
        ".pdf" => "application/pdf",
        ".txt" => "text/plain",
        _ => "application/octet-stream"
    };

    private sealed record StoredMetadata(string ETag, string ContentType);
}
