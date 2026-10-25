using Npgsql;

namespace Core.IntegrationTests;

public sealed class SchemaToolkitTests
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task ConversionProjection_ExposesFraudFieldsAndRetainsViewComment()
    {
        var connectionString = Environment.GetEnvironmentVariable("INTEGRATION_CORE_DB")
            ?? "Host=localhost;Port=55432;Database=s2s_core_test;Username=s2s;Password=s2s_test_password";
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var query = new NpgsqlCommand(
            "select fraud_evaluation_id, fraud_evaluated_at, status from public.vw_core_conversions limit 0;",
            connection);
        await using (var reader = await query.ExecuteReaderAsync())
        {
            Assert.Equal("uuid", reader.GetDataTypeName(0));
            Assert.Equal("timestamp with time zone", reader.GetDataTypeName(1));
            Assert.Equal("status", reader.GetName(2));
        }
        await using var comment = new NpgsqlCommand(
            "select obj_description('public.vw_core_conversions'::regclass, 'pg_class');", connection);
        Assert.Equal("Stable read contract for conversions, including invoice membership.",
            await comment.ExecuteScalarAsync());
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task VarcharContract_AcceptsEquivalentTypeAndRejectsLengthDrift()
    {
        var connectionString = Environment.GetEnvironmentVariable("INTEGRATION_CORE_DB")
            ?? "Host=localhost;Port=55432;Database=s2s_core_test;Username=s2s;Password=s2s_test_password";
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var tableName = $"integration_varchar_{Guid.NewGuid():N}";
        await using var create = new NpgsqlCommand(
            $"create table public.{tableName} (reason varchar(500));", connection, transaction);
        await create.ExecuteNonQueryAsync();

        await using var validate = new NpgsqlCommand(
            "select \"schema\".add_column('public', @table, 'reason', @type, true, null);",
            connection, transaction);
        validate.Parameters.AddWithValue("table", tableName);
        validate.Parameters.AddWithValue("type", "varchar(500)");
        await validate.ExecuteNonQueryAsync();

        validate.Parameters["type"].Value = "varchar(501)";
        var error = await Assert.ThrowsAsync<PostgresException>(
            () => validate.ExecuteNonQueryAsync());
        Assert.Equal("P0001", error.SqlState);
        await transaction.RollbackAsync();
    }
}
