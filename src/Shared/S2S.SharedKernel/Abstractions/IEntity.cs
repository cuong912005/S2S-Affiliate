namespace S2S.SharedKernel.Abstractions;

public interface IEntity<TKey>
{
    TKey Id { get; set; }
}
