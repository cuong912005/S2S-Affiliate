using S2S.SharedKernel.Entities;
using S2S.SharedKernel.Exceptions;

namespace S2S.Core.Business.Concurrency;

public static class ConcurrencyGuard
{
    // Các bản ghi mẫu cũ có thể chưa có phiên bản trong cơ sở dữ liệu. Lần sửa đầu tiên vẫn
    // cần chỉ rõ token phiên bản và sẽ nhận giá trị phiên bản hợp lệ từ repository.
    public static string Encode(byte[]? rowVersion) =>
        rowVersion is null ? "unversioned" : Convert.ToBase64String(rowVersion);

    public static void EnsureCurrent<TKey>(BaseEntity<TKey> entity, string? expectedVersion)
        => EnsureCurrent(expectedVersion, Encode(entity.RowVersion), entity.GetType().Name, entity.Id);

    // Buộc client gửi phiên bản đã đọc để tránh ghi đè thay đổi của phiên khác.
    public static void EnsureCurrent(string? expectedVersion, string currentVersion, string entityName, object? entityId)
    {
        if (string.IsNullOrWhiteSpace(expectedVersion))
        {
            throw new DomainException("row_version_required", "Vui lòng tải lại dữ liệu trước khi lưu thay đổi.");
        }

        if (!string.Equals(expectedVersion, currentVersion, StringComparison.Ordinal))
        {
            throw new OptimisticConcurrencyException(entityName, entityId);
        }
    }
}
