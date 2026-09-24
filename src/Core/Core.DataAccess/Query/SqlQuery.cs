using Dapper;

namespace S2S.Core.DataAccess.Query;

public sealed record SqlQuery(string Sql, DynamicParameters Parameters);
