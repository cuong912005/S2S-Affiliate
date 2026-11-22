namespace S2S.SharedKernel.Results;

// Giữ tổng số dòng ngoài trang hiện tại để client tính phân trang mà không tải toàn bộ dữ liệu.
public sealed record PagedResult<T>(
    IReadOnlyList<T> Items,
    int PageIndex,
    int PageSize,
    long TotalItems)
{
    public long TotalPages => PageSize <= 0 ? 0 : (long)Math.Ceiling((double)TotalItems / PageSize);
}
