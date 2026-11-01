using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using S2S.Contracts.Reports;
using S2S.Core.DataAccess.Repositories.Reporting;
using S2S.Infrastructure.ObjectStorage;

namespace S2S.Core.Business.Reports;

public static class ReportCsv
{
    public static string Cell(object? value)
    {
        var text = value switch { null => "", DateTime d => d.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture) ?? "", _ => value.ToString() ?? "" };
        // A quoted CSV cell is still interpreted as a formula by spreadsheets.
        if (value is string && text.TrimStart(' ', '\t', '\r', '\n').FirstOrDefault() is '=' or '+' or '-' or '@') text = "'" + text;
        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }
    public static string Line(params object?[] values) => string.Join(',', values.Select(Cell));
}

public sealed class ReportCsvExportProcessor(ReportCsvExportRepository exports, ReportExportDataRepository data,
    IObjectStorage storage, ILogger<ReportCsvExportProcessor> logger)
{
    public async Task ProcessAsync(Guid taskId, CancellationToken ct = default)
    {
        var job = await exports.ClaimAsync(taskId, ct);
        if (job is null) return;
        var token = job.LeaseToken!.Value;
        using var heartbeatCancellation = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var heartbeat = KeepAliveAsync(taskId, token, heartbeatCancellation);
        var temp = Path.Combine(Path.GetTempPath(), "s2s-report-" + Guid.NewGuid().ToString("N") + ".csv");
        var key = $"reports/{taskId:N}/{token:N}.csv";
        var uploaded = false;
        var completed = false;
        try
        {
            var request = JsonSerializer.Deserialize<ExportReportRequest>(job.PayloadJson ?? "", new JsonSerializerOptions(JsonSerializerDefaults.Web))
                ?? throw new InvalidDataException("export_payload_invalid");
            if (request.Format != "csv" || job.CreatedBy is null || job.OwnerRole is null || job.AsOf is null)
                throw new InvalidDataException("export_payload_invalid");
            // Ownership comes exclusively from the persisted task, never from the Kafka envelope.
            request = request with { Range = job.OwnerRole switch {
                "Publisher" => request.Range with { PublisherId = job.CreatedBy, AdvertiserId = null },
                "Advertiser" => request.Range with { AdvertiserId = job.CreatedBy }, _ => request.Range } };
            await using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                await using (var writer = new StreamWriter(file, new UTF8Encoding(true), 65536, leaveOpen: true))
                {
                    await writer.WriteLineAsync("reportType,asOf,timezone,fromDate,toDate,rowKind,campaignId,publisherId,productId,sku,productName,category,currency,clicks,conversions,revenue,commission,unitsSold,grossRevenue,discountAmount,netRevenue".AsMemory(), ct);
                    for (var offset = 0; ; offset += 1000)
                    {
                        heartbeatCancellation.Token.ThrowIfCancellationRequested();
                        var page = await data.PageAsync(request, job.AsOf.Value, offset, heartbeatCancellation.Token);
                        foreach (var row in page)
                            await writer.WriteLineAsync(ReportCsv.Line(request.ReportType, job.AsOf, "UTC", request.Range.FromDate,
                                request.Range.ToDate, row.RowKind, row.CampaignId, row.PublisherId, row.ProductId, row.Sku,
                                row.ProductName, row.Category, row.Currency, row.Clicks, row.Conversions, row.Revenue,
                                row.Commission, row.UnitsSold, row.GrossRevenue, row.DiscountAmount, row.NetRevenue).AsMemory(), ct);
                        if (await exports.HeartbeatAsync(taskId, token, 50, ct) == 0) throw new InvalidOperationException("export_lease_lost");
                        if (page.Count < 1000) break;
                    }
                    await writer.FlushAsync(ct);
                }
                file.Position = 0;
                await storage.UploadAsync(key, file, "text/csv; charset=utf-8", ct);
                uploaded = true;
                completed = await exports.CompleteAsync(taskId, token, key, file.Length, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception error)
        {
            logger.LogWarning("Report export {TaskId} attempt {Attempt} failed ({ErrorType}).", taskId, job.Attempt, error.GetType().Name);
            await exports.FailAsync(taskId, token, error is InvalidDataException ? "export_payload_invalid" : "export_processing_failed", ct);
        }
        finally
        {
            heartbeatCancellation.Cancel();
            try { await heartbeat; } catch (OperationCanceledException) { }
            if (File.Exists(temp)) File.Delete(temp);
            if (uploaded && !completed) await storage.DeleteAsync(key, CancellationToken.None);
        }
    }

    private async Task KeepAliveAsync(Guid id, Guid token, CancellationTokenSource cancellation)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(20));
            while (await timer.WaitForNextTickAsync(cancellation.Token))
                if (await exports.HeartbeatAsync(id, token, 50, cancellation.Token) == 0) { cancellation.Cancel(); return; }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
    }
}
