namespace S2S.SharedKernel.Exceptions;

// HTTP 409 buộc client tải dữ liệu mới trước khi thử lại thay đổi trên bản cũ.
public sealed class OptimisticConcurrencyException(string entityName, object? entityId)
    : DomainException(
        "concurrency_conflict",
        $"{entityName} with id '{entityId}' was changed by another operation. Reload the data and try again.",
        409);
