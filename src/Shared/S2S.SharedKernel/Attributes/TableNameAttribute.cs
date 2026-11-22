namespace S2S.SharedKernel.Attributes;

// Giữ tên bảng tường minh để đổi tên lớp C# không vô tình đổi đích ghi dữ liệu.
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class TableNameAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}
