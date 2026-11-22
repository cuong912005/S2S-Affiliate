using System.Data;

namespace S2S.Infrastructure.Database;

// Nhận giao dịch từ caller để các câu SQL thuộc nhiều repository vẫn commit nguyên tử.
public interface IDbExecutor
{
    Task<int> ExecuteCommandAsync(
        string sql,
        object? parameters = null,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<T>> QueryAsync<T>(
        string sql,
        object? parameters = null,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default);

    Task<T?> QuerySingleAsync<T>(
        string sql,
        object? parameters = null,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default);

    Task<int> ExecuteScriptAsync(
        string script,
        object? parameters = null,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<T>> ExecuteProcedureAsync<T>(
        string procedureName,
        object? parameters = null,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default);
}
