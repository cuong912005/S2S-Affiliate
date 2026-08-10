namespace S2S.SharedKernel.Results;

public sealed record PagedResult<T>(
    IReadOnlyList<T> Items,
    int PageIndex,
    int PageSize,
    long TotalItems)
{
    public long TotalPages => PageSize <= 0 ? 0 : (long)Math.Ceiling((double)TotalItems / PageSize);
}
