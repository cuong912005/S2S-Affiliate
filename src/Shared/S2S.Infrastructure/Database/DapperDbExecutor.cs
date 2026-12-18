using System.Data;
using System.Data.Common;
using Dapper;

namespace S2S.Infrastructure.Database;

public sealed class DapperDbExecutor(IDbConnectionFactory connectionFactory) : IDbExecutor
{
    // Thực thi lệnh SQL có tham số và trả số dòng bị ảnh hưởng.
    public Task<int> ExecuteCommandAsync(
        string sql,
        object? parameters = null,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default)
    {
        return ExecuteWithConnectionAsync(
            transaction,
            cancellationToken,
            connection =>
            {
                var command = new CommandDefinition(sql, parameters, transaction, cancellationToken: cancellationToken);
                return connection.ExecuteAsync(command);
            });
    }

    // Chạy truy vấn SQL có tham số và ánh xạ danh sách kết quả.
    public async Task<IReadOnlyList<T>> QueryAsync<T>(
        string sql,
        object? parameters = null,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default)
    {
        var rows = await ExecuteWithConnectionAsync(
            transaction,
            cancellationToken,
            async connection =>
            {
                var command = new CommandDefinition(sql, parameters, transaction, cancellationToken: cancellationToken);
                return await connection.QueryAsync<T>(command);
            });

        return rows.AsList();
    }

    // Ánh xạ tối đa một dòng kết quả từ truy vấn SQL có tham số.
    public Task<T?> QuerySingleAsync<T>(
        string sql,
        object? parameters = null,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default)
    {
        return ExecuteWithConnectionAsync(
            transaction,
            cancellationToken,
            connection =>
            {
                var command = new CommandDefinition(sql, parameters, transaction, cancellationToken: cancellationToken);
                return connection.QuerySingleOrDefaultAsync<T>(command);
            });
    }

    public Task<int> ExecuteScriptAsync(
        string script,
        object? parameters = null,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default)
    {
        return ExecuteCommandAsync(script, parameters, transaction, cancellationToken);
    }

    public async Task<IReadOnlyList<T>> ExecuteProcedureAsync<T>(
        string procedureName,
        object? parameters = null,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default)
    {
        var rows = await ExecuteWithConnectionAsync(
            transaction,
            cancellationToken,
            async connection =>
            {
                var command = new CommandDefinition(
                    procedureName,
                    parameters,
                    transaction,
                    commandType: CommandType.StoredProcedure,
                    cancellationToken: cancellationToken);

                return await connection.QueryAsync<T>(command);
            });

        return rows.AsList();
    }

    // Dùng kết nối của giao dịch được truyền vào để các repository không vô tình chạy ngoài transaction.
    private async Task<T> ExecuteWithConnectionAsync<T>(
        IDbTransaction? transaction,
        CancellationToken cancellationToken,
        Func<IDbConnection, Task<T>> action)
    {
        if (transaction?.Connection is not null)
        {
            return await action(transaction.Connection);
        }

        await using DbConnection connection = await connectionFactory.OpenConnectionAsync(cancellationToken);
        return await action(connection);
    }
}
