using Microsoft.Extensions.Configuration;

namespace S2S.Infrastructure.Logging;

public static class StartupExtension
{
    // Ưu tiên cấu hình theo môi trường và dùng bản chung khi chưa có tệp riêng.
    public static string LoadConfig(IConfiguration configuration, string environmentName)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentException.ThrowIfNullOrWhiteSpace(environmentName);

        var configRoot = configuration["CONFIG_URL"] ?? Environment.GetEnvironmentVariable("CONFIG_URL");
        var configDirectory = ResolveConfigDirectory(configRoot);
        var environmentConfig = Path.Combine(configDirectory, $"NLog.{environmentName}.config");

        return File.Exists(environmentConfig)
            ? environmentConfig
            : Path.Combine(configDirectory, "NLog.config");
    }

    private static string ResolveConfigDirectory(string? configRoot)
    {
        if (string.IsNullOrWhiteSpace(configRoot))
        {
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Config");
        }

        if (Uri.TryCreate(configRoot, UriKind.Absolute, out var uri) && uri.IsFile)
        {
            return uri.LocalPath;
        }

        return configRoot;
    }
}
