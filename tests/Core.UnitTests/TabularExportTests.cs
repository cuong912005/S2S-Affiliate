using System.Text;
using ClosedXML.Excel;
using PdfSharp.Pdf.IO;
using S2S.Infrastructure.Exports;
using S2S.SharedKernel.Exceptions;

namespace Core.UnitTests;

public sealed class TabularExportTests
{
    private static readonly ExportColumn[] Columns = [new("Mã đơn hàng", 24), new("Sản phẩm", 40), new("Doanh thu", 20, true)];
    private static readonly Dictionary<string, string> Metadata = new() { ["Kỳ báo cáo"] = "01/11/2026 - 02/11/2026", ["Múi giờ"] = "UTC" };

    private static async IAsyncEnumerable<IReadOnlyList<object?>> Rows(int count = 3)
    {
        await Task.CompletedTask;
        for (var i = 0; i < count; i++)
            yield return new object?[] { i == 0 ? "00123456789012345678" : i == 1 ? "=HYPERLINK(\"bad\")" : $"ORDER-{i:D5}",
                "Cà phê Đắk Lắk, đường sữa \"đặc biệt\"", 123456.78m + i };
    }

    [Fact]
    public async Task ExcelPreservesNumericCellsTextIdsAndUntrustedTextWithoutFormulas()
    {
        using var stream = new MemoryStream();
        await TabularExport.WriteAsync(stream, "xlsx", "Báo cáo tiếng Việt", Metadata, Columns, Rows());
        stream.Position = 0;
        using var workbook = new XLWorkbook(stream);
        Assert.Equal(2, workbook.Worksheets.Count);
        Assert.Equal("Báo cáo tiếng Việt", workbook.Worksheet("Thông tin").Cell(1, 1).GetString());
        var sheet = workbook.Worksheet("Dữ liệu");
        Assert.Equal("00123456789012345678", sheet.Cell(2, 1).GetString());
        Assert.Equal("=HYPERLINK(\"bad\")", sheet.Cell(3, 1).GetString());
        Assert.False(sheet.Cell(3, 1).HasFormula);
        Assert.Equal(XLDataType.Number, sheet.Cell(2, 3).DataType);
        Assert.Equal(123456.78m, sheet.Cell(2, 3).GetValue<decimal>());
        Assert.Contains("Đắk Lắk", sheet.Cell(2, 2).GetString());
        Assert.True(sheet.AutoFilter.IsEnabled);
        Assert.Equal(4, sheet.LastRowUsed()!.RowNumber());
    }

    [Fact]
    public async Task PdfEmbedsFontsAndPaginatesAllRows()
    {
        using var stream = new MemoryStream();
        await TabularExport.WriteAsync(stream, "pdf", "Báo cáo tiếng Việt", Metadata, Columns, Rows(240));
        Assert.StartsWith("%PDF-", Encoding.ASCII.GetString(stream.ToArray(), 0, 5));
        stream.Position = 0;
        using var pdf = PdfReader.Open(stream, PdfDocumentOpenMode.Import);
        Assert.True(pdf.PageCount > 1);
        Assert.Equal("Báo cáo tiếng Việt", pdf.Info.Title);
        // Đã nhúng phông Unicode thường và đậm để không phụ thuộc vào phông của máy chủ.
        Assert.Contains("/FontFile2", Encoding.Latin1.GetString(stream.ToArray()));
    }

    [Theory]
    [InlineData("xlsx")]
    [InlineData("pdf")]
    public async Task EmptyResultsStillProduceReadableDocuments(string format)
    {
        using var stream = new MemoryStream();
        await TabularExport.WriteAsync(stream, format, "Không có dữ liệu", Metadata, Columns, Rows(0));
        Assert.True(stream.Length > 100);
    }

    [Theory]
    [InlineData(" XLSX ", "xlsx")]
    [InlineData("PDF", "pdf")]
    [InlineData("csv", "csv")]
    public void NormalizesSupportedFormats(string input, string expected) => Assert.Equal(expected, TabularExport.NormalizeFormat(input));

    [Theory]
    [InlineData("xls")]
    [InlineData("html")]
    [InlineData("../../xlsx")]
    [InlineData(null)]
    public void RejectsUnsupportedFormats(string? input) => Assert.Throws<DomainException>(() => TabularExport.NormalizeFormat(input));
}
