using System.Reflection;
using System.Text;
using S2S.SharedKernel.Attributes;

namespace S2S.Core.DataAccess.Mapping;

public sealed class EntityMap
{
    private readonly Dictionary<string, string> _columnsByProperty;

    private EntityMap(string tableName, string readSourceName, IReadOnlyList<PropertyInfo> properties, PropertyInfo primaryKey)
    {
        TableName = tableName;
        ReadSourceName = readSourceName;
        Properties = properties;
        PrimaryKey = primaryKey;
        _columnsByProperty = properties.ToDictionary(property => property.Name, ToSnakeCase, StringComparer.OrdinalIgnoreCase);
    }

    public string TableName { get; }

    public string ReadSourceName { get; }

    public IReadOnlyList<PropertyInfo> Properties { get; }

    public PropertyInfo PrimaryKey { get; }

    public string PrimaryKeyColumn => GetColumnName(PrimaryKey.Name);

    // Tách nguồn đọc khỏi bảng ghi để model có thể đọc view nhưng vẫn cập nhật đúng bảng.
    public static EntityMap Create<TEntity>()
    {
        var entityType = typeof(TEntity);
        var tableName = entityType.GetCustomAttribute<TableNameAttribute>()?.Name ?? ToSnakeCase(entityType.Name);
        var readSourceName = entityType.GetCustomAttribute<ReadViewNameAttribute>()?.Name ?? tableName;
        var properties = entityType.GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(property => property.CanRead && property.CanWrite)
            .ToArray();

        var primaryKey = properties.FirstOrDefault(property => property.GetCustomAttribute<PrimaryKeyAttribute>() is not null)
            ?? properties.FirstOrDefault(property => string.Equals(property.Name, "Id", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"Entity {entityType.Name} does not define a primary key.");

        return new EntityMap(tableName, readSourceName, properties, primaryKey);
    }

    // Chỉ chấp nhận thuộc tính đã ánh xạ để tên cột từ bộ lọc không trở thành SQL tùy ý.
    public string GetColumnName(string propertyName)
    {
        if (!_columnsByProperty.TryGetValue(propertyName, out var columnName))
        {
            throw new InvalidOperationException($"Property {propertyName} is not mapped.");
        }

        return columnName;
    }

    public bool TryGetColumnName(string propertyName, out string columnName)
    {
        return _columnsByProperty.TryGetValue(propertyName, out columnName!);
    }

    private static string ToSnakeCase(PropertyInfo property)
    {
        return ToSnakeCase(property.Name);
    }

    private static string ToSnakeCase(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return value;
        }

        var builder = new StringBuilder(value.Length + 8);

        for (var i = 0; i < value.Length; i++)
        {
            var current = value[i];

            if (char.IsUpper(current) && i > 0)
            {
                builder.Append('_');
            }

            builder.Append(char.ToLowerInvariant(current));
        }

        return builder.ToString();
    }
}
