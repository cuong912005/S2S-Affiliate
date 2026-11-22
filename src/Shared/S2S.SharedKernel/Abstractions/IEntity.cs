namespace S2S.SharedKernel.Abstractions;

// Khóa có kiểu chung để repository giữ định danh entity mà không ép mọi model dùng cùng kiểu ID.
public interface IEntity<TKey>
{
    TKey Id { get; set; }
}
