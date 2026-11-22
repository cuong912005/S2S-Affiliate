using System.Text.Json.Serialization;

namespace S2S.SharedKernel.Filtering;

// Bộ lọc dùng cấu trúc dữ liệu thay SQL để server kiểm soát trường, toán tử và phạm vi truy vấn.
public sealed record QueryFilter
{
    public int PageIndex { get; init; } = 1;
    public int PageSize { get; init; } = 20;
    public string? Search { get; init; }
    public IReadOnlyList<FilterCondition> Conditions { get; init; } = [];
    public IReadOnlyList<SortCondition> Sorts { get; init; } = [];
}

public sealed record FilterCondition(string Field, FilterOperator Operator, object? Value);

public sealed record SortCondition(string Field, SortDirection Direction = SortDirection.Asc);

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FilterOperator
{
    Equal,
    NotEqual,
    Contains,
    GreaterThan,
    GreaterThanOrEqual,
    LessThan,
    LessThanOrEqual,
    In,
    Between
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SortDirection
{
    Asc,
    Desc
}
