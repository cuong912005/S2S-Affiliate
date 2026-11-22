namespace S2S.SharedKernel.Attributes;

// Đánh dấu khóa để repository xác định cột định danh mà không suy đoán theo tên thuộc tính.
[AttributeUsage(AttributeTargets.Property, Inherited = false)]
public sealed class PrimaryKeyAttribute : Attribute
{
}
