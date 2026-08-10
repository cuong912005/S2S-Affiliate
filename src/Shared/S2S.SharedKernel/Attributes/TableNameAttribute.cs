namespace S2S.SharedKernel.Attributes;

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class TableNameAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}
