using System.Text;
using Microsoft.Extensions.Configuration;
using S2S.Infrastructure.ObjectStorage;

namespace Core.UnitTests;

public sealed class FileObjectStorageTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "s2s-f0-storage-" + Guid.NewGuid().ToString("N"));
    private FileObjectStorage Storage() => new(new ConfigurationBuilder().AddInMemoryCollection(
        new Dictionary<string, string?> { ["ObjectStorage:Root"] = _root }).Build());

    [Fact]
    public async Task SeparateInstances_ReadPersistedContentTypeBytesAndEtag()
    {
        var data = Encoding.UTF8.GetBytes("a,b\n1,2\n");
        await Storage().UploadAsync("reports/result.bin", new MemoryStream(data), "text/csv; charset=utf-8");
        var reader = Storage();
        var metadata = await reader.HeadAsync("reports/result.bin");
        Assert.NotNull(metadata);
        Assert.Equal("text/csv; charset=utf-8", metadata.ContentType);
        Assert.Equal(data.Length, metadata.Size);
        Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data)).ToLowerInvariant(), metadata.ETag);
        await using var content = await reader.OpenReadAsync("reports/result.bin");
        using var output = new MemoryStream();
        await content.CopyToAsync(output);
        Assert.Equal(data, output.ToArray());
    }

    [Fact]
    public async Task Overwrite_ReplacesMetadataAndDeleteRemovesObject()
    {
        var storage = Storage();
        await storage.UploadAsync("report.bin", new MemoryStream([1, 2]), "application/json");
        await storage.UploadAsync("report.bin", new MemoryStream([3]), "application/pdf");
        Assert.Equal("application/pdf", (await Storage().HeadAsync("report.bin"))!.ContentType);
        await storage.DeleteAsync("report.bin");
        Assert.Null(await storage.HeadAsync("report.bin"));
        Assert.Empty(Directory.GetFiles(Path.Combine(_root, ".s2s-metadata")));
    }

    [Theory]
    [InlineData("old.xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet")]
    [InlineData("old.csv", "text/csv")]
    [InlineData("old.unknown", "application/octet-stream")]
    public async Task LegacyObjectWithoutMetadata_UsesExtension(string key, string contentType)
    {
        Directory.CreateDirectory(_root);
        await File.WriteAllTextAsync(Path.Combine(_root, key), "legacy");
        Assert.Equal(contentType, (await Storage().HeadAsync(key))!.ContentType);
    }

    [Fact]
    public async Task CancelledOverwrite_PreservesOriginalAndCleansTemporaryFiles()
    {
        var storage = Storage();
        await storage.UploadAsync("report.bin", new MemoryStream([1]), "application/json");
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => storage.UploadAsync(
            "report.bin", new MemoryStream([2]), "text/csv", cancelled.Token));
        Assert.Equal("application/json", (await storage.HeadAsync("report.bin"))!.ContentType);
        Assert.Equal(new byte[] { 1 }, await File.ReadAllBytesAsync(Path.Combine(_root, "report.bin")));
        Assert.Empty(Directory.GetFiles(_root, "*.upload", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task MetadataForDifferentBytes_IsNotTrusted()
    {
        var storage = Storage();
        await storage.UploadAsync("report.csv", new MemoryStream([1]), "application/json");
        await File.WriteAllBytesAsync(Path.Combine(_root, "report.csv"), [2]);
        Assert.Equal("text/csv", (await storage.HeadAsync("report.csv"))!.ContentType);
    }

    [Theory]
    [InlineData("../outside")]
    [InlineData(".s2s-metadata/private.json")]
    [InlineData("folder/.s2s-metadata/private.json")]
    public async Task ReservedOrEscapingKey_IsRejected(string key) =>
        await Assert.ThrowsAsync<InvalidOperationException>(() => Storage().UploadAsync(key, new MemoryStream([1]), "text/plain"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }
}
