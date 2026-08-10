namespace S2S.SharedKernel.Attributes;

[AttributeUsage(AttributeTargets.Property, Inherited = false)]
public sealed class RequiredFieldAttribute : Attribute
{
}

[AttributeUsage(AttributeTargets.Property, Inherited = false)]
public sealed class UniqueFieldAttribute : Attribute
{
    public string? GroupName { get; init; }
}

[AttributeUsage(AttributeTargets.Property, Inherited = false)]
public sealed class MaxLengthFieldAttribute(int length) : Attribute
{
    public int Length { get; } = length;
}

[AttributeUsage(AttributeTargets.Property, Inherited = false)]
public sealed class IndexFieldAttribute : Attribute
{
    public string? Name { get; init; }
}

[AttributeUsage(AttributeTargets.Property, Inherited = false)]
public sealed class ForeignKeyFieldAttribute(string refTable, string refColumn) : Attribute
{
    public string RefTable { get; } = refTable;
    public string RefColumn { get; } = refColumn;
}
