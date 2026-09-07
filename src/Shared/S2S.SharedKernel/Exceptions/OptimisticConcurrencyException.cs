namespace S2S.SharedKernel.Exceptions;

public sealed class OptimisticConcurrencyException(string entityName, object? entityId)
    : DomainException(
        "concurrency_conflict",
        $"{entityName} with id '{entityId}' was changed by another operation. Reload the data and try again.",
        409);
