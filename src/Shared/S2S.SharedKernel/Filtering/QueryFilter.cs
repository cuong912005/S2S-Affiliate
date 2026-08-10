namespace S2S.SharedKernel.Filtering;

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

public enum SortDirection
{
    Asc,
    Desc
}
