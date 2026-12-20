using S2S.Core.DataAccess.Repositories.Reporting;
using S2S.Infrastructure.Exports;
using S2S.SharedKernel.Enums;

namespace S2S.Core.Business.Reports;

public sealed record ReportExportField(ExportColumn Column, Func<ReportExportDataRow, object?> Value);

public static class ReportExportTable
{
    public static string Title(string reportType) => reportType switch
    {
        "admin:revenue-grid" or "advertiser:revenue-grid" or "publisher:revenue-grid" => "Báo cáo doanh thu",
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

    public static IReadOnlyList<ReportExportField> GridFields(string group)
    {
        List<ReportExportField> fields = [];
        if (group is "advertiser" or "campaign" or "campaign-publisher" or "order" or "line")
            fields.Add(new(new("Advertiser", 28), r => r.GridRow!.AdvertiserName));
        if (group is "campaign" or "campaign-publisher" or "order" or "line")
            fields.AddRange([
                new(new("Mã chiến dịch", 20), r => r.GridRow!.CampaignCode),
                new(new("Chiến dịch", 28), r => r.GridRow!.CampaignName)]);
        if (group is "publisher" or "campaign-publisher" or "order" or "line")
            fields.Add(new(new("Publisher", 28), r => r.GridRow!.PublisherName));
        if (group is "order" or "line")
            fields.AddRange([
                new(new("Mã chuyển đổi", 36), r => r.GridRow!.ConversionId?.ToString()),
                new(new("Mã đơn", 24), r => r.GridRow!.OrderId),
                new(new("Ngày chuyển đổi (UTC)", 26), r => r.GridRow!.ConvertedAt),
                new(new("Trạng thái", 20), r => ((ConversionStatus)r.GridRow!.ConversionStatus!.Value).ToString())]);
        if (group is "product" or "line")
            fields.AddRange([
                new(new("SKU", 18), r => r.GridRow!.Sku),
                new(new("Hàng hóa", 32), r => r.GridRow!.ProductName),
                new(new("Danh mục", 24), r => r.GridRow!.Category)]);
        if (group == "line")
            fields.AddRange([
                new(new("Tiền tệ hàng hóa", 12), r => r.GridRow!.ItemCurrency),
                new(new("Đơn giá", 18, true), r => r.GridRow!.UnitPrice),
                new(new("Giảm giá", 18, true), r => r.GridRow!.DiscountAmount),
                new(new("Thành tiền hàng", 20, true), r => r.GridRow!.LineAmount)]);
        fields.AddRange([
            new(new("Tiền tệ đơn", 12), r => r.GridRow!.Currency),
            new(new("Số đơn", 12, true, "#,##0"), r => r.GridRow!.Orders),
            new(new("Đơn ghi nhận", 14, true, "#,##0"), r => r.GridRow!.RecognizedOrders),
            new(new("Số lượng", 12, true, "#,##0"), r => r.GridRow!.Quantity),
            new(new("Giá trị còn lại", 20, true), r => r.GridRow!.OrderAmount),
            new(new("Tiền hoàn", 20, true), r => r.GridRow!.RefundedAmount),
            new(new("Doanh thu ghi nhận", 22, true), r => r.GridRow!.Revenue),
            new(new("Hoa hồng ghi nhận", 22, true), r => r.GridRow!.Commission)]);
        return fields;
    }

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
