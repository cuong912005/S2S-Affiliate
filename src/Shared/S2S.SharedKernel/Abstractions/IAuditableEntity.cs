namespace S2S.SharedKernel.Abstractions;

// Người sửa có thể vắng trong job hệ thống nên thông tin actor được để nullable.
public interface IAuditableEntity
{
    DateTime CreatedAt { get; set; }
    Guid? CreatedBy { get; set; }
    DateTime? UpdatedAt { get; set; }
    Guid? UpdatedBy { get; set; }
}
