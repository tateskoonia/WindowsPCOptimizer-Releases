using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using WindowsPCOptimizer.Core.Models;

namespace WindowsPCOptimizer.Core.Data;

public sealed class AppDatabase
{
    private readonly string _connectionString;
    private readonly object _writeLock = new();

    public string DatabasePath { get; }

    public AppDatabase(string databasePath)
    {
        DatabasePath = databasePath;
        var dir = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
        }.ToString();
        Initialize();
    }

    private SqliteConnection Open()
    {
        var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var pragma = conn.CreateCommand();
        pragma.CommandText = "PRAGMA journal_mode=WAL; PRAGMA busy_timeout=5000; PRAGMA foreign_keys=ON;";
        pragma.ExecuteNonQuery();
        return conn;
    }

    private void Initialize()
    {
        lock (_writeLock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS settings (
                    key TEXT PRIMARY KEY,
                    value TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS history (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    timestamp TEXT NOT NULL,
                    category TEXT NOT NULL,
                    action TEXT NOT NULL,
                    target TEXT NOT NULL,
                    details TEXT NOT NULL,
                    status TEXT NOT NULL,
                    undoable INTEGER NOT NULL DEFAULT 0,
                    undone INTEGER NOT NULL DEFAULT 0,
                    undo_payload TEXT NULL
                );
                CREATE TABLE IF NOT EXISTS logs (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    timestamp TEXT NOT NULL,
                    level TEXT NOT NULL,
                    source TEXT NOT NULL,
                    message TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS tweak_backups (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    tweak_id TEXT NOT NULL,
                    backup_json TEXT NOT NULL,
                    created_at TEXT NOT NULL,
                    reverted_at TEXT NULL
                );
                CREATE TABLE IF NOT EXISTS startup_backups (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    item_id TEXT NOT NULL,
                    backup_json TEXT NOT NULL,
                    created_at TEXT NOT NULL,
                    reverted_at TEXT NULL
                );
                CREATE TABLE IF NOT EXISTS diagnostic_reports (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    created_at TEXT NOT NULL,
                    health_score REAL NOT NULL,
                    summary TEXT NOT NULL,
                    json TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS ix_history_timestamp ON history(timestamp DESC);
                CREATE INDEX IF NOT EXISTS ix_logs_timestamp ON logs(timestamp DESC);
                """;
            cmd.ExecuteNonQuery();
        }
    }

    // ---------------- Settings ----------------

    public AppSettings GetSettings()
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using (var conn = Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT key, value FROM settings";
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) values[reader.GetString(0)] = reader.GetString(1);
        }

        var defaults = new AppSettings(
            Theme: "dark",
            MinimizeToTray: false,
            ConfirmDestructiveActions: true,
            MonitorRefreshIntervalMs: 1500,
            IncludeWindowsTempInCleanup: true,
            CleanupMinAgeHours: 0,
            UpdateFeedUrl: "",
            TelemetryEnabled: false,
            StartMinimized: false,
            LastCleanupAt: null,
            LastUpdateCheckAt: null,
            LatestKnownVersion: null);

        string Get(string key, string fallback) => values.TryGetValue(key, out var v) ? v : fallback;
        bool GetBool(string key, bool fallback) => bool.TryParse(Get(key, fallback.ToString()), out var b) ? b : fallback;
        int GetInt(string key, int fallback) => int.TryParse(Get(key, fallback.ToString(CultureInfo.InvariantCulture)), NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : fallback;
        DateTime? GetDate(string key) => values.TryGetValue(key, out var v) && DateTime.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d) ? d : null;

        return new AppSettings(
            Theme: Get("theme", defaults.Theme) is "dark" or "light" ? Get("theme", defaults.Theme) : "dark",
            MinimizeToTray: GetBool("minimizeToTray", defaults.MinimizeToTray),
            ConfirmDestructiveActions: GetBool("confirmDestructiveActions", defaults.ConfirmDestructiveActions),
            MonitorRefreshIntervalMs: Math.Clamp(GetInt("monitorRefreshIntervalMs", defaults.MonitorRefreshIntervalMs), 500, 10000),
            IncludeWindowsTempInCleanup: GetBool("includeWindowsTempInCleanup", defaults.IncludeWindowsTempInCleanup),
            CleanupMinAgeHours: Math.Clamp(GetInt("cleanupMinAgeHours", defaults.CleanupMinAgeHours), 0, 720),
            UpdateFeedUrl: Get("updateFeedUrl", defaults.UpdateFeedUrl),
            TelemetryEnabled: false, // telemetry is never sent; kept in the model for UI transparency
            StartMinimized: GetBool("startMinimized", defaults.StartMinimized),
            LastCleanupAt: GetDate("lastCleanupAt"),
            LastUpdateCheckAt: GetDate("lastUpdateCheckAt"),
            LatestKnownVersion: values.TryGetValue("latestKnownVersion", out var lv) ? lv : null);
    }

    public void SaveSettings(AppSettings settings)
    {
        var map = new Dictionary<string, string>
        {
            ["theme"] = settings.Theme,
            ["minimizeToTray"] = settings.MinimizeToTray.ToString(),
            ["confirmDestructiveActions"] = settings.ConfirmDestructiveActions.ToString(),
            ["monitorRefreshIntervalMs"] = Math.Clamp(settings.MonitorRefreshIntervalMs, 500, 10000).ToString(CultureInfo.InvariantCulture),
            ["includeWindowsTempInCleanup"] = settings.IncludeWindowsTempInCleanup.ToString(),
            ["cleanupMinAgeHours"] = Math.Clamp(settings.CleanupMinAgeHours, 0, 720).ToString(CultureInfo.InvariantCulture),
            ["updateFeedUrl"] = settings.UpdateFeedUrl ?? "",
            ["telemetryEnabled"] = "False",
            ["startMinimized"] = settings.StartMinimized.ToString(),
            ["lastCleanupAt"] = settings.LastCleanupAt?.ToString("O", CultureInfo.InvariantCulture) ?? "",
            ["lastUpdateCheckAt"] = settings.LastUpdateCheckAt?.ToString("O", CultureInfo.InvariantCulture) ?? "",
            ["latestKnownVersion"] = settings.LatestKnownVersion ?? "",
        };
        lock (_writeLock)
        {
            using var conn = Open();
            using var tx = conn.BeginTransaction();
            foreach (var (key, value) in map)
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT INTO settings(key, value) VALUES ($k, $v) ON CONFLICT(key) DO UPDATE SET value = excluded.value";
                cmd.Parameters.AddWithValue("$k", key);
                cmd.Parameters.AddWithValue("$v", value);
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    // ---------------- History ----------------

    public long AddHistory(string category, string action, string target, string details, string status, bool undoable = false, string? undoPayload = null)
    {
        lock (_writeLock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO history(timestamp, category, action, target, details, status, undoable, undone, undo_payload)
                VALUES ($ts, $cat, $act, $target, $details, $status, $undoable, 0, $payload);
                SELECT last_insert_rowid();
                """;
            cmd.Parameters.AddWithValue("$ts", DateTime.Now.ToString("O", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("$cat", category);
            cmd.Parameters.AddWithValue("$act", action);
            cmd.Parameters.AddWithValue("$target", target);
            cmd.Parameters.AddWithValue("$details", details);
            cmd.Parameters.AddWithValue("$status", status);
            cmd.Parameters.AddWithValue("$undoable", undoable ? 1 : 0);
            cmd.Parameters.AddWithValue("$payload", (object?)undoPayload ?? DBNull.Value);
            return Convert.ToInt64(cmd.ExecuteScalar());
        }
    }

    public IReadOnlyList<HistoryEntry> GetHistory(int limit = 200)
    {
        limit = Math.Clamp(limit, 1, 2000);
        var list = new List<HistoryEntry>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, timestamp, category, action, target, details, status, undoable, undone FROM history ORDER BY id DESC LIMIT $limit";
        cmd.Parameters.AddWithValue("$limit", limit);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new HistoryEntry(
                reader.GetInt64(0),
                ParseDate(reader.GetString(1)),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5),
                reader.GetString(6),
                reader.GetInt32(7) != 0,
                reader.GetInt32(8) != 0));
        }
        return list;
    }

    public (HistoryEntry Entry, string? UndoPayload)? GetHistoryEntryWithPayload(long id)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, timestamp, category, action, target, details, status, undoable, undone, undo_payload FROM history WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id);
        using var reader = cmd.ExecuteReader();
        if (!reader.Read()) return null;
        var entry = new HistoryEntry(
            reader.GetInt64(0), ParseDate(reader.GetString(1)), reader.GetString(2), reader.GetString(3),
            reader.GetString(4), reader.GetString(5), reader.GetString(6), reader.GetInt32(7) != 0, reader.GetInt32(8) != 0);
        var payload = reader.IsDBNull(9) ? null : reader.GetString(9);
        return (entry, payload);
    }

    public void MarkHistoryUndone(long id)
    {
        lock (_writeLock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE history SET undone = 1 WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
    }

    // ---------------- Logs ----------------

    public void AddLog(string level, string source, string message)
    {
        lock (_writeLock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT INTO logs(timestamp, level, source, message) VALUES ($ts, $level, $source, $message)";
            cmd.Parameters.AddWithValue("$ts", DateTime.Now.ToString("O", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("$level", level);
            cmd.Parameters.AddWithValue("$source", source);
            cmd.Parameters.AddWithValue("$message", message);
            cmd.ExecuteNonQuery();
            // keep the log table bounded
            using var prune = conn.CreateCommand();
            prune.CommandText = "DELETE FROM logs WHERE id NOT IN (SELECT id FROM logs ORDER BY id DESC LIMIT 5000)";
            prune.ExecuteNonQuery();
        }
    }

    public IReadOnlyList<LogEntry> GetLogs(int limit = 300, string? level = null, string? source = null)
    {
        limit = Math.Clamp(limit, 1, 5000);
        var list = new List<LogEntry>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, timestamp, level, source, message FROM logs WHERE ($level IS NULL OR level = $level) AND ($source IS NULL OR source = $source) ORDER BY id DESC LIMIT $limit";
        cmd.Parameters.AddWithValue("$limit", limit);
        cmd.Parameters.AddWithValue("$level", (object?)level ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$source", (object?)source ?? DBNull.Value);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new LogEntry(reader.GetInt64(0), ParseDate(reader.GetString(1)), reader.GetString(2), reader.GetString(3), reader.GetString(4)));
        }
        return list;
    }

    // ---------------- Tweak backups ----------------

    public long AddTweakBackup(string tweakId, string backupJson)
    {
        lock (_writeLock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT INTO tweak_backups(tweak_id, backup_json, created_at) VALUES ($id, $json, $ts); SELECT last_insert_rowid();";
            cmd.Parameters.AddWithValue("$id", tweakId);
            cmd.Parameters.AddWithValue("$json", backupJson);
            cmd.Parameters.AddWithValue("$ts", DateTime.Now.ToString("O", CultureInfo.InvariantCulture));
            return Convert.ToInt64(cmd.ExecuteScalar());
        }
    }

    public (long Id, string BackupJson, DateTime CreatedAt)? GetLatestActiveTweakBackup(string tweakId)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, backup_json, created_at FROM tweak_backups WHERE tweak_id = $id AND reverted_at IS NULL ORDER BY id DESC LIMIT 1";
        cmd.Parameters.AddWithValue("$id", tweakId);
        using var reader = cmd.ExecuteReader();
        if (!reader.Read()) return null;
        return (reader.GetInt64(0), reader.GetString(1), ParseDate(reader.GetString(2)));
    }

    public void MarkTweakBackupReverted(long id)
    {
        lock (_writeLock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE tweak_backups SET reverted_at = $ts WHERE id = $id";
            cmd.Parameters.AddWithValue("$ts", DateTime.Now.ToString("O", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
    }

    // ---------------- Startup backups ----------------

    public long AddStartupBackup(string itemId, string backupJson)
    {
        lock (_writeLock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT INTO startup_backups(item_id, backup_json, created_at) VALUES ($id, $json, $ts); SELECT last_insert_rowid();";
            cmd.Parameters.AddWithValue("$id", itemId);
            cmd.Parameters.AddWithValue("$json", backupJson);
            cmd.Parameters.AddWithValue("$ts", DateTime.Now.ToString("O", CultureInfo.InvariantCulture));
            return Convert.ToInt64(cmd.ExecuteScalar());
        }
    }

    public (long Id, string BackupJson, DateTime CreatedAt)? GetLatestActiveStartupBackup(string itemId)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, backup_json, created_at FROM startup_backups WHERE item_id = $id AND reverted_at IS NULL ORDER BY id DESC LIMIT 1";
        cmd.Parameters.AddWithValue("$id", itemId);
        using var reader = cmd.ExecuteReader();
        if (!reader.Read()) return null;
        return (reader.GetInt64(0), reader.GetString(1), ParseDate(reader.GetString(2)));
    }

    public void MarkStartupBackupReverted(long id)
    {
        lock (_writeLock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE startup_backups SET reverted_at = $ts WHERE id = $id";
            cmd.Parameters.AddWithValue("$ts", DateTime.Now.ToString("O", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
    }

    // ---------------- Diagnostic reports ----------------

    public long AddDiagnosticReport(double healthScore, string summary, IReadOnlyList<DiagnosticCheck> checks)
    {
        lock (_writeLock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT INTO diagnostic_reports(created_at, health_score, summary, json) VALUES ($ts, $score, $summary, $json); SELECT last_insert_rowid();";
            cmd.Parameters.AddWithValue("$ts", DateTime.Now.ToString("O", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("$score", healthScore);
            cmd.Parameters.AddWithValue("$summary", summary);
            cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(checks));
            return Convert.ToInt64(cmd.ExecuteScalar());
        }
    }

    public IReadOnlyList<DiagnosticReport> GetDiagnosticReports(int limit = 20)
    {
        var list = new List<DiagnosticReport>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, created_at, health_score, summary, json FROM diagnostic_reports ORDER BY id DESC LIMIT $limit";
        cmd.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 200));
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var checks = JsonSerializer.Deserialize<List<DiagnosticCheck>>(reader.GetString(4)) ?? new List<DiagnosticCheck>();
            list.Add(new DiagnosticReport(reader.GetInt64(0), ParseDate(reader.GetString(1)), reader.GetDouble(2), reader.GetString(3), checks));
        }
        return list;
    }

    private static DateTime ParseDate(string value)
        => DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d) ? d : DateTime.MinValue;
}
