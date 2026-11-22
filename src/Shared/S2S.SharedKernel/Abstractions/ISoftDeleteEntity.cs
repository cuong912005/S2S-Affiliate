namespace S2S.SharedKernel.Abstractions;

// Dấu xóa mềm giữ dữ liệu lịch sử trong khi truy vấn thông thường loại bản ghi khỏi kết quả.
public interface ISoftDeleteEntity
{
    bool IsDeleted { get; set; }
}
