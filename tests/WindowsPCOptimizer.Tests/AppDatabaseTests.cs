using WindowsPCOptimizer.Core.Data;
using WindowsPCOptimizer.Core.Models;

namespace WindowsPCOptimizer.Tests;

public class AppDatabaseTests : IDisposable
{
    private readonly string _dir;
    private readonly AppDatabase _db;

    public AppDatabaseTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "pco-db-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _db = new AppDatabase(Path.Combine(_dir, "test.db"));
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { /* SQLite files may still be locked briefly */ }
    }

    [Fact]
    public void Settings_ReturnSensibleDefaults()
    {
        var s = _db.GetSettings();
        Assert.Equal("dark", s.Theme);
        Assert.Equal(1500, s.MonitorRefreshIntervalMs);
        Assert.True(s.ConfirmDestructiveActions);
        Assert.True(s.IncludeWindowsTempInCleanup);
        Assert.False(s.TelemetryEnabled);
        Assert.Equal("", s.UpdateFeedUrl);
    }

    [Fact]
    public void Settings_RoundTripAndClampInvalidValues()
    {
        var now = new DateTime(2026, 5, 1, 12, 30, 0, DateTimeKind.Local);
        _db.SaveSettings(_db.GetSettings() with
        {
            Theme = "light", MinimizeToTray = true, MonitorRefreshIntervalMs = 50, CleanupMinAgeHours = 99999,
            UpdateFeedUrl = "https://example.com/feed.json", IncludeWindowsTempInCleanup = false, LastCleanupAt = now,
            TelemetryEnabled = true,
        });

        var s = _db.GetSettings();
        Assert.Equal("light", s.Theme);
        Assert.True(s.MinimizeToTray);
        Assert.Equal(500, s.MonitorRefreshIntervalMs);       // clamped to minimum
        Assert.Equal(720, s.CleanupMinAgeHours);             // clamped to maximum
        Assert.Equal("https://example.com/feed.json", s.UpdateFeedUrl);
        Assert.False(s.IncludeWindowsTempInCleanup);
        Assert.Equal(now, s.LastCleanupAt);
        Assert.False(s.TelemetryEnabled);                    // telemetry can never be enabled
    }

    [Fact]
    public void History_AddReadAndMarkUndone()
    {
        var id = _db.AddHistory("tweaks", "Zastosowano ustawienie", "Test", "Szczegóły", "success", undoable: true, undoPayload: "{\"tweakId\":\"x\"}");
        var entry = _db.GetHistory().Single();
        Assert.Equal(id, entry.Id);
        Assert.True(entry.Undoable);
        Assert.False(entry.Undone);
        Assert.Equal("Test", entry.Target);

        var withPayload = _db.GetHistoryEntryWithPayload(id);
        Assert.NotNull(withPayload);
        Assert.Equal("{\"tweakId\":\"x\"}", withPayload!.Value.UndoPayload);

        _db.MarkHistoryUndone(id);
        Assert.True(_db.GetHistory().Single().Undone);
        Assert.Null(_db.GetHistoryEntryWithPayload(999999));
    }

    [Fact]
    public void History_IsOrderedNewestFirst()
    {
        _db.AddHistory("cleaner", "A", "t1", "d", "success");
        _db.AddHistory("cleaner", "B", "t2", "d", "success");
        var list = _db.GetHistory();
        Assert.Equal("B", list[0].Action);
        Assert.Equal("A", list[1].Action);
    }

    [Fact]
    public void Logs_FilterByLevelAndSource()
    {
        _db.AddLog("Info", "Cleaner", "scan started");
        _db.AddLog("Warning", "Startup", "access denied");
        _db.AddLog("Error", "Startup", "failed");

        Assert.Equal(3, _db.GetLogs().Count);
        Assert.Equal(2, _db.GetLogs(source: "Startup").Count);
        Assert.Single(_db.GetLogs(level: "Error"));
        Assert.Equal("scan started", _db.GetLogs(source: "Cleaner").Single().Message);
    }

    [Fact]
    public void TweakBackups_LifecycleReturnsLatestActive()
    {
        Assert.Null(_db.GetLatestActiveTweakBackup("tweak-a"));
        var first = _db.AddTweakBackup("tweak-a", "{\"v\":1}");
        var second = _db.AddTweakBackup("tweak-a", "{\"v\":2}");
        var latest = _db.GetLatestActiveTweakBackup("tweak-a");
        Assert.NotNull(latest);
        Assert.Equal(second, latest!.Value.Id);
        Assert.Equal("{\"v\":2}", latest.Value.BackupJson);

        _db.MarkTweakBackupReverted(second);
        latest = _db.GetLatestActiveTweakBackup("tweak-a");
        Assert.Equal(first, latest!.Value.Id);
        _db.MarkTweakBackupReverted(first);
        Assert.Null(_db.GetLatestActiveTweakBackup("tweak-a"));
        Assert.Null(_db.GetLatestActiveTweakBackup("other"));
    }

    [Fact]
    public void StartupBackups_AreSeparatePerItem()
    {
        var a = _db.AddStartupBackup("item-a", "{\"a\":1}");
        var b = _db.AddStartupBackup("item-b", "{\"b\":1}");
        Assert.Equal(a, _db.GetLatestActiveStartupBackup("item-a")!.Value.Id);
        Assert.Equal(b, _db.GetLatestActiveStartupBackup("item-b")!.Value.Id);
        _db.MarkStartupBackupReverted(b);
        Assert.Null(_db.GetLatestActiveStartupBackup("item-b"));
        Assert.NotNull(_db.GetLatestActiveStartupBackup("item-a"));
    }

    [Fact]
    public void DiagnosticReports_RoundTrip()
    {
        var checks = new List<DiagnosticCheck>
        {
            new("system-info", "Informacje o systemie", "desc", "ok", "Wszystko OK", new[] { "Windows 11" }, Array.Empty<string>(), DateTime.Now, false),
            new("sfc", "SFC", "desc", "warning", "Problemy", new[] { "Kod wyjścia: 1" }, new[] { "Uruchom DISM" }, DateTime.Now, true),
        };
        var id = _db.AddDiagnosticReport(83.5, "1 kontrola w normie, 1 ostrzeżenie", checks);
        var reports = _db.GetDiagnosticReports();
        var report = Assert.Single(reports);
        Assert.Equal(id, report.Id);
        Assert.Equal(83.5, report.HealthScore);
        Assert.Equal(2, report.Checks.Count);
        Assert.Equal("warning", report.Checks[1].Status);
        Assert.Equal("Uruchom DISM", report.Checks[1].Recommendations[0]);
    }
}
