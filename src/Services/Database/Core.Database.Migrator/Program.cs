using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Npgsql;

const string migrationLockKey = "s2s-affiliate::core-database-migrations";
var connectionString = FirstEnvironmentValue(
    "MIGRATOR_CONNECTION_STRING",
    "ConnectionStrings__CoreDatabase",
    "DATABASE_URL");

if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "A database connection string is required in MIGRATOR_CONNECTION_STRING or ConnectionStrings__CoreDatabase.");
}

var migrationsPath = Path.GetFullPath(Environment.GetEnvironmentVariable("MIGRATIONS_PATH")
    ?? Path.Combine(AppContext.BaseDirectory, "migrations"));
if (!Directory.Exists(migrationsPath))
{
    throw new DirectoryNotFoundException($"Migration directory was not found: {migrationsPath}");
}

var timeout = int.TryParse(Environment.GetEnvironmentVariable("MIGRATION_COMMAND_TIMEOUT_SECONDS"), out var configuredTimeout)
    ? configuredTimeout
    : 120;
var applicationName = Environment.GetEnvironmentVariable("MIGRATION_APPLICATION_NAME") ?? "s2s-core-database-migrator";

await using var dataSource = NpgsqlDataSource.Create(connectionString);
await using var connection = await dataSource.OpenConnectionAsync();
await BootstrapHistoryAsync(connection, timeout, applicationName);

var files = Directory.GetFiles(migrationsPath, "*.sql", SearchOption.TopDirectoryOnly)
    .OrderBy(Path.GetFileName, StringComparer.Ordinal)
    .ToArray();

if (files.Length == 0)
{
    throw new InvalidOperationException($"No .sql migration files were found in {migrationsPath}.");
}

Console.WriteLine($"Found {files.Length} migration(s) in {migrationsPath}.");
// Mỗi migration được kiểm checksum và ghi lịch sử để không chạy lại phiên bản đã áp dụng.
foreach (var file in files)
{
    var version = Path.GetFileNameWithoutExtension(file);
    var name = Path.GetFileName(file);
    var sql = ExpandIncludes(file, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
    var checksum = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sql))).ToLowerInvariant();
    var started = Stopwatch.GetTimestamp();

    await using var transaction = await connection.BeginTransactionAsync();
    await ExecuteAsync(
        connection,
        transaction,
        "select pg_advisory_xact_lock(hashtextextended(@key, 0));",
        timeout,
        ("key", migrationLockKey));

    var appliedChecksum = await ScalarAsync<string?>(
        connection,
        transaction,
        "select checksum from \"schema\".migration_history where version = @version;",
        timeout,
        ("version", version));

    if (appliedChecksum is not null)
    {
        if (!string.Equals(appliedChecksum, checksum, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Migration {name} was already applied with a different checksum. "
                + "The migration is immutable; create a new version instead of editing it.");
        }

        await transaction.CommitAsync();
        Console.WriteLine($"SKIP {name} (already applied).");
        continue;
    }

    try
    {
        await ExecuteAsync(connection, transaction, sql, timeout);
        var elapsedMilliseconds = (long)(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        await ExecuteAsync(
            connection,
            transaction,
            """
            insert into "schema".migration_history
                (version, name, checksum, applied_at, duration_ms, application)
            values (@version, @name, @checksum, clock_timestamp(), @duration, @application);
            """,
            timeout,
            ("version", version),
            ("name", name),
            ("checksum", checksum),
            ("duration", elapsedMilliseconds),
            ("application", applicationName));
        await transaction.CommitAsync();
        Console.WriteLine($"APPLY {name} ({elapsedMilliseconds} ms).");
    }
    catch
    {
        await transaction.RollbackAsync();
        Console.Error.WriteLine($"FAIL {name}. The transaction was rolled back; no later migration was attempted.");
        throw;
    }
}

Console.WriteLine("Database migrations completed successfully.");

static string? FirstEnvironmentValue(params string[] names)
{
    foreach (var name in names)
    {
        var value = Environment.GetEnvironmentVariable(name);
        if (!string.IsNullOrWhiteSpace(value))
        {
            return value;
        }
    }

    return null;
}

static async Task BootstrapHistoryAsync(NpgsqlConnection connection, int timeout, string applicationName)
{
    const string sql = """
        create schema if not exists "schema";
        create table if not exists "schema".migration_history
        (
            version varchar(128) primary key,
            name varchar(255) not null,
            checksum char(64) not null,
            applied_at timestamp with time zone not null default clock_timestamp(),
            duration_ms bigint not null default 0,
            application varchar(200) not null
        );
        """;

    await ExecuteAsync(connection, null, sql, timeout);
}

static async Task ExecuteAsync(
    NpgsqlConnection connection,
    NpgsqlTransaction? transaction,
    string sql,
    int timeout,
    params (string Name, object? Value)[] parameters)
{
    await using var command = new NpgsqlCommand(sql, connection, transaction)
    {
        CommandTimeout = timeout
    };
    foreach (var (name, value) in parameters)
    {
        command.Parameters.AddWithValue(name, value ?? DBNull.Value);
    }

    await command.ExecuteNonQueryAsync();
}

static async Task<T?> ScalarAsync<T>(
    NpgsqlConnection connection,
    NpgsqlTransaction transaction,
    string sql,
    int timeout,
    params (string Name, object? Value)[] parameters)
{
    await using var command = new NpgsqlCommand(sql, connection, transaction)
    {
        CommandTimeout = timeout
    };
    foreach (var (name, value) in parameters)
    {
        command.Parameters.AddWithValue(name, value ?? DBNull.Value);
    }

    var result = await command.ExecuteScalarAsync();
    return result is null or DBNull ? default : (T)result;
}

// Theo dõi chuỗi include để phát hiện vòng lặp trước khi gửi script tới DB.
static string ExpandIncludes(string file, HashSet<string> stack)
{
    var fullPath = Path.GetFullPath(file);
    if (!stack.Add(fullPath))
    {
        throw new InvalidOperationException($"Circular migration include detected at {fullPath}.");
    }

    var builder = new StringBuilder();
    foreach (var line in File.ReadLines(fullPath))
    {
        var match = Regex.Match(line, @"^\s*--\s*@include\s+(?<path>\S+)\s*$", RegexOptions.CultureInvariant);
        if (!match.Success)
        {
            builder.Append(line).Append('\n');
            continue;
        }

        var included = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(fullPath)!, match.Groups["path"].Value));
        if (!File.Exists(included))
        {
            throw new FileNotFoundException($"Migration include was not found: {included}", included);
        }

        builder.Append("-- begin include\n");
        builder.Append(ExpandIncludes(included, stack));
        builder.Append("-- end include\n");
    }

    stack.Remove(fullPath);
    return builder.ToString();
}
