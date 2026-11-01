using System.Net;
using System.Text.Json;
using Npgsql;
using S2S.Core.DataAccess.Repositories.Audit;
using S2S.Core.Model.Audit;
using S2S.SharedKernel.Enums;

namespace Core.IntegrationTests;

[Trait("Category", "Integration")]
public sealed class F2PublisherAuditTests : PartnerApiFixture
{
    [Fact]
    public async Task Publisher_SearchDetailAndTimeline_AreScopedAndContainOnlyPublicFields()
    {
        var own = await SeedConversionAsync(status: ConversionStatus.Rejected);
        var other = await SeedConversionAsync();
        await Db.ExecuteCommandAsync("update conversions set publisher_id = @publisher where id = @id",
            new { publisher = OtherPublisher, id = other.Id });
        await Db.ExecuteCommandAsync("""
            update conversions set metadata_json = @metadata, rejection_reason = @reason,
                approval_note = @reason, last_change_reason = @reason where id = @id
            """, new { metadata = "{\"ip\":\"private-address\",\"token\":\"private-token\"}", reason = "private-internal-note", id = own.Id });
        var list = await DataAsync(await SendAsync(HttpMethod.Post, "/api/v1/publisher/conversions/search", new { }, Publisher, SystemRole.Publisher));
        Assert.Equal(1, list.GetProperty("totalItems").GetInt64());
        Assert.Equal(own.Id, list.GetProperty("items")[0].GetProperty("id").GetGuid());
        var forged = await DataAsync(await SendAsync(HttpMethod.Post, "/api/v1/publisher/conversions/search",
            new { Conditions = new[] { new { Field = "publisherId", Operator = "Equal", Value = OtherPublisher } } }, Publisher, SystemRole.Publisher));
        Assert.Equal(0, forged.GetProperty("totalItems").GetInt64());
        foreach (var suffix in new[] { "", "/timeline" })
            Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Get, $"/api/v1/publisher/conversions/{other.Id}{suffix}", user: Publisher, role: SystemRole.Publisher)).StatusCode);
        var detail = await DataAsync(await SendAsync(HttpMethod.Get, $"/api/v1/publisher/conversions/{own.Id}", user: Publisher, role: SystemRole.Publisher));
        var timeline = await DataAsync(await SendAsync(HttpMethod.Get, $"/api/v1/publisher/conversions/{own.Id}/timeline", user: Publisher, role: SystemRole.Publisher));
        Assert.Equal("rejected", detail.GetProperty("publicReasonCode").GetString());
        Assert.False(detail.GetProperty("historyIsPartial").GetBoolean());
        Assert.False(timeline.GetProperty("isPartial").GetBoolean());
        foreach (var data in new[] { list, detail, timeline })
        {
            var json = data.GetRawText();
            Assert.DoesNotContain("private-", json);
            Assert.DoesNotContain("metadata", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("approvalNote", json);
            Assert.DoesNotContain("rejectionReason", json);
            Assert.DoesNotContain("fraudScore", json);
            Assert.DoesNotContain("reviewedBy", json);
        }
    }

    [Fact]
    public async Task ReadEndpoints_EnforceRolePermissionAndRejectHiddenFilterFields()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(HttpMethod.Post, "/api/v1/publisher/conversions/search", new { }, anonymous: true)).StatusCode);
        foreach (var role in new[] { SystemRole.Admin, SystemRole.Advertiser })
            Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(HttpMethod.Post, "/api/v1/publisher/conversions/search", new { }, role: role,
                permissions: ["publisher-conversions.read"])).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(HttpMethod.Post, "/api/v1/publisher/conversions/search", new { }, Publisher,
            SystemRole.Publisher, permissions: [])).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(HttpMethod.Post, "/api/v1/audit-logs/search", new { }, Publisher,
            SystemRole.Publisher, permissions: ["audit-logs.read"])).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(HttpMethod.Post, "/api/v1/audit-logs/search", new { }, permissions: [])).StatusCode);
        foreach (var (endpoint, field) in new[] { ("publisher/conversions", "metadataJson"), ("audit-logs", "beforeJson") })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(HttpMethod.Post, $"/api/v1/{endpoint}/search",
                new { Conditions = new[] { new { Field = field, Operator = "Contains", Value = "private" } } },
                endpoint == "audit-logs" ? Admin : Publisher, endpoint == "audit-logs" ? SystemRole.Admin : SystemRole.Publisher)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(HttpMethod.Post, "/api/v1/publisher/conversions/search",
            new { PageSize = 201 }, Publisher, SystemRole.Publisher)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(HttpMethod.Post, "/api/v1/audit-logs/search",
            new { Conditions = new[] { new { Field = "actorId", Operator = "Equal", Value = "invalid-uuid" } } })).StatusCode);
    }

    [Fact]
    public async Task AuditSearchAndDetail_RedactLegacyPayloadsAndMalformedJson()
    {
        var id = Guid.NewGuid();
        await new AuditLogRepository(Db).InsertAsync(new AuditLogEntity
        {
            Id = id, ActorId = Admin, ActorRole = "Admin", Action = "approve", ObjectType = "ConversionEntity",
            ObjectId = Guid.NewGuid().ToString(), CorrelationId = "f2-correlation", IpAddress = "private-ip", UserAgent = "private-agent",
            BeforeJson = "not-json-private-token", AfterJson = JsonSerializer.Serialize(new
            { Status = "Approved", CommissionAmount = 100, ApiKey = "private-key", Signature = "private-signature", Email = "private-email", MetadataJson = "private-metadata", Nested = new { Token = "private-token" }, ApprovalNote = "private-note", PasswordHash = "private-hash" })
        });
        var search = await DataAsync(await SendAsync(HttpMethod.Post, "/api/v1/audit-logs/search", new
        { Conditions = new[] { new { Field = "CorrelationId", Operator = "Equal", Value = "f2-correlation" } } }));
        Assert.Equal(1, search.GetProperty("totalItems").GetInt64());
        Assert.Equal(Admin, search.GetProperty("items")[0].GetProperty("actorId").GetGuid());
        Assert.DoesNotContain("beforeJson", search.GetRawText());
        var detail = await DataAsync(await SendAsync(HttpMethod.Get, $"/api/v1/audit-logs/{id}"));
        Assert.Equal("f2-correlation", detail.GetProperty("log").GetProperty("correlationId").GetString());
        Assert.True(detail.GetProperty("payloadIsRedacted").GetBoolean());
        Assert.Empty(detail.GetProperty("before").EnumerateObject());
        Assert.Equal("Approved", detail.GetProperty("after").GetProperty("Status").GetString());
        Assert.Equal(100, detail.GetProperty("after").GetProperty("CommissionAmount").GetInt32());
        Assert.DoesNotContain("private-", detail.GetRawText());
    }

    [Fact]
    public async Task Timeline_TracksMutationsAtomicallyAndInvoiceStagesDoNotOverlap()
    {
        var conversion = await SeedConversionAsync(status: ConversionStatus.Pending);
        async Task<JsonElement> Read() => await DataAsync(await SendAsync(HttpMethod.Get, $"/api/v1/publisher/conversions/{conversion.Id}", user: Publisher, role: SystemRole.Publisher));
        Assert.Equal("Pending", (await Read()).GetProperty("earningsStage").GetString());
        await DataAsync(await SendAsync(HttpMethod.Post, $"/api/v1/conversions/{conversion.Id}/approve",
            new { Note = "private-review-note", RowVersion = Version(conversion.RowVersion) }, Advertiser, SystemRole.Advertiser));
        Assert.Equal("Approved", (await Read()).GetProperty("earningsStage").GetString());
        var before = await Db.QuerySingleAsync<long>("select count(*) from conversion_public_history where conversion_id = @id", new { id = conversion.Id });
        await Db.ExecuteScriptAsync($"begin; update conversions set commission_amount = 1 where id = '{conversion.Id:D}'; rollback;");
        Assert.Equal(before, await Db.QuerySingleAsync<long>("select count(*) from conversion_public_history where conversion_id = @id", new { id = conversion.Id }));
        var invoiceId = await GenerateAsync();
        var invoiced = await Read();
        Assert.Equal("Invoiced", invoiced.GetProperty("earningsStage").GetString());
        Assert.Equal(invoiceId, invoiced.GetProperty("invoiceId").GetGuid());
        Assert.Equal("Draft", invoiced.GetProperty("invoiceStatus").GetString());
        var approvedBucket = await DataAsync(await SendAsync(HttpMethod.Post, "/api/v1/publisher/conversions/search", new
        { Conditions = new[] { new { Field = "earningsStage", Operator = "Equal", Value = "Approved" } } }, Publisher, SystemRole.Publisher));
        Assert.Equal(0, approvedBucket.GetProperty("totalItems").GetInt64());
        await DataAsync(await SendAsync(HttpMethod.Post, $"/api/v1/invoices/{invoiceId}/issue"));
        await DataAsync(await SendAsync(HttpMethod.Post, $"/api/v1/invoices/{invoiceId}/mark-paid", new { PaidAt = DateTime.UtcNow, PaymentReference = "private-bank-reference" }));
        Assert.Equal("Paid", (await Read()).GetProperty("earningsStage").GetString());
        var timeline = await DataAsync(await SendAsync(HttpMethod.Get, $"/api/v1/publisher/conversions/{conversion.Id}/timeline", user: Publisher, role: SystemRole.Publisher));
        var codes = timeline.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("publicReasonCode").GetString()).ToArray();
        Assert.Contains("pending", codes); Assert.Contains("approved", codes); Assert.Contains("invoice-reserved", codes); Assert.Contains("invoice-issued", codes); Assert.Contains("paid", codes);
        Assert.DoesNotContain("private-", timeline.GetRawText());
        await Assert.ThrowsAsync<PostgresException>(() => Db.ExecuteCommandAsync("delete from conversion_public_history where conversion_id = @id", new { id = conversion.Id }));
    }

    [Fact]
    public async Task MigrationRerun_BackfillsOnlyKnownLegacyStateAndMarksHistoryPartial()
    {
        await Db.ExecuteCommandAsync("alter table conversions disable trigger trg_conversion_public_history");
        var legacy = await SeedConversionAsync(status: ConversionStatus.Rejected);
        await Db.ExecuteCommandAsync("alter table conversions enable trigger trg_conversion_public_history");
        var script = await File.ReadAllTextAsync(Path.Combine(Root, "deploy", "database", "025_publisher_conversion_audit.sql"));
        await Db.ExecuteScriptAsync(script);
        await Db.ExecuteScriptAsync(script);
        var timeline = await DataAsync(await SendAsync(HttpMethod.Get, $"/api/v1/publisher/conversions/{legacy.Id}/timeline", user: Publisher, role: SystemRole.Publisher));
        Assert.True(timeline.GetProperty("isPartial").GetBoolean());
        var entry = Assert.Single(timeline.GetProperty("items").EnumerateArray());
        Assert.Equal("legacy-snapshot", entry.GetProperty("publicReasonCode").GetString());
        Assert.True(entry.GetProperty("isLegacySnapshot").GetBoolean());
    }
}
