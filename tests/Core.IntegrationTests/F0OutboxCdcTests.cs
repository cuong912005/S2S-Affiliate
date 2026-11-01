using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Confluent.Kafka;
using Confluent.Kafka.Admin;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using S2S.Contracts.Events;
using S2S.Contracts.Postbacks;
using S2S.Core.Business.DependencyInjection;
using S2S.Core.Business.Interfaces;
using S2S.Core.Business.Tracking;
using S2S.Core.DataAccess.Repositories.Campaigns;
using S2S.Core.DataAccess.Repositories.Tracking;
using S2S.Core.DataAccess.Repositories.Users;
using S2S.Core.Model.Campaigns;
using S2S.Core.Model.Tracking;
using S2S.Core.Model.Users;
using S2S.Infrastructure.Database;
using S2S.Infrastructure.DependencyInjection;
using S2S.Security.DependencyInjection;
using S2S.Security.Signatures;
using S2S.SharedKernel.Enums;

namespace Core.IntegrationTests;

[Trait("Category", "Integration")]
public sealed class F0OutboxCdcTests
{
    [Fact]
    public async Task CommittedBusinessEvents_AreDeliveredAfterPublisherRecovers()
    {
        var database = Environment.GetEnvironmentVariable("INTEGRATION_CORE_DB")
            ?? "Host=localhost;Port=55432;Database=s2s_core_test;Username=s2s;Password=s2s_test_password";
        var kafka = Environment.GetEnvironmentVariable("INTEGRATION_KAFKA") ?? "localhost:29093";
        var connect = Environment.GetEnvironmentVariable("INTEGRATION_CONNECT_URL") ?? "http://localhost:58083";
        var outageDirectory = Environment.GetEnvironmentVariable("F0_BROKER_OUTAGE_DIR");
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:CoreDatabase"] = database,
            ["ConnectionStrings:Redis"] = "", ["Kafka:BootstrapServers"] = kafka
        }).Build();
        var services = new ServiceCollection().AddLogging();
        services.AddS2SInfrastructure(configuration);
        services.AddS2SSecurity(configuration);
        services.AddCoreBusiness();
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IDbExecutor>();
        var advertiser = Guid.NewGuid();
        var publisher = Guid.NewGuid();
        var users = scope.ServiceProvider.GetRequiredService<IUserRepository>();
        foreach (var (id, role) in new[] { (advertiser, SystemRole.Advertiser), (publisher, SystemRole.Publisher) })
            await users.InsertAsync(new UserEntity { Id = id, Email = $"{id:N}@f0.invalid", PasswordHash = "test-only", Role = role, Status = UserStatus.Active });
        var secret = Guid.NewGuid().ToString("N");
        var key = Guid.NewGuid().ToString("N");
        var campaign = new CampaignEntity
        {
            Id = Guid.NewGuid(), AdvertiserId = advertiser, CampaignCode = "f0-" + Guid.NewGuid().ToString("N"),
            Name = "F0 delivery test", LandingUrl = "https://merchant.invalid/landing", Status = CampaignStatus.Active,
            CommissionType = CommissionType.Percent, CommissionValue = 10,
            StartDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)),
            PostbackApiKeyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant(), PostbackSecret = secret
        };
        await scope.ServiceProvider.GetRequiredService<ICampaignRepository>().InsertAsync(campaign);
        var link = new TrackingLinkEntity { Id = Guid.NewGuid(), CampaignId = campaign.Id, PublisherId = publisher, TrackingCode = "f0-" + Guid.NewGuid().ToString("N"), Status = TrackingLinkStatus.Active };
        await scope.ServiceProvider.GetRequiredService<ITrackingLinkRepository>().InsertAsync(link);

        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = kafka }).Build();
        try
        {
            await admin.CreateTopicsAsync(new[] { "click.received", "conversion.created" }.Select(topic =>
                new TopicSpecification { Name = topic, NumPartitions = 1, ReplicationFactor = 1 }));
        }
        catch (CreateTopicsException error) when (error.Results.All(result => result.Error.Code is ErrorCode.NoError or ErrorCode.TopicAlreadyExists)) { }
        using var consumer = new ConsumerBuilder<string, string>(new ConsumerConfig
        {
            BootstrapServers = kafka, GroupId = "f0-cdc-" + Guid.NewGuid().ToString("N"),
            AutoOffsetReset = AutoOffsetReset.Earliest, EnableAutoCommit = false
        }).Build();
        consumer.Subscribe(["click.received", "conversion.created"]);
        using var http = new HttpClient { BaseAddress = new Uri(connect), Timeout = TimeSpan.FromSeconds(15) };
        ClickRedirectResult? click = null;
        Guid? conversionId = null;
        try
        {
            if (outageDirectory is null)
            {
                (await http.PutAsync("/connectors/core-outbox/pause", null)).EnsureSuccessStatusCode();
                using var pauseTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
                while (true)
                {
                    using var status = JsonDocument.Parse(await http.GetStringAsync("/connectors/core-outbox/status", pauseTimeout.Token));
                    if (status.RootElement.GetProperty("connector").GetProperty("state").GetString() == "PAUSED"
                        && status.RootElement.GetProperty("tasks").EnumerateArray().All(task => task.GetProperty("state").GetString() == "PAUSED")) break;
                    await Task.Delay(200, pauseTimeout.Token);
                }
            }
            else
            {
                Directory.CreateDirectory(outageDirectory);
                await File.WriteAllTextAsync(Path.Combine(outageDirectory, "ready"), "ready");
                await WaitForFileAsync(Path.Combine(outageDirectory, "stopped"));
            }

            click = await scope.ServiceProvider.GetRequiredService<ITrackingBusiness>().TrackClickAsync(
                link.TrackingCode, new ClickRequestContext(null, "f0-integration", null, "f0-cdc"));
            var request = new PostbackConversionRequest(click.ClickCode, Guid.NewGuid().ToString("N"), 100, "VND", "success", DateTime.UtcNow, "", DateTimeOffset.UtcNow.ToUnixTimeSeconds(), null);
            request = request with { Signature = new HmacSignatureService().Sign($"{request.ClickId}|{request.OrderId}|100|VND|success|{request.Timestamp}", secret) };
            var accepted = await scope.ServiceProvider.GetRequiredService<IPostbackBusiness>().ReceiveConversionAsync(campaign.CampaignCode, key, request, "f0-cdc");
            conversionId = accepted.ConversionId;
            Assert.True(accepted.Accepted);
            Assert.Equal(2, await db.QuerySingleAsync<int>(
                "select count(*)::int from outbox_messages where message_key = @click or message_key = @conversion",
                new { click = click.ClickId.ToString(), conversion = conversionId.ToString() }));
        }
        finally
        {
            if (outageDirectory is null)
                (await http.PutAsync("/connectors/core-outbox/resume", null)).EnsureSuccessStatusCode();
            else
            {
                await File.WriteAllTextAsync(Path.Combine(outageDirectory, "committed"), "committed");
                await WaitForFileAsync(Path.Combine(outageDirectory, "restored"));
            }
        }

        var received = new HashSet<string>();
        using var deliveryTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        while (received.Count < 2)
        {
            var message = consumer.Consume(deliveryTimeout.Token);
            if (message.Message.Key != click!.ClickId.ToString() && message.Message.Key != conversionId.ToString()) continue;
            var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
            IntegrationEvent payload = message.Topic == "click.received"
                ? JsonSerializer.Deserialize<ClickReceivedEvent>(message.Message.Value, json)!
                : JsonSerializer.Deserialize<ConversionCreatedEvent>(message.Message.Value, json)!;
            var persistedId = await db.QuerySingleAsync<Guid>("select id from outbox_messages where message_key = @key", new { key = message.Message.Key });
            Assert.Equal(persistedId, payload.EventId);
            Assert.Equal("f0-cdc", payload.CorrelationId);
            Assert.Equal(1, payload.SchemaVersion);
            received.Add(message.Topic);
        }
        Assert.Contains("click.received", received);
        Assert.Contains("conversion.created", received);
        consumer.Close();
    }

    private static async Task WaitForFileAsync(string path)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(180));
        while (!File.Exists(path)) await Task.Delay(200, timeout.Token);
    }
}
