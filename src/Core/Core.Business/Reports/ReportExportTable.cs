using S2S.Core.DataAccess.Repositories.Reporting;
using S2S.Infrastructure.Exports;

namespace S2S.Core.Business.Reports;

public sealed record ReportExportField(ExportColumn Column, Func<ReportExportDataRow, object?> Value);

public static class ReportExportTable
{
    public static string Title(string reportType) => reportType switch
    {
        "admin:overview" => "Báo cáo tổng quan hệ thống",
        "admin:fraud" => "Báo cáo gian lận",
        "admin:revenue" => "Báo cáo doanh thu",
        "admin:audit-summary" => "Báo cáo tổng hợp kiểm toán",
        "advertiser:campaign-performance" => "Báo cáo hiệu quả chiến dịch",
        "advertiser:conversions" => "Báo cáo chuyển đổi",
        "advertiser:products" => "Báo cáo hiệu quả sản phẩm",
        "advertiser:product-categories" => "Báo cáo hiệu quả danh mục",
        "advertiser:reconciliation" => "Báo cáo đối soát",
        "publisher:performance" => "Báo cáo hiệu quả nhà phân phối",
        "publisher:earnings" => "Báo cáo thu nhập nhà phân phối",
        _ => "Báo cáo"
    };

    // Dùng cùng định nghĩa cột cho các định dạng để CSV, XLSX và PDF giữ cùng ý nghĩa dữ liệu.
    public static IReadOnlyList<ReportExportField> Fields(string reportType)
    {
        if (reportType is "advertiser:products" or "advertiser:product-categories")
        {
            List<ReportExportField> fields = [];
            if (reportType == "advertiser:products") fields.AddRange([
                new(new("Mã sản phẩm", 25), r => r.ProductId?.ToString()),
                new(new("SKU", 18), r => r.Sku),
                new(new("Sản phẩm", 36), r => r.ProductName)]);
            fields.AddRange([
                new(new("Danh mục", 26), r => r.Category),
                new(new("Tiền tệ", 10), r => r.Currency),
                new(new("Đơn hàng", 12, true, "#,##0"), r => r.Conversions),
                new(new("Số lượng bán", 14, true, "#,##0"), r => r.UnitsSold),
                new(new("Doanh thu gộp", 20, true), r => r.GrossRevenue),
                new(new("Giảm giá", 18, true), r => r.DiscountAmount),
                new(new("Doanh thu thuần", 20, true), r => r.NetRevenue)]);
            return fields;
        }
        List<ReportExportField> financial = [new(new("Nhóm dữ liệu", 20), r => r.RowKind == "traffic" ? "Lưu lượng" : "Tài chính")];
        if (reportType == "advertiser:campaign-performance") financial.Add(new(new("Mã chiến dịch", 34), r => r.CampaignId?.ToString()));
        financial.AddRange([
            new(new("Tiền tệ", 10), r => r.Currency),
            new(new("Lượt nhấp", 16, true, "#,##0"), r => r.Clicks),
            new(new("Chuyển đổi", 16, true, "#,##0"), r => r.Conversions),
            new(new("Doanh thu", 22, true), r => r.Revenue),
            new(new("Hoa hồng", 22, true), r => r.Commission)]);
        return financial;
    }
}
