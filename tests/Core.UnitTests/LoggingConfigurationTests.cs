using Microsoft.Extensions.Configuration;
using NLog;
using S2S.Infrastructure.Logging;

namespace Core.UnitTests;

public sealed class LoggingConfigurationTests
{
    [Fact]
    public void DevelopmentConfiguration_LoadsCustomElkTarget()
    {
        var configuration = new ConfigurationBuilder().Build();
        var path = StartupExtension.LoadConfig(configuration, "Development");

        Assert.EndsWith("NLog.Development.config", path);
        Assert.True(File.Exists(path));

        var nlogConfiguration = LogManager.Setup().LoadConfigurationFromFile(path).LogFactory.Configuration;

        Assert.NotNull(nlogConfiguration?.FindTargetByName("elk-http"));
        LogManager.Shutdown();
    }
}
