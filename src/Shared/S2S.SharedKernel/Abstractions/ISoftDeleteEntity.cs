namespace S2S.SharedKernel.Abstractions;

public interface ISoftDeleteEntity
{
    bool IsDeleted { get; set; }
}
