using S2S.SharedKernel.Abstractions;
using S2S.SharedKernel.Attributes;

namespace S2S.SharedKernel.Entities;

public abstract class BaseEntity<TKey> : IEntity<TKey>, IAuditableEntity, ISoftDeleteEntity
{
    [PrimaryKey]
    public TKey Id { get; set; } = default!;

    public DateTime CreatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
    public bool IsDeleted { get; set; }
    public byte[]? RowVersion { get; set; }
}
