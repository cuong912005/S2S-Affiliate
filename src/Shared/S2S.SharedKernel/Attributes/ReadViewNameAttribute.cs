namespace S2S.SharedKernel.Attributes;

// Cho phép đọc qua view đã tổng hợp trong khi lệnh ghi vẫn hướng tới bảng gốc.
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ReadViewNameAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}
