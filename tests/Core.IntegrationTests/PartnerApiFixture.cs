using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using S2S.Core.Business.DependencyInjection;
using S2S.Core.Business.Concurrency;
using S2S.Core.DataAccess.Repositories.Campaigns;
using S2S.Core.DataAccess.Repositories.Conversions;
using S2S.Core.DataAccess.Repositories.Tracking;
using S2S.Core.DataAccess.Repositories.Users;
using S2S.Core.Dictionary.DependencyInjection;
using S2S.Core.Management.Api.Controllers;
using S2S.Core.Management.Api.Authentication;
using System.Threading.RateLimiting;
using S2S.Core.Dashboard.Api.Controllers;
using S2S.Core.Model.Campaigns;
using S2S.Core.Model.Conversions;
using S2S.Core.Model.Tracking;
using S2S.Core.Model.Users;
using S2S.Infrastructure.Database;
using S2S.Infrastructure.DependencyInjection;
using S2S.Infrastructure.Middleware;
using S2S.Security.Authentication;
using S2S.Security.DependencyInjection;
using S2S.Security.Tokens;
using S2S.SharedKernel.Authorization;
using S2S.SharedKernel.Enums;

namespace Core.IntegrationTests;

public abstract class PartnerApiFixture : IAsyncLifetime
{
    private readonly string _schema = "partner_api_" + Guid.NewGuid().ToString("N");
    private string _adminConnection = null!;
    private string? _fixtureConnectionString;
    private WebApplication _app = null!;
    protected IServiceProvider Services => _app.Services;
    private readonly string _testStorageRoot = Path.Combine(Path.GetTempPath(), "s2s-partner-" + Guid.NewGuid().ToString("N"));
    protected HttpClient Client = null!;
    protected IDbExecutor Db = null!;
    protected Guid Admin = Guid.NewGuid(), Advertiser = Guid.NewGuid(), OtherAdvertiser = Guid.NewGuid();
    protected Guid Publisher = Guid.NewGuid(), OtherPublisher = Guid.NewGuid();
    protected CampaignEntity Campaign = null!, OtherCampaign = null!;
    protected TrackingLinkEntity Link = null!, OtherLink = null!;
    protected string Root = null!;

    public async Task InitializeAsync()
    {
        _adminConnection = Environment.GetEnvironmentVariable("INTEGRATION_CORE_DB")
            ?? "Host=localhost;Port=55432;Database=s2s_core_test;Username=s2s;Password=s2s_test_password";
        await using (var connection = new NpgsqlConnection(_adminConnection))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand($"create schema {_schema}", connection);
            await command.ExecuteNonQueryAsync();
        }
        var connectionString = new NpgsqlConnectionStringBuilder(_adminConnection) { SearchPath = _schema }.ConnectionString;
        _fixtureConnectionString = connectionString;
        var factory = new NpgsqlConnectionFactory(connectionString);
        Db = new DapperDbExecutor(factory);
        Dapper.DefaultTypeMap.MatchNamesWithUnderscores = true;
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "S2S.Affiliate.slnx"))) directory = directory.Parent;
        Root = directory?.FullName ?? Directory.GetCurrentDirectory();
        if (!File.Exists(Path.Combine(Root, "S2S.Affiliate.slnx"))) throw new InvalidOperationException("Repository root not found");
        string[] scripts = ["001_auth_user_audit.sql", "002_campaign_commission.sql", "003_tracking_click.sql",
            "004_postback_conversion.sql", "005_conversion_approval_reconciliation.sql", "006_invoice_payout.sql",
            "007_reporting_async_task.sql", "011_user_token_version.sql", "012_user_profile_settings.sql",
            "013_dictionary_catalog_conversion_details.sql", "014_conversion_items_product_reporting.sql",
            "015_unified_reporting_views.sql", "016_core_dictionary_read_views.sql", "017_conversion_review_outbox_reporting.sql",
            "018_reconciliation_import_pipeline.sql", "019_reconciliation_pipeline_completion.sql",
            "021_fraud_result_projection.sql", "022_invoice_currency.sql", "023_f0_tracking_delivery.sql",
            "024_campaign_participation.sql", "025_publisher_conversion_audit.sql", "026_integration_sandbox.sql",
            "027_reconciliation_resolutions.sql", "028_report_csv_export.sql", "029_disputes_fraud_bridge.sql",
            "030_report_kafka_retry.sql", "031_import_export_workers.sql", "032_oauth_identities.sql", "033_revenue_report_read_model.sql"];
        foreach (var script in scripts)
        {
            if (script == "021_fraud_result_projection.sql") await Db.ExecuteCommandAsync("drop view vw_core_conversions cascade");
            await Db.ExecuteScriptAsync(await File.ReadAllTextAsync(Path.Combine(Root, "deploy", "database", script)));
        }

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:CoreDatabase"] = connectionString,
            ["ConnectionStrings:Redis"] = "", ["Kafka:BootstrapServers"] = "",
            ["Jwt:Issuer"] = "partner-regression", ["Jwt:Audience"] = "partner-regression",
            ["Jwt:Secret"] = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
            ["Tracking:BaseUrl"] = "https://tracking.example/click",
            ["ObjectStorage:Root"] = _testStorageRoot
        });
        builder.Services.AddControllers().AddApplicationPart(typeof(CampaignsController).Assembly).AddApplicationPart(typeof(ReportsController).Assembly)
            .AddApplicationPart(typeof(S2S.Core.Tracking.Api.Controllers.ClicksController).Assembly)
            .AddApplicationPart(typeof(S2S.Core.Postback.Api.Controllers.PostbacksController).Assembly);
        builder.Services.AddS2SInfrastructure(builder.Configuration);
        builder.Services.AddS2SSecurity(builder.Configuration);
        builder.Services.AddS2SJwtAuthentication(builder.Configuration);
        builder.Services.AddCoreBusiness();
        builder.Services.AddCoreDictionary();
        ConfigureOAuth(builder);
        builder.Services.AddLoginProtection();
        builder.Services.AddRateLimiter(options => options.AddPolicy("oauth", _ =>
            RateLimitPartition.GetNoLimiter("test")));
        _app = builder.Build();
        _app.UseMiddleware<ExceptionHandlingMiddleware>();
        _app.Use(async (context, next) =>
        {
            try { await next(); }
            catch (Exception error)
            {
                // Chỉ dùng cho chẩn đoán khi kiểm thử. Middleware production vẫn ẩn chi tiết nội bộ.
                context.Response.Headers["X-Test-Exception"] = error.GetType().Name;
                Console.WriteLine(error);
                throw;
            }
        });
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.UseRateLimiter();
        _app.MapControllers();
        await _app.StartAsync();
        var address = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        Client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(address) };

        await SeedUserAsync(Admin, SystemRole.Admin);
        await SeedUserAsync(Advertiser, SystemRole.Advertiser);
        await SeedUserAsync(OtherAdvertiser, SystemRole.Advertiser);
        await SeedUserAsync(Publisher, SystemRole.Publisher);
        await SeedUserAsync(OtherPublisher, SystemRole.Publisher);
        Campaign = await SeedCampaignAsync(Advertiser);
        OtherCampaign = await SeedCampaignAsync(OtherAdvertiser);
        Link = await SeedLinkAsync(Publisher);
        OtherLink = await SeedLinkAsync(OtherPublisher);
    }

    protected virtual void ConfigureOAuth(WebApplicationBuilder builder) => builder.Services.AddGoogleOAuth(builder.Configuration);

    private async Task SeedUserAsync(Guid id, SystemRole role) => await new UserRepository(Db).InsertAsync(new UserEntity
    {
        Id = id, Email = id.ToString("N") + "@regression.invalid", PasswordHash = "unused-test-hash", Role = role, Status = UserStatus.Active
    });

    protected async Task<CampaignEntity> SeedCampaignAsync(Guid owner, CampaignStatus status = CampaignStatus.Active)
    {
        var entity = new CampaignEntity { Id = Guid.NewGuid(), AdvertiserId = owner, CampaignCode = Guid.NewGuid().ToString("N"),
            Name = "Regression campaign", LandingUrl = "https://merchant.example", Status = status,
            CommissionType = CommissionType.Percent, CommissionValue = 10, StartDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-5)) };
        await new CampaignRepository(Db).InsertAsync(entity);
        return entity;
    }

    protected async Task<TrackingLinkEntity> SeedLinkAsync(Guid owner)
    {
        var entity = new TrackingLinkEntity { Id = Guid.NewGuid(), CampaignId = Campaign.Id, PublisherId = owner,
            TrackingCode = Guid.NewGuid().ToString("N"), Status = TrackingLinkStatus.Active };
        await new TrackingLinkRepository(Db).InsertAsync(entity);
        return entity;
    }

    protected async Task<ConversionEntity> SeedConversionAsync(string currency = "VND", ConversionStatus status = ConversionStatus.Approved)
    {
        var entity = new ConversionEntity { Id = Guid.NewGuid(), CampaignId = Campaign.Id, PublisherId = Publisher,
            OrderId = Guid.NewGuid().ToString("N"), OrderAmount = 1000000, CommissionAmount = 100000, Currency = currency,
            Status = status, ConvertedAt = DateTime.UtcNow };
        await new ConversionRepository(Db).InsertAsync(entity);
        return entity;
    }

    protected string Token(Guid id, SystemRole role, IEnumerable<string>? permissions = null) =>
        _app.Services.GetRequiredService<IJwtTokenService>().CreateToken(id, "test@regression.invalid", role, 1,
            (permissions ?? RolePermissionMap.ForRole(role)).ToHashSet()).AccessToken;

    protected async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object? body = null,
        Guid? user = null, SystemRole role = SystemRole.Admin, IEnumerable<string>? permissions = null, bool anonymous = false)
    {
        using var message = new HttpRequestMessage(method, url);
        if (!anonymous) message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token(user ?? Admin, role, permissions));
        if (body is not null) message.Content = JsonContent.Create(body);
        return await Client.SendAsync(message);
    }

    protected static async Task<JsonElement> DataAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"HTTP {(int)response.StatusCode}: {text}");
        using var json = JsonDocument.Parse(text);
        return json.RootElement.GetProperty("data").Clone();
    }

    protected static string Version(byte[]? version) => ConcurrencyGuard.Encode(version);

    protected async Task<Guid> GenerateAsync(string currency = "VND")
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var data = await DataAsync(await SendAsync(HttpMethod.Post, "/api/v1/invoices/generate",
            new { PublisherId = Publisher, PeriodFrom = today.AddDays(-1), PeriodTo = today.AddDays(1), Currency = currency }));
        return data.GetProperty("id").GetGuid();
    }

    public async Task DisposeAsync()
    {
        Client?.Dispose();
        if (_app is not null) await _app.DisposeAsync();
        if (Directory.Exists(_testStorageRoot)) Directory.Delete(_testStorageRoot, recursive: true);
        // Mỗi bộ thiết lập kiểm thử có một pool kết nối riêng theo search_path. Giải phóng pool khi xóa
        // lược đồ để số lượng kiểm thử tăng lên không làm cạn kết nối PostgreSQL.
        if (_fixtureConnectionString is not null)
        {
            await using var scopedConnection = new NpgsqlConnection(_fixtureConnectionString);
            NpgsqlConnection.ClearPool(scopedConnection);
        }
        if (_adminConnection is not null)
        {
            await using var connection = new NpgsqlConnection(_adminConnection);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand($"drop schema if exists {_schema} cascade", connection);
            await command.ExecuteNonQueryAsync();
        }
    }
}
