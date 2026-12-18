using System.Globalization;
using ClosedXML.Excel;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using PdfSharp.Fonts;
using S2S.SharedKernel.Exceptions;

namespace S2S.Infrastructure.Exports;

public sealed record ExportColumn(string Header, double Width = 18, bool Numeric = false, string NumberFormat = "#,##0.00######");

/// <summary>Xuất tệp Excel và PDF trực tiếp, dùng chung cho báo cáo và kết quả đối soát.</summary>
public static class TabularExport
{
    public const string ExcelContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    private static readonly object FontLock = new();

    public static string NormalizeFormat(string? format, bool allowCsv = true)
    {
        var normalized = format?.Trim().ToLowerInvariant();
        if (normalized is "xlsx" or "pdf" || (allowCsv && normalized == "csv")) return normalized!;
        throw new DomainException("unsupported_export_format", "Vui lòng chọn định dạng Excel (.xlsx) hoặc PDF (.pdf).");
    }

    public static string ContentType(string format) => NormalizeFormat(format) switch
    {
        "xlsx" => ExcelContentType,
        "pdf" => "application/pdf",
        _ => "text/csv; charset=utf-8"
    };

    // Dùng một luồng dữ liệu và định nghĩa cột để các định dạng xuất giữ cùng nội dung nghiệp vụ.
    public static async Task WriteAsync(Stream output, string format, string title,
        IReadOnlyDictionary<string, string> metadata, IReadOnlyList<ExportColumn> columns,
        IAsyncEnumerable<IReadOnlyList<object?>> rows, CancellationToken ct = default)
    {
        format = NormalizeFormat(format, allowCsv: false);
        if (format == "xlsx")
        {
            using var workbook = new XLWorkbook();
            var info = workbook.AddWorksheet("Thông tin");
            info.Cell(1, 1).Value = title;
            info.Range(1, 1, 1, 2).Merge().Style.Font.SetBold().Font.SetFontSize(16);
            var infoRow = 3;
            foreach (var (label, value) in metadata)
            {
                info.Cell(infoRow, 1).Value = label;
                info.Cell(infoRow++, 2).Value = value;
            }
            info.Column(1).Width = 25;
            info.Column(2).Width = 85;
            info.Columns().Style.Alignment.WrapText = true;
            var sheet = workbook.AddWorksheet("Dữ liệu");
            sheet.Style.Font.FontName = "Calibri";
            sheet.Style.Font.FontSize = 11;
            sheet.Style.Alignment.WrapText = true;
            sheet.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
            for (var i = 0; i < columns.Count; i++)
            {
                sheet.Cell(1, i + 1).Value = columns[i].Header;
                sheet.Column(i + 1).Width = columns[i].Width;
                if (columns[i].Numeric) sheet.Column(i + 1).Style.NumberFormat.Format = columns[i].NumberFormat;
            }
            var header = sheet.Range(1, 1, 1, columns.Count);
            header.Style.Fill.BackgroundColor = XLColor.FromHtml("#0F766E");
            header.Style.Font.FontColor = XLColor.White;
            header.Style.Font.Bold = true;
            header.Style.Alignment.WrapText = true;
            sheet.Row(1).Height = 34;
            sheet.SheetView.FreezeRows(1);
            var rowIndex = 2;
            await foreach (var row in rows.WithCancellation(ct))
            {
                ct.ThrowIfCancellationRequested();
                if (rowIndex > 1_048_576) throw new InvalidDataException("excel_row_limit_exceeded");
                for (var i = 0; i < columns.Count; i++)
                {
                    // Gán giá trị dạng văn bản để phần mềm bảng tính đọc mã đơn hàng và SKU đúng kiểu, tránh diễn giải thành công thức.
                    sheet.Cell(rowIndex, i + 1).Value = XLCellValue.FromObject(row[i], CultureInfo.InvariantCulture);
                }
                var lines = columns.Select((column, i) => row[i] is string text
                    ? text.Split('\n').Sum(line => Math.Max(1, (int)Math.Ceiling(line.Length / Math.Max(1, column.Width - 2)))) : 1).Max();
                sheet.Row(rowIndex).Height = Math.Min(409, Math.Max(18, lines * 16));
                rowIndex++;
            }
            sheet.Range(1, 1, Math.Max(1, rowIndex - 1), columns.Count).SetAutoFilter();
            sheet.PageSetup.PageOrientation = XLPageOrientation.Landscape;
            sheet.PageSetup.FitToPages(1, 0);
            sheet.PageSetup.SetRowsToRepeatAtTop(1, 1);
            ct.ThrowIfCancellationRequested();
            workbook.SaveAs(output);
            return;
        }

        // Phông chữ nhúng có giấy phép OFL hoạt động cả trong container Linux không có phông hệ thống.
        lock (FontLock) GlobalFontSettings.FontResolver ??= new ExportFontResolver();
        var document = new Document();
        document.Info.Title = title;
        document.Info.Author = "S2S Affiliate";
        document.Styles[StyleNames.Normal]!.Font.Name = "Noto Sans";
        document.Styles[StyleNames.Normal]!.Font.Size = 9;
        var section = document.AddSection();
        section.PageSetup.PageFormat = columns.Count > 8 ? PageFormat.A3 : PageFormat.A4;
        section.PageSetup.Orientation = Orientation.Landscape;
        section.PageSetup.TopMargin = Unit.FromCentimeter(1.5);
        section.PageSetup.BottomMargin = Unit.FromCentimeter(1.5);
        section.PageSetup.LeftMargin = Unit.FromCentimeter(1.2);
        section.PageSetup.RightMargin = Unit.FromCentimeter(1.2);
        var heading = section.AddParagraph(title);
        heading.Format.Font.Size = 17;
        heading.Format.Font.Bold = true;
        heading.Format.Font.Color = Colors.Teal;
        heading.Format.SpaceAfter = Unit.FromPoint(8);
        foreach (var (label, value) in metadata) section.AddParagraph($"{label}: {value}");
        section.AddParagraph().Format.SpaceAfter = Unit.FromPoint(4);
        var footer = section.Footers.Primary.AddParagraph("S2S Affiliate · Trang ");
        footer.AddPageField();
        footer.AddText(" / ");
        footer.AddNumPagesField();
        footer.Format.Alignment = ParagraphAlignment.Right;
        footer.Format.Font.Size = 8;
        var totalWidth = columns.Sum(c => c.Width);
        var usableWidth = (columns.Count > 8 ? 42 : 29.7) - 2.4;
        Table CreateTable()
        {
            var table = section.AddTable();
            table.Borders.Color = Colors.LightGray;
            table.Borders.Width = Unit.FromPoint(0.4);
            table.TopPadding = Unit.FromPoint(4);
            table.BottomPadding = Unit.FromPoint(4);
            table.Format.Font.Size = 9;
            foreach (var column in columns)
            {
                var pdfColumn = table.AddColumn(Unit.FromCentimeter(usableWidth * column.Width / totalWidth));
                if (column.Numeric) pdfColumn.Format.Alignment = ParagraphAlignment.Right;
            }
            var header = table.AddRow();
            header.HeadingFormat = true;
            header.Shading.Color = Colors.Teal;
            header.Format.Font.Color = Colors.White;
            header.Format.Font.Bold = true;
            for (var i = 0; i < columns.Count; i++) header.Cells[i].AddParagraph(columns[i].Header);
            return table;
        }
        var currentTable = CreateTable();
        var count = 0;
        await foreach (var values in rows.WithCancellation(ct))
        {
            ct.ThrowIfCancellationRequested();
            // Giới hạn chi phí bố trí bảng cho các tệp xuất lớn và vẫn giữ đủ dữ liệu.
            if (count > 0 && count % 200 == 0)
            {
                section.AddParagraph().Format.Font.Size = 1;
                currentTable = CreateTable();
            }
            var row = currentTable.AddRow();
            if (count++ % 2 == 1) row.Shading.Color = Color.FromRgb(240, 249, 248);
            for (var i = 0; i < columns.Count; i++)
            {
                var value = values[i];
                var text = value is IFormattable number && columns[i].Numeric
                    ? number.ToString(columns[i].NumberFormat, CultureInfo.GetCultureInfo("vi-VN"))
                    : Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
                row.Cells[i].AddParagraph(WrapLongTokens(text));
            }
        }
        if (count == 0) section.AddParagraph("Không có dữ liệu trong phạm vi đã chọn.");
        ct.ThrowIfCancellationRequested();
        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.RenderDocument();
        ct.ThrowIfCancellationRequested();
        renderer.PdfDocument.Save(output, closeStream: false);
    }

    // Ngắt chuỗi dài như mã đơn để cột PDF không tràn khỏi vùng in.
    private static string WrapLongTokens(string text) =>
        System.Text.RegularExpressions.Regex.Replace(text, @"[^\s\-]{24,}", match =>
            string.Join('\n', Enumerable.Range(0, (match.Length + 19) / 20)
                .Select(i => match.Value.Substring(i * 20, Math.Min(20, match.Length - i * 20)))));

    private sealed class ExportFontResolver : IFontResolver
    {
        private static readonly Lazy<byte[]> Regular = new(() => ReadFont("NotoSans-Regular.ttf"));
        private static readonly Lazy<byte[]> Bold = new(() => ReadFont("NotoSans-Bold.ttf"));
        public FontResolverInfo ResolveTypeface(string familyName, bool bold, bool italic) => new(bold ? "NotoSans-Bold" : "NotoSans-Regular");
        public byte[] GetFont(string faceName) => faceName == "NotoSans-Bold" ? Bold.Value : Regular.Value;
        private static byte[] ReadFont(string fileName)
        {
            var assembly = typeof(TabularExport).Assembly;
            using var stream = assembly.GetManifestResourceStream(assembly.GetManifestResourceNames().Single(n => n.EndsWith(fileName, StringComparison.Ordinal)))!;
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            return buffer.ToArray();
        }
    }
}
