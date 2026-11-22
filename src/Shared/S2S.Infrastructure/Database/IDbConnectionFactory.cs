using System.Data.Common;

namespace S2S.Infrastructure.Database;

// Tách việc mở kết nối để executor và unit of work cùng dùng một cấu hình truy cập DB.
public interface IDbConnectionFactory
{
    Task<DbConnection> OpenConnectionAsync(CancellationToken cancellationToken = default);
}
