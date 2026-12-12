using System.Globalization;
using Microsoft.Data.Sqlite;
using NeuroFix.Core.Contracts;

namespace NeuroFix.Data;

/// <summary>
/// سجل تدقيق للإضافة فقط على SQLite. لا توجد أي عملية تعديل أو حذف.
/// كل الاستعلامات بمعاملات (لا دمج نصوص في SQL).
/// </summary>
public sealed class SqliteAuditLog : IAuditLog
{
    private const int MaxLimit = 1000;

    private const string CreateTableSql =
        "CREATE TABLE IF NOT EXISTS audit_log (" +
        "id INTEGER PRIMARY KEY AUTOINCREMENT, " +
        "at TEXT NOT NULL, " +
        "plan_id TEXT NOT NULL, " +
        "brick_id TEXT NOT NULL, " +
        "args_json TEXT NOT NULL, " +
        "outcome TEXT NOT NULL, " +
        "reason_key TEXT NOT NULL, " +
        "snapshot_json TEXT NULL);";

    private const string InsertSql =
        "INSERT INTO audit_log (at, plan_id, brick_id, args_json, outcome, reason_key, snapshot_json) " +
        "VALUES ($at, $plan_id, $brick_id, $args_json, $outcome, $reason_key, $snapshot_json); " +
        "SELECT last_insert_rowid();";

    private const string SelectSql =
        "SELECT id, at, plan_id, brick_id, args_json, outcome, reason_key, snapshot_json " +
        "FROM audit_log ORDER BY id DESC LIMIT $limit;";

    private readonly string _databasePath;
    private readonly string _connectionString;
    private volatile bool _initialized;

    public SqliteAuditLog(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        _databasePath = Path.GetFullPath(databasePath);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = _databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString();
    }

    public async Task InitializeAsync(CancellationToken ct)
    {
        var directory = Path.GetDirectoryName(_databasePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = CreateTableSql;
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        _initialized = true;
    }

    public async Task<long> AppendAsync(AuditEntry entry, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(entry);
        await EnsureInitializedAsync(ct).ConfigureAwait(false);

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = InsertSql;
        command.Parameters.AddWithValue("$at", entry.At.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$plan_id", entry.PlanId);
        command.Parameters.AddWithValue("$brick_id", entry.BrickId);
        command.Parameters.AddWithValue("$args_json", entry.ArgsJson);
        command.Parameters.AddWithValue("$outcome", entry.Outcome.ToString());
        command.Parameters.AddWithValue("$reason_key", entry.ReasonKey);
        command.Parameters.AddWithValue("$snapshot_json", (object?)entry.SnapshotJson ?? DBNull.Value);

        var result = await command.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return Convert.ToInt64(result, CultureInfo.InvariantCulture);
    }

    public async Task<IReadOnlyList<AuditEntry>> RecentAsync(int limit, CancellationToken ct)
    {
        await EnsureInitializedAsync(ct).ConfigureAwait(false);
        var clamped = Math.Clamp(limit, 1, MaxLimit);

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = SelectSql;
        command.Parameters.AddWithValue("$limit", clamped);

        var entries = new List<AuditEntry>();
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            entries.Add(new AuditEntry(
                Id: reader.GetInt64(0),
                At: DateTimeOffset.Parse(reader.GetString(1), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                PlanId: reader.GetString(2),
                BrickId: reader.GetString(3),
                ArgsJson: reader.GetString(4),
                Outcome: Enum.Parse<AuditOutcome>(reader.GetString(5)),
                ReasonKey: reader.GetString(6),
                SnapshotJson: reader.IsDBNull(7) ? null : reader.GetString(7)));
        }

        return entries;
    }

    private Task EnsureInitializedAsync(CancellationToken ct) =>
        _initialized ? Task.CompletedTask : InitializeAsync(ct);
}
