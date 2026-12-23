using System.Reflection;
using System.Text.Json;
using WindowsPCOptimizer.Core.Data;
using WindowsPCOptimizer.Core.Infrastructure;
using WindowsPCOptimizer.Core.Models;

namespace WindowsPCOptimizer.Core.Services;

public sealed class SettingsService
{
    private readonly AppDatabase _db;
    private readonly AppPaths _paths;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    public SettingsService(AppDatabase db, AppPaths paths)
    {
        _db = db;
        _paths = paths;
    }

    public AppSettings Get() => _db.GetSettings();

    public AppSettings Update(AppSettings settings)
    {
        // Telemetry is always disabled; the application never sends usage data anywhere.
        var sanitized = settings with { Theme = settings.Theme == "light" ? "light" : "dark", TelemetryEnabled = false };
        _db.SaveSettings(sanitized);
        _db.AddLog("Info", "Settings", "Zapisano ustawienia aplikacji.");
        return _db.GetSettings();
    }

    public SettingsBackupInfo CreateBackup()
    {
        var now = DateTime.Now;
        var fileName = $"settings-{now:yyyyMMdd-HHmmss}.json";
        var path = Path.Combine(_paths.BackupDir, fileName);
        var payload = new BackupPayload(now, GetCurrentVersion(), _db.GetSettings());
        File.WriteAllText(path, JsonSerializer.Serialize(payload, JsonOptions));
        _db.AddHistory("settings", "Utworzono kopię ustawień", fileName, "Kopia ustawień aplikacji zapisana na dysku.", "success");
        _db.AddLog("Info", "Settings", $"Utworzono kopię ustawień: {fileName}");
        return new SettingsBackupInfo(fileName, path, new FileInfo(path).Length, now);
    }

    public IReadOnlyList<SettingsBackupInfo> ListBackups()
    {
        try
        {
            return Directory.EnumerateFiles(_paths.BackupDir, "settings-*.json")
                .Select(f => new FileInfo(f))
                .OrderByDescending(f => f.CreationTimeUtc)
                .Select(f => new SettingsBackupInfo(f.Name, f.FullName, f.Length, f.LastWriteTime))
                .ToList();
        }
        catch { return Array.Empty<SettingsBackupInfo>(); }
    }

    public ApiMessage RestoreBackup(string fileName, bool confirmed)
    {
        if (!confirmed) return new ApiMessage(false, "Przywracanie ustawień wymaga potwierdzenia.");
        if (string.IsNullOrWhiteSpace(fileName) || !fileName.Equals(Path.GetFileName(fileName), StringComparison.Ordinal))
            return new ApiMessage(false, "Nieprawidłowa nazwa pliku kopii.");
        var path = Path.Combine(_paths.BackupDir, fileName);
        if (!File.Exists(path)) return new ApiMessage(false, "Nie znaleziono pliku kopii ustawień.");
        try
        {
            var payload = JsonSerializer.Deserialize<BackupPayload>(File.ReadAllText(path));
            if (payload?.Settings is null) return new ApiMessage(false, "Plik kopii jest uszkodzony lub ma nieobsługiwany format.");
            _db.SaveSettings(payload.Settings with { TelemetryEnabled = false });
            _db.AddHistory("settings", "Przywrócono ustawienia z kopii", fileName, $"Kopia z {payload.CreatedAt:yyyy-MM-dd HH:mm}.", "success");
            _db.AddLog("Info", "Settings", $"Przywrócono ustawienia z kopii: {fileName}");
            return new ApiMessage(true, $"Przywrócono ustawienia z kopii {fileName}.");
        }
        catch (Exception ex)
        {
            return new ApiMessage(false, $"Nie udało się przywrócić ustawień: {ex.Message}");
        }
    }

    public static string GetCurrentVersion()
    {
        var v = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0, 0);
        return $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";
    }

    public async Task<UpdateInfo> CheckForUpdatesAsync()
    {
        var settings = Get();
        var current = GetCurrentVersion();
        var now = DateTime.Now;
        if (string.IsNullOrWhiteSpace(settings.UpdateFeedUrl))
        {
            var msg = "Nie skonfigurowano źródła aktualizacji. Program nie łączy się z żadnym serwerem — podaj adres manifestu JSON w ustawieniach, aby sprawdzić aktualizacje.";
            var noFeed = new UpdateInfo(current, settings.LatestKnownVersion, false, msg, null, null, now);
            _db.SaveSettings(settings with { LastUpdateCheckAt = now });
            return noFeed;
        }

        if (!Uri.TryCreate(settings.UpdateFeedUrl.Trim(), UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            var bad = new UpdateInfo(current, null, false, "Adres źródła aktualizacji jest nieprawidłowy (wymagany http/https).", null, null, now);
            _db.SaveSettings(settings with { LastUpdateCheckAt = now });
            return bad;
        }

        try
        {
            using var response = await Http.GetAsync(uri).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            string? latest = root.TryGetProperty("version", out var vEl) ? vEl.GetString() : null;
            var url = root.TryGetProperty("url", out var uEl) ? uEl.GetString() : null;
            var notes = root.TryGetProperty("notes", out var nEl) ? nEl.GetString() : null;
            if (string.IsNullOrWhiteSpace(latest) || !Version.TryParse(latest, out var latestVersion) || !Version.TryParse(current, out var currentVersion))
            {
                var invalid = new UpdateInfo(current, null, false, "Manifest aktualizacji nie zawiera poprawnego pola „version”.", null, null, DateTime.Now);
                _db.SaveSettings(settings with { LastUpdateCheckAt = DateTime.Now });
                return invalid;
            }
            var available = latestVersion > currentVersion;
            var info = new UpdateInfo(current, latest, available,
                available ? $"Dostępna jest nowa wersja {latest} (zainstalowana: {current})." : $"Masz najnowszą wersję ({current}).",
                url, notes, DateTime.Now);
            _db.SaveSettings(settings with { LastUpdateCheckAt = info.CheckedAt, LatestKnownVersion = latest });
            _db.AddLog("Info", "Updates", info.Message);
            return info;
        }
        catch (Exception ex)
        {
            var failed = new UpdateInfo(current, null, false, $"Nie udało się sprawdzić aktualizacji: {ex.Message}", null, null, DateTime.Now);
            _db.SaveSettings(settings with { LastUpdateCheckAt = DateTime.Now });
            _db.AddLog("Warning", "Updates", failed.Message);
            return failed;
        }
    }

    private sealed record BackupPayload(DateTime CreatedAt, string AppVersion, AppSettings Settings);
}

/// <summary>Reverses undoable operations recorded in the history.</summary>
public sealed class UndoService
{
    private readonly AppDatabase _db;
    private readonly TweakService _tweaks;
    private readonly StartupService _startup;

    public UndoService(AppDatabase db, TweakService tweaks, StartupService startup)
    {
        _db = db;
        _tweaks = tweaks;
        _startup = startup;
    }

    public ApiMessage UndoHistoryEntry(long historyId)
    {
        var row = _db.GetHistoryEntryWithPayload(historyId);
        if (row is null) return new ApiMessage(false, "Nie znaleziono wpisu historii.");
        var (entry, payload) = row.Value;
        if (!entry.Undoable) return new ApiMessage(false, "Tej operacji nie można cofnąć z poziomu historii.");
        if (entry.Undone) return new ApiMessage(false, "Ta operacja została już cofnięta.");
        if (string.IsNullOrWhiteSpace(payload)) return new ApiMessage(false, "Brak danych potrzebnych do cofnięcia operacji.");

        try
        {
            using var doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;
            if (entry.Category == "tweaks" && root.TryGetProperty("tweakId", out var tweakEl) && tweakEl.GetString() is { } tweakId)
            {
                var result = _tweaks.Revert(tweakId);
                if (!result.Success) return new ApiMessage(false, result.Message);
                _db.MarkHistoryUndone(historyId);
                return new ApiMessage(true, $"Cofnięto operację: {entry.Target}. {result.Message}");
            }
            if (entry.Category == "startup" && root.TryGetProperty("itemId", out var itemEl) && itemEl.GetString() is { } itemId)
            {
                var previous = root.TryGetProperty("previousEnabled", out var prevEl) && prevEl.GetBoolean();
                var result = _startup.SetEnabled(itemId, previous);
                if (!result.Success) return new ApiMessage(false, result.Message);
                _db.MarkHistoryUndone(historyId);
                return new ApiMessage(true, $"Cofnięto operację: {entry.Target}. {result.Message}");
            }
            return new ApiMessage(false, "Nieobsługiwany typ operacji do cofnięcia.");
        }
        catch (Exception ex)
        {
            return new ApiMessage(false, $"Nie udało się cofnąć operacji: {ex.Message}");
        }
    }
}
