using System.Globalization;
using System.Data;
using System.Text;
using System.Text.Json;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using S2S.Contracts.Reports;
using S2S.Contracts.Events;
using S2S.Core.DataAccess.Repositories.Reporting;
using S2S.Infrastructure.ObjectStorage;
using S2S.Infrastructure.Exports;

namespace S2S.Core.Business.Reports;

public static class ReportCsv
{
    public static string Cell(object? value)
    {
        var text = value switch { null => "", DateTime d => d.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture) ?? "", _ => value.ToString() ?? "" };
        // Phần mềm bảng tính vẫn có thể hiểu nội dung ô CSV là công thức dù đã đặt trong dấu ngoặc kép.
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
        var current = await exports.GetAsync(taskId, ct);
        if (current is not null) await ProcessDeliveryAsync(new(taskId, current.RunId, current.DeliverySequence), ct);
    }

    // Nhận lease theo lượt chạy để message cũ không xuất đè kết quả của lần retry.
    public async Task<DateTime?> ProcessDeliveryAsync(ReportExportDeliveryEvent delivery, CancellationToken ct = default)
    {
        var claim = await exports.ClaimDeliveryAsync(delivery, ct);
        var job = claim.Job;
        if (job is null) return claim.RetryAt;
        var taskId = job.Id;
        var token = job.LeaseToken!.Value;
        using var heartbeatCancellation = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var heartbeat = KeepAliveAsync(taskId, token, heartbeatCancellation);
        var temp = Path.Combine(Path.GetTempPath(), "s2s-report-" + Guid.NewGuid().ToString("N") + ".tmp");
        string? key = null;
        var uploaded = false;
        var completed = false;
        try
        {
            var request = JsonSerializer.Deserialize<ExportReportRequest>(job.PayloadJson ?? "", new JsonSerializerOptions(JsonSerializerDefaults.Web))
                ?? throw new InvalidDataException("export_payload_invalid");
            if (request.Format is not ("csv" or "xlsx" or "pdf") || request.Range is null || job.CreatedBy is null
                || job.OwnerRole is not ("Admin" or "Advertiser" or "Publisher") || job.AsOf is null)
                throw new InvalidDataException("export_payload_invalid");
            key = $"reports/{taskId:N}/{token:N}.{request.Format}";
            // Chỉ xác định chủ sở hữu từ tác vụ đã lưu, bỏ qua thông tin này trong thông điệp Kafka.
            request = request with { Range = job.OwnerRole switch {
                "Publisher" => request.Range with { PublisherId = job.CreatedBy, AdvertiserId = request.Grid is null ? null : request.Range.AdvertiserId },
                "Advertiser" => request.Range with { AdvertiserId = job.CreatedBy }, _ => request.Range } };
            await using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                await using var snapshot = await data.OpenSnapshotAsync(heartbeatCancellation.Token);
                var gridFields = request.Grid is null ? null : ReportExportTable.GridFields(request.Grid.GroupBy);
                if (request.Format == "csv")
                {
                    await using var writer = new StreamWriter(file, new UTF8Encoding(true), 65536, leaveOpen: true);
                    var header = gridFields is null
                        ? "reportType,asOf,timezone,fromDate,toDate,rowKind,campaignId,publisherId,productId,sku,productName,category,currency,clicks,conversions,revenue,commission,unitsSold,grossRevenue,discountAmount,netRevenue"
                        : ReportCsv.Line(new object?[] { "reportType", "asOf", "timezone", "fromDate", "toDate" }
                            .Concat(gridFields.Select(f => (object?)f.Column.Header)).ToArray());
                    await writer.WriteLineAsync(header.AsMemory(), ct);
                    for (var offset = 0; ; offset += 1000)
                    {
                        heartbeatCancellation.Token.ThrowIfCancellationRequested();
                        var page = await data.PageAsync(request, job.AsOf.Value, offset, snapshot.Transaction, heartbeatCancellation.Token);
                        foreach (var row in page)
                        {
                            var line = gridFields is null ? ReportCsv.Line(request.ReportType, job.AsOf, "UTC", request.Range.FromDate,
                                request.Range.ToDate, row.RowKind, row.CampaignId, row.PublisherId, row.ProductId, row.Sku,
                                row.ProductName, row.Category, row.Currency, row.Clicks, row.Conversions, row.Revenue,
                                row.Commission, row.UnitsSold, row.GrossRevenue, row.DiscountAmount, row.NetRevenue)
                                : ReportCsv.Line(new object?[] { request.ReportType, job.AsOf, "UTC", request.Range.FromDate, request.Range.ToDate }
                                    .Concat(gridFields.Select(f => f.Value(row))).ToArray());
                            await writer.WriteLineAsync(line.AsMemory(), ct);
                        }
                        if (await exports.HeartbeatAsync(taskId, token, 50, ct) == 0) throw new InvalidOperationException("export_lease_lost");
                        if (page.Count < 1000) break;
                    }
                    await writer.FlushAsync(ct);
                }
                else
                {
                    var fields = gridFields ?? ReportExportTable.Fields(request.ReportType);
                    var metadata = new Dictionary<string, string>
                    {
                        ["Kỳ báo cáo"] = $"{request.Range.FromDate:dd/MM/yyyy} - {request.Range.ToDate:dd/MM/yyyy}",
                        ["Mốc yêu cầu (UTC)"] = job.AsOf.Value.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                        ["Chiến dịch"] = request.Range.CampaignId?.ToString() ?? "Tất cả trong phạm vi truy cập",
                        ["Phạm vi"] = "Toàn bộ dữ liệu theo bộ lọc yêu cầu; tách riêng từng loại tiền tệ."
                    };
                    await TabularExport.WriteAsync(file, request.Format, ReportExportTable.Title(request.ReportType), metadata,
                        fields.Select(f => f.Column).ToArray(), RowsAsync(request, job.AsOf.Value, taskId, token, fields, snapshot.Transaction, heartbeatCancellation.Token), heartbeatCancellation.Token);
                }
                await snapshot.CommitAsync(heartbeatCancellation.Token);
                file.Position = 0;
                heartbeatCancellation.Token.ThrowIfCancellationRequested();
                await storage.UploadAsync(key, file, TabularExport.ContentType(request.Format), heartbeatCancellation.Token);
                uploaded = true;
                completed = await exports.CompleteAsync(taskId, token, key, file.Length, ct, TabularExport.ContentType(request.Format));
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception error)
        {
            logger.LogWarning("Report export {TaskId} attempt {Attempt} failed ({ErrorType}).", taskId, job.Attempt, error.GetType().Name);
            var invalid = error is InvalidDataException or JsonException;
            await exports.FailAsync(taskId, token, invalid ? "export_payload_invalid" : "export_processing_failed", ct, permanent: invalid);
        }
        finally
        {
            heartbeatCancellation.Cancel();
            try { await heartbeat; }
            catch (OperationCanceledException) { }
            catch (Exception error) { logger.LogWarning("Export heartbeat stopped ({ErrorType}).", error.GetType().Name); }
            if (File.Exists(temp)) File.Delete(temp);
            if (uploaded && !completed && key is not null) await storage.DeleteAsync(key, CancellationToken.None);
        }
        return null;
    }

    // Gia hạn lease giữa các trang để job lớn không bị worker khác nhận lại khi vẫn đang chạy.
    private async IAsyncEnumerable<IReadOnlyList<object?>> RowsAsync(ExportReportRequest request, DateTime asOf,
        Guid taskId, Guid token, IReadOnlyList<ReportExportField> fields, IDbTransaction transaction, [EnumeratorCancellation] CancellationToken ct)
    {
        for (var offset = 0; ; offset += 1000)
        {
            var page = await data.PageAsync(request, asOf, offset, transaction, ct);
            foreach (var row in page)
            {
                ct.ThrowIfCancellationRequested();
                yield return fields.Select(f => f.Value(row)).ToArray();
            }
            if (await exports.HeartbeatAsync(taskId, token, 50, ct) == 0) throw new InvalidOperationException("export_lease_lost");
            if (page.Count < 1000) break;
        }
    }

    // Hủy lượt xuất khi mất lease để không công bố tệp do worker hết quyền tạo ra.
    private async Task KeepAliveAsync(Guid id, Guid token, CancellationTokenSource cancellation)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(20));
            while (await timer.WaitForNextTickAsync(cancellation.Token))
                if (await exports.HeartbeatAsync(id, token, 50, cancellation.Token) == 0) { cancellation.Cancel(); return; }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception)
        {
            cancellation.Cancel();
            throw;
        }
    }
}
