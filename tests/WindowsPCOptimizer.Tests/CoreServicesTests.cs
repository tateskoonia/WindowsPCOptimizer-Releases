using WindowsPCOptimizer.Core.Data;
using WindowsPCOptimizer.Core.Infrastructure;
using WindowsPCOptimizer.Core.Models;
using WindowsPCOptimizer.Core.Services;

namespace WindowsPCOptimizer.Tests;

public class CoreServicesTests : IDisposable
{
    private readonly string _sandbox;
    private readonly AppDatabase _db;

    public CoreServicesTests()
    {
        _sandbox = Path.Combine(Path.GetTempPath(), "pco-services-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_sandbox);
        _db = new AppDatabase(Path.Combine(_sandbox, "test.db"));
    }

    public void Dispose()
    {
        try { Directory.Delete(_sandbox, true); } catch { }
    }

    // ---------------- TweakService (read-only inspection) ----------------

    [Fact]
    public void Tweaks_CatalogContainsSafeReversibleTweaks()
    {
        var service = new TweakService(_db);
        var tweaks = service.GetTweaks();
        Assert.True(tweaks.Count >= 6);
        Assert.Contains(tweaks, t => t.Id == "power-plan");
        Assert.Contains(tweaks, t => t.Id == "transparency");
        Assert.All(tweaks, t =>
        {
            Assert.False(string.IsNullOrWhiteSpace(t.Name));
            Assert.False(string.IsNullOrWhiteSpace(t.WhatItDoes));
            Assert.Contains(t.State, new[] { "applied", "not-applied" });
            Assert.False(string.IsNullOrWhiteSpace(t.StateDetail));
            if (t.State == "applied") Assert.False(t.CanApply); // already applied → cannot apply again
            Assert.False(t.CanRevert); // no backups exist in a fresh database
            Assert.False(t.RequiresAdmin); // all shipped tweaks are per-user / powercfg
        });
    }

    [Fact]
    public void Tweaks_UnknownIdsAreRejected()
    {
        var service = new TweakService(_db);
        Assert.False(service.Apply("nope").Success);
        Assert.False(service.Revert("nope").Success);
    }

    [Fact]
    public void Tweaks_RevertWithoutBackupFailsGracefully()
    {
        var service = new TweakService(_db);
        var result = service.Revert("transparency");
        Assert.False(result.Success);
        Assert.Contains("kopii", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    // ---------------- StartupService (read-only) ----------------

    [Fact]
    public void Startup_EnumeratesItemsWithStableIdsAndMetadata()
    {
        var service = new StartupService(_db);
        var items = service.GetItems();
        Assert.All(items, i =>
        {
            Assert.False(string.IsNullOrWhiteSpace(i.Id));
            Assert.False(string.IsNullOrWhiteSpace(i.Name));
            Assert.False(string.IsNullOrWhiteSpace(i.Location));
            Assert.Contains(i.Source, new[] { "run", "folder" });
            Assert.False(i.HasBackup);
        });
        Assert.Equal(items.Count, items.Select(i => i.Id).Distinct().Count());

        // Registry Run entries on a normal Windows installation should be discoverable.
        var again = service.GetItems();
        Assert.Equal(items.Select(i => i.Id).OrderBy(x => x), again.Select(i => i.Id).OrderBy(x => x));
    }

    [Fact]
    public void Startup_UnknownItemToggleFailsGracefully()
    {
        var service = new StartupService(_db);
        Assert.False(service.SetEnabled("does-not-exist", enabled: false).Success);
        Assert.False(service.Restore("does-not-exist").Success);
    }

    // ---------------- SettingsService ----------------

    [Fact]
    public void Settings_BackupRestoreRoundTrip()
    {
        var paths = new AppPaths(Path.Combine(_sandbox, "appdata"));
        var service = new SettingsService(_db, paths);
        var original = _db.GetSettings() with { MonitorRefreshIntervalMs = 3000, CleanupMinAgeHours = 24, MinimizeToTray = true };
        service.Update(original);

        var backup = service.CreateBackup();
        Assert.True(File.Exists(backup.FullPath));
        Assert.Contains(service.ListBackups(), b => b.FileName == backup.FileName && b.SizeBytes == backup.SizeBytes);
        Assert.Contains(_db.GetHistory(), h => h.Category == "settings" && h.Action.Contains("Utworzono kopię"));

        service.Update(original with { MonitorRefreshIntervalMs = 750, CleanupMinAgeHours = 0, MinimizeToTray = false });

        Assert.False(service.RestoreBackup(backup.FileName, confirmed: false).Success);
        Assert.False(service.RestoreBackup(@"..\evil.json", confirmed: true).Success);
        Assert.False(service.RestoreBackup("missing.json", confirmed: true).Success);

        var restored = service.RestoreBackup(backup.FileName, confirmed: true);
        Assert.True(restored.Success);
        var settings = _db.GetSettings();
        Assert.Equal(3000, settings.MonitorRefreshIntervalMs);
        Assert.Equal(24, settings.CleanupMinAgeHours);
        Assert.True(settings.MinimizeToTray);
    }

    [Fact]
    public async Task Settings_CheckUpdatesWithoutFeedDoesNotTouchNetwork()
    {
        var service = new SettingsService(_db, new AppPaths(Path.Combine(_sandbox, "appdata2")));
        var info = await service.CheckForUpdatesAsync();
        Assert.False(info.UpdateAvailable);
        Assert.Null(info.LatestVersion);
        Assert.Equal(SettingsService.GetCurrentVersion(), info.CurrentVersion);
        Assert.Contains("Nie skonfigurowano", info.Message);
        Assert.NotNull(_db.GetSettings().LastUpdateCheckAt);
    }

    // ---------------- SystemInfoService / PerformanceService ----------------

    [Fact]
    public void Overview_ComputesHealthFromLiveData()
    {
        var metrics = new MetricsService();
        var db = _db;
        var startup = new StartupService(db);
        var cleaner = new CleanerService(db, () => db.GetSettings());
        metrics.SampleCpuPercent();
        var service = new SystemInfoService(metrics, startup, () => cleaner.GetCachedScan(TimeSpan.FromMinutes(1)), () => cleaner.ScanInBackground());
        var overview = service.GetOverview();

        Assert.InRange(overview.HealthScore, 0, 100);
        Assert.Contains(overview.HealthLabel, new[] { "Doskonała", "Dobra", "Wymaga uwagi", "Krytyczna" });
        Assert.False(string.IsNullOrWhiteSpace(overview.HealthSummary));
        Assert.NotEmpty(overview.Recommendations);
        Assert.Equal(Environment.MachineName, overview.MachineName, ignoreCase: true);
        Assert.True(overview.Cpu.LogicalCores >= 1 && overview.Cpu.PhysicalCores >= 1);
        Assert.True(overview.UptimeSeconds > 0);
        Assert.True(overview.BootTime < DateTime.Now);
        Assert.False(string.IsNullOrWhiteSpace(overview.TemperatureStatus));
    }

    [Fact]
    public void Performance_AnalysisProducesRecommendationsAndBlocksCriticalKills()
    {
        var metrics = new MetricsService();
        var startup = new StartupService(_db);
        var service = new PerformanceService(metrics, startup, _db);
        metrics.SampleCpuPercent();
        metrics.GetProcesses();
        Thread.Sleep(100);
        var analysis = service.Analyze();

        Assert.InRange(analysis.CpuPercent, 0, 100);
        Assert.InRange(analysis.MemoryUsedPercent, 0, 100);
        Assert.True(analysis.ProcessCount > 0);
        Assert.NotEmpty(analysis.Recommendations);
        Assert.NotEmpty(analysis.TopCpuProcesses);
        Assert.NotEmpty(analysis.TopMemoryProcesses);

        // Unconfirmed and invalid termination requests must be rejected without touching any process.
        Assert.False(service.TerminateProcess(4, "System", confirmed: true).Success);
        Assert.False(service.TerminateProcess(Environment.ProcessId, null, confirmed: true).Success);
        Assert.False(service.TerminateProcess(int.MaxValue, null, confirmed: true).Success);
        var self = System.Diagnostics.Process.GetCurrentProcess();
        Assert.False(service.TerminateProcess(self.Id, self.ProcessName, confirmed: false).Success);
        // Real process, wrong expected name → rejected for safety.
        Assert.False(service.TerminateProcess(self.Id, "definitely-not-the-name", confirmed: true).Success);
    }

    [Fact]
    public void Performance_EndingARealHelperProcessWorks()
    {
        var helper = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c ping -n 30 127.0.0.1 > nul")
        {
            CreateNoWindow = true, UseShellExecute = false,
        });
        Assert.NotNull(helper);
        try
        {
            var service = new PerformanceService(new MetricsService(), new StartupService(_db), _db);
            var result = service.TerminateProcess(helper!.Id, "cmd", confirmed: true);
            Assert.True(result.Success, result.Message);
            Assert.True(helper.HasExited);
            Assert.Contains(_db.GetHistory(), h => h.Category == "performance");
        }
        finally
        {
            try { if (!helper!.HasExited) helper.Kill(); } catch { }
            helper!.Dispose();
        }
    }
}
