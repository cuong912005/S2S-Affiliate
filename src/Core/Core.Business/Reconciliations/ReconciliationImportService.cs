using System.Globalization;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Xml;
using System.Xml.Linq;
using S2S.SharedKernel.Enums;

namespace S2S.Core.Business.Reconciliations;

public sealed record ReconciliationImportProfile(
    IReadOnlyDictionary<string, string>? ColumnMapping = null,
    IReadOnlyDictionary<string, string>? StatusMapping = null,
    string Timezone = "UTC",
    string Culture = "en-US",
    decimal AmountTolerance = 0,
    int HeaderRow = 1,
    string? SheetName = null,
    int MaxRows = 100_000,
    int MaxCellLength = 4_000,
    long MaxExpandedBytes = 256L * 1024 * 1024,
    int MaxSheets = 10);

public sealed record NormalizedImportRow(int RowNumber, string? OrderId, string? Status, decimal? OrderAmount, string? Currency, DateTime? ConvertedAt, bool IsValid, IReadOnlyList<string> Errors, bool IsDuplicate = false);

public interface IReconciliationImportService
{
    IAsyncEnumerable<NormalizedImportRow> ReadAsync(Stream input, ReconciliationImportProfile profile, CancellationToken cancellationToken = default);
}

public sealed class ReconciliationImportService : IReconciliationImportService
{
    private static readonly XNamespace Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    // Đọc tuần tự để kiểm soát bộ nhớ và giữ số dòng gốc cho việc sửa lỗi tệp.
    public async IAsyncEnumerable<NormalizedImportRow> ReadAsync(
        Stream input,
        ReconciliationImportProfile profile,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (!input.CanRead) throw new InvalidDataException("Input stream is not readable.");
        if (profile.HeaderRow < 1) throw new InvalidDataException("Header row must be greater than zero.");
        ValidateSignature(input);
        using var zip = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true);
        ValidateArchive(zip, profile);
        var shared = await ReadSharedStringsAsync(zip, profile.MaxCellLength, cancellationToken);
        var sheet = ResolveWorksheet(zip, profile.SheetName);
        await using var sheetStream = sheet.Open();
        using var reader = XmlReader.Create(sheetStream, SafeXmlSettings());
        Dictionary<string, int>? indexes = null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var culture = ResolveCulture(profile.Culture);
        var rowCount = 0;

        // ReadFromAsync đã chuyển đến hàng kế tiếp. Nếu tiến thêm một lần nữa
        // thì sẽ bỏ qua hàng đó trong XML bảng tính dạng gọn, không thụt lề.
        while (!reader.EOF)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "row")
            {
                await reader.ReadAsync();
                continue;
            }
            var row = (XElement)await XNode.ReadFromAsync(reader, cancellationToken);
            var rowNumber = int.TryParse(row.Attribute("r")?.Value, out var parsedRow) ? parsedRow : rowCount + profile.HeaderRow + 1;
            var cells = ReadCells(row, shared, profile.MaxCellLength);
            if (rowNumber < profile.HeaderRow) continue;
            if (rowNumber == profile.HeaderRow)
            {
                indexes = BuildIndexes(cells, profile.ColumnMapping);
                continue;
            }
            if (indexes is null) throw new InvalidDataException("Header row was not found.");
            if (rowCount >= profile.MaxRows) throw new InvalidDataException("Row limit exceeded.");
            string? Get(string key) => indexes.TryGetValue(key, out var index) && cells.TryGetValue(index, out var value) ? value : null;
            var order = Get("order_id")?.Trim();
            var statusRaw = Get("status")?.Trim();
            var status = profile.StatusMapping is not null && statusRaw is not null && profile.StatusMapping.TryGetValue(statusRaw, out var mapped) ? mapped : statusRaw;
            var hasKnownStatus = Enum.TryParse<ConversionStatus>(status, true, out var normalizedStatus);
            if (hasKnownStatus) status = normalizedStatus.ToString();
            var amount = ParseDecimal(Get("order_amount"), culture);
            var currency = Get("currency")?.Trim().ToUpperInvariant();
            var date = ParseDate(Get("converted_at"), profile.Timezone, culture);
            var errors = new List<string>();
            if (string.IsNullOrWhiteSpace(order)) errors.Add("order_id_required");
            if (string.IsNullOrWhiteSpace(status)) errors.Add("status_required");
            else if (!hasKnownStatus) errors.Add("status_invalid");
            if (amount is null) errors.Add("order_amount_invalid");
            if (string.IsNullOrWhiteSpace(currency)) errors.Add("currency_required");
            if (date is null) errors.Add("converted_at_invalid");
            var duplicate = order is not null && !seen.Add(order);
            if (duplicate) errors.Add("duplicate_order_id");
            rowCount++;
            yield return new(rowNumber, order, status, amount, currency, date, errors.Count == 0, errors, duplicate);
        }
        if (indexes is null) throw new InvalidDataException("Workbook does not contain the configured header row.");
    }

    private static void ValidateSignature(Stream input)
    {
        if (!input.CanSeek) return;
        var position = input.Position;
        Span<byte> signature = stackalloc byte[4];
        if (input.Read(signature) != 4 || !signature.SequenceEqual(new byte[] { 0x50, 0x4B, 0x03, 0x04 })) throw new InvalidDataException("File signature is not a valid XLSX/ZIP archive.");
        input.Position = position;
    }

    // Chặn workbook có macro, đường dẫn bất thường hoặc kích thước bung nén vượt hạn mức.
    private static void ValidateArchive(ZipArchive zip, ReconciliationImportProfile profile)
    {
        if (zip.GetEntry("xl/workbook.xml") is null) throw new InvalidDataException("File is not a valid XLSX workbook.");
        if (zip.GetEntry("EncryptionInfo") is not null || zip.GetEntry("EncryptedPackage") is not null) throw new InvalidDataException("Encrypted workbooks are not supported.");
        if (zip.Entries.Any(e => e.FullName.EndsWith("vbaProject.bin", StringComparison.OrdinalIgnoreCase))) throw new InvalidDataException("Macro-enabled workbooks are not supported.");
        var sheetCount = zip.Entries.Count(e => e.FullName.StartsWith("xl/worksheets/", StringComparison.OrdinalIgnoreCase) && e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase));
        if (sheetCount == 0 || sheetCount > profile.MaxSheets) throw new InvalidDataException("Worksheet count is outside the allowed range.");
        if (zip.Entries.Sum(e => e.Length) > profile.MaxExpandedBytes) throw new InvalidDataException("Expanded workbook size exceeds the configured limit.");
        if (zip.Entries.Any(e => e.FullName.Contains("..", StringComparison.Ordinal) || e.FullName.StartsWith('/'))) throw new InvalidDataException("Workbook contains an unsafe ZIP entry.");
    }

    private static ZipArchiveEntry ResolveWorksheet(ZipArchive zip, string? sheetName)
    {
        if (string.IsNullOrWhiteSpace(sheetName)) return zip.GetEntry("xl/worksheets/sheet1.xml") ?? throw new InvalidDataException("The first worksheet is missing.");
        using var workbookStream = zip.GetEntry("xl/workbook.xml")!.Open();
        var workbook = XDocument.Load(workbookStream);
        XNamespace relationshipNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        var sheet = workbook.Descendants(Ns + "sheet").FirstOrDefault(x => string.Equals(x.Attribute("name")?.Value, sheetName, StringComparison.OrdinalIgnoreCase)) ?? throw new InvalidDataException($"Worksheet '{sheetName}' was not found.");
        var relationshipId = sheet.Attribute(relationshipNs + "id")?.Value ?? throw new InvalidDataException("Worksheet relationship is invalid.");
        using var relationshipsStream = zip.GetEntry("xl/_rels/workbook.xml.rels")?.Open() ?? throw new InvalidDataException("Workbook relationships are missing.");
        var relationships = XDocument.Load(relationshipsStream);
        var target = relationships.Descendants().FirstOrDefault(x => x.Attribute("Id")?.Value == relationshipId)?.Attribute("Target")?.Value?.Replace('\\', '/') ?? throw new InvalidDataException("Worksheet target is invalid.");
        var path = target.StartsWith('/') ? target.TrimStart('/') : $"xl/{target.TrimStart('/')}";
        return zip.GetEntry(path) ?? throw new InvalidDataException("Configured worksheet is missing.");
    }

    private static Dictionary<string, int> BuildIndexes(IReadOnlyDictionary<int, string> header, IReadOnlyDictionary<string, string>? configured)
    {
        var mapping = configured ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["order_id"] = "order_id", ["status"] = "status", ["order_amount"] = "order_amount", ["currency"] = "currency", ["converted_at"] = "converted_at" };
        var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in new[] { "order_id", "status", "order_amount", "currency", "converted_at" })
        {
            var source = mapping.TryGetValue(field, out var mapped) ? mapped : field;
            var match = header.FirstOrDefault(x => string.Equals(x.Value.Trim(), source, StringComparison.OrdinalIgnoreCase));
            if (string.IsNullOrWhiteSpace(match.Value)) throw new InvalidDataException($"Required column '{source}' is missing.");
            result[field] = match.Key;
        }
        return result;
    }

    // Từ chối công thức vì giá trị cache trong XLSX có thể không phản ánh số liệu thực.
    private static Dictionary<int, string> ReadCells(XElement row, IReadOnlyList<string> shared, int maxCellLength)
    {
        var result = new Dictionary<int, string>();
        foreach (var cell in row.Elements(Ns + "c"))
        {
            if (cell.Element(Ns + "f") is not null) throw new InvalidDataException("Formula cells are not supported.");
            var index = 0;
            foreach (var ch in (cell.Attribute("r")?.Value ?? "A1").TakeWhile(char.IsLetter)) index = index * 26 + (char.ToUpperInvariant(ch) - 'A' + 1);
            index--;
            var value = cell.Element(Ns + "v")?.Value ?? cell.Element(Ns + "is")?.Value ?? string.Empty;
            if (cell.Attribute("t")?.Value == "s" && int.TryParse(value, out var sharedIndex) && sharedIndex >= 0 && sharedIndex < shared.Count) value = shared[sharedIndex];
            if (value.Length > maxCellLength) throw new InvalidDataException("Cell length exceeds the configured limit.");
            result[index] = value;
        }
        return result;
    }

    private static async Task<IReadOnlyList<string>> ReadSharedStringsAsync(ZipArchive zip, int maxCellLength, CancellationToken cancellationToken)
    {
        var entry = zip.GetEntry("xl/sharedStrings.xml");
        if (entry is null) return [];
        await using var stream = entry.Open();
        using var reader = XmlReader.Create(stream, SafeXmlSettings());
        var values = new List<string>();
        // ReadFromAsync đặt con trỏ ở nút cùng cấp kế tiếp. Chỉ tiến một lần
        // để tránh bỏ qua một mục sau mỗi mục đọc được trong bảng chuỗi dùng chung dạng gọn.
        while (!reader.EOF)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "si")
            {
                await reader.ReadAsync();
                continue;
            }
            var element = (XElement)await XNode.ReadFromAsync(reader, cancellationToken);
            var value = string.Concat(element.Descendants(Ns + "t").Select(x => x.Value));
            if (value.Length > maxCellLength) throw new InvalidDataException("Shared string length exceeds the configured limit.");
            values.Add(value);
        }
        return values;
    }

    private static XmlReaderSettings SafeXmlSettings() => new() { Async = true, DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true };
    private static CultureInfo ResolveCulture(string culture) { try { return CultureInfo.GetCultureInfo(culture); } catch (CultureNotFoundException) { return CultureInfo.InvariantCulture; } }
    private static decimal? ParseDecimal(string? value, CultureInfo culture) => decimal.TryParse(value?.Trim(), NumberStyles.Number, culture, out var result) || decimal.TryParse(value?.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out result) ? result : null;
    // Diễn giải ngày trong tệp theo múi giờ profile trước khi so sánh với thời gian UTC.
    private static DateTime? ParseDate(string? value, string timezone, CultureInfo culture)
    {
        TimeZoneInfo zone;
        try { zone = TimeZoneInfo.FindSystemTimeZoneById(timezone); } catch { zone = TimeZoneInfo.Utc; }
        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial)) return TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(DateTime.FromOADate(serial), DateTimeKind.Unspecified), zone);
        if (!DateTime.TryParse(value, culture, DateTimeStyles.AllowWhiteSpaces, out var date)) return null;
        return TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(date, DateTimeKind.Unspecified), zone);
    }
}
