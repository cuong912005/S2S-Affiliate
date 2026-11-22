using System.Text;
using Dapper;
using S2S.Core.DataAccess.Mapping;
using S2S.SharedKernel.Filtering;
using System.Text.Json;
using System.Text.Json.Serialization;
using S2S.SharedKernel.Exceptions;

namespace S2S.Core.DataAccess.Query;

public sealed class SqlQueryBuilder(EntityMap map)
{
    private static readonly JsonSerializerOptions JsonOptions = new() { Converters = { new JsonStringEnumConverter() } };
    public SqlQuery BuildSelect(QueryFilter filter, bool includePaging = true)
    {
        var parameters = new DynamicParameters();
        var sql = new StringBuilder($"select * from {map.ReadSourceName}");
        AppendWhere(sql, parameters, filter);
        AppendSort(sql, filter);

        if (includePaging)
        {
            var pageSize = Math.Clamp(filter.PageSize, 1, 200);
            var pageIndex = Math.Max(filter.PageIndex, 1);
            parameters.Add("limit", pageSize);
            parameters.Add("offset", (pageIndex - 1) * pageSize);
            sql.Append(" limit @limit offset @offset");
        }

        return new SqlQuery(sql.ToString(), parameters);
    }

    public SqlQuery BuildCount(QueryFilter filter)
    {
        var parameters = new DynamicParameters();
        var sql = new StringBuilder($"select count(1) from {map.ReadSourceName}");
        AppendWhere(sql, parameters, filter);
        return new SqlQuery(sql.ToString(), parameters);
    }

    // Luôn loại bản ghi xóa mềm và chỉ dùng các cột đã ánh xạ từ model.
    private void AppendWhere(StringBuilder sql, DynamicParameters parameters, QueryFilter filter)
    {
        var clauses = new List<string> { "is_deleted = false" };
        var index = 0;

        foreach (var condition in filter.Conditions)
        {
            if (!map.TryGetColumnName(condition.Field, out var columnName))
            {
                continue;
            }

            var parameterName = $"p{index++}";
            var normalized = condition with { Value = NormalizeValue(condition, columnName) };
            var clause = BuildCondition(columnName, parameterName, normalized, parameters);

            if (!string.IsNullOrWhiteSpace(clause))
            {
                clauses.Add(clause);
            }
        }

        if (clauses.Count > 0)
        {
            sql.Append(" where ");
            sql.Append(string.Join(" and ", clauses));
        }
    }

    // Chuyển JSON về kiểu thuộc tính thực để DB nhận đúng kiểu khi lọc enum, số hoặc mảng.
    private object? NormalizeValue(FilterCondition condition, string columnName)
    {
        if (condition.Value is not JsonElement json) return condition.Value;
        var property = map.Properties.First(item => map.GetColumnName(item.Name) == columnName);
        var targetType = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        try
        {
            if (condition.Operator == FilterOperator.Between)
                return json.EnumerateArray().Select(item => JsonSerializer.Deserialize(item.GetRawText(), targetType, JsonOptions)).ToArray();
            if (condition.Operator == FilterOperator.In) targetType = targetType.MakeArrayType();
            return JsonSerializer.Deserialize(json.GetRawText(), targetType, JsonOptions);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException)
        {
            throw new DomainException("invalid_filter_value", "Gia tri bo loc khong hop le.");
        }
    }

    private static string? BuildCondition(
        string columnName,
        string parameterName,
        FilterCondition condition,
        DynamicParameters parameters)
    {
        switch (condition.Operator)
        {
            case FilterOperator.Equal:
                parameters.Add(parameterName, condition.Value);
                return $"{columnName} = @{parameterName}";
            case FilterOperator.NotEqual:
                parameters.Add(parameterName, condition.Value);
                return $"{columnName} <> @{parameterName}";
            case FilterOperator.Contains:
                parameters.Add(parameterName, $"%{condition.Value}%");
                return $"{columnName} ilike @{parameterName}";
            case FilterOperator.GreaterThan:
                parameters.Add(parameterName, condition.Value);
                return $"{columnName} > @{parameterName}";
            case FilterOperator.GreaterThanOrEqual:
                parameters.Add(parameterName, condition.Value);
                return $"{columnName} >= @{parameterName}";
            case FilterOperator.LessThan:
                parameters.Add(parameterName, condition.Value);
                return $"{columnName} < @{parameterName}";
            case FilterOperator.LessThanOrEqual:
                parameters.Add(parameterName, condition.Value);
                return $"{columnName} <= @{parameterName}";
            case FilterOperator.In:
                parameters.Add(parameterName, condition.Value);
                return $"{columnName} = any(@{parameterName})";
            case FilterOperator.Between:
                return BuildBetweenCondition(columnName, parameterName, condition.Value, parameters);
            default:
                return null;
        }
    }

    private static string? BuildBetweenCondition(
        string columnName,
        string parameterName,
        object? value,
        DynamicParameters parameters)
    {
        if (value is not object[] values || values.Length < 2)
        {
            return null;
        }

        parameters.Add($"{parameterName}_from", values[0]);
        parameters.Add($"{parameterName}_to", values[1]);
        return $"{columnName} between @{parameterName}_from and @{parameterName}_to";
    }

    private void AppendSort(StringBuilder sql, QueryFilter filter)
    {
        var sorts = filter.Sorts
            .Where(sort => map.TryGetColumnName(sort.Field, out _))
            .Select(sort =>
            {
                var columnName = map.GetColumnName(sort.Field);
                var direction = sort.Direction == SortDirection.Desc ? "desc" : "asc";
                return $"{columnName} {direction}";
            })
            .ToArray();

        sql.Append(sorts.Length > 0
            ? $" order by {string.Join(", ", sorts)}"
            : $" order by {map.PrimaryKeyColumn} desc");
    }
}
