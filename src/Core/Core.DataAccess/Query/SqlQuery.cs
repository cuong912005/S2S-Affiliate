using Dapper;

namespace S2S.Core.DataAccess.Query;

// Giữ tham số tách khỏi câu SQL để giá trị bộ lọc không bị ghép vào cú pháp truy vấn.
public sealed record SqlQuery(string Sql, DynamicParameters Parameters);
