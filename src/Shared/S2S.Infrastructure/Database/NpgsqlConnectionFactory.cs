using System.Data.Common;
using Npgsql;

namespace S2S.Infrastructure.Database;

public sealed class NpgsqlConnectionFactory(string connectionString) : IDbConnectionFactory
{
    // Mỗi lượt xử lý nhận kết nối riêng để không chia sẻ trạng thái giao dịch giữa các request.
    public async Task<DbConnection> OpenConnectionAsync(CancellationToken cancellationToken = default)
    {
        var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }
}
