using System.IO.Enumeration;
using System.Runtime.InteropServices;
using WindowsPCOptimizer.Core.Data;
using WindowsPCOptimizer.Core.Infrastructure;
using WindowsPCOptimizer.Core.Models;

namespace WindowsPCOptimizer.Core.Services;

/// <summary>
/// Scans and removes only whitelisted, regenerable data (temp files, browser caches, recycle bin, update cache).
/// Every deletion is validated against the category's whitelisted roots before it happens.
/// </summary>
public sealed class CleanerService
{
    /// <summary>All file-system locations the cleaner is allowed to touch. Overridable so tests can use sandbox folders.</summary>
    public sealed record CleanerLocations(
        string UserTemp, string WindowsTemp, string[] BrowserCacheDirs, string[] ShaderCacheDirs,
        string[] CrashDumpDirs, string ThumbnailDir, string UpdateCacheDir, bool IncludeRecycleBin)
    {
        public static CleanerLocations Default()
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return new CleanerLocations(
                Path.GetTempPath(),
                Path.Combine(AppPaths.WindowsDir, "Temp"),
                DiscoverBrowserCacheDirs(local, roaming),
                new[]
                {
                    Path.Combine(local, "D3DSCache"),
                    Path.Combine(local, "NVIDIA", "DXCache"),
                    Path.Combine(local, "NVIDIA", "GLCache"),
                    Path.Combine(local, "AMD", "DxCache"),
                    Path.Combine(local, "AMD", "GLCache"),
                    Path.Combine(local, "Intel", "ShaderCache"),
                },
                new[] { Path.Combine(local, "CrashDumps") },
                Path.Combine(local, "Microsoft", "Windows", "Explorer"),
                Path.Combine(AppPaths.WindowsDir, "SoftwareDistribution", "Download"),
                true);
        }
    }

    private readonly AppDatabase _db;
    private readonly Func<AppSettings> _settings;
    private readonly CleanerLocations _locations;
    private readonly int _previewItemLimit = 250;
    private static readonly EnumerationOptions RecursiveFiles = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
        ReturnSpecialDirectories = false,
    };

    private enum CategoryKind { Directory, FileMask, RecycleBin }

    private sealed record CategoryDefinition(
        string Id, string Name, string Description, string SafetyNote, bool RequiresAdmin, bool SelectedByDefault,
        CategoryKind Kind, string[] Roots, string? FileMask = null, bool IncludeWindowsTemp = false);

    public CleanerService(AppDatabase db, Func<AppSettings> settings, CleanerLocations? locations = null)
    {
        _db = db;
        _settings = settings;
        _locations = locations ?? CleanerLocations.Default();
    }

    private IReadOnlyList<CategoryDefinition> BuildCategories()
    {
        var userTemp = PathSafety.Normalize(_locations.UserTemp);
        var winTemp = _locations.WindowsTemp;
        var explorer = _locations.ThumbnailDir;
        var softwareDist = _locations.UpdateCacheDir;

        var categories = new List<CategoryDefinition>
        {
            new("user-temp", "Pliki tymczasowe użytkownika", "Pliki z folderu tymczasowego Twojego konta (%TEMP%).",
                "Usuwane są wyłącznie pliki z Twojego folderu tymczasowego. Otwarte pliki są pomijane.", false, true,
                CategoryKind.Directory, new[] { userTemp }),
            new("windows-temp", "Pliki tymczasowe systemu", "Pliki z folderu C:\\Windows\\Temp.",
                "Folder systemowy Temp zawiera tylko dane tymczasowe. Część plików może wymagać uprawnień administratora.", false, true,
                CategoryKind.Directory, new[] { winTemp }, IncludeWindowsTemp: true),
            new("browser-cache", "Cache przeglądarek", "Pamięć podręczna Edge, Chrome, Firefox, Opera i Brave.",
                "Usuwane są tylko foldery cache. Historia, hasła i ulubione pozostają nietknięte. Zamknij przeglądarki, aby zwolnić wszystkie pliki.", false, true,
                CategoryKind.Directory, _locations.BrowserCacheDirs),
            new("shader-cache", "Cache shaderów DirectX / GPU", "Cache kompilacji shaderów DirectX, NVIDIA i AMD.",
                "Cache zostanie odtworzony automatycznie przy następnym uruchomieniu gier. Chwilowo mogą wydłużyć się pierwsze klatki.", false, true,
                CategoryKind.Directory, _locations.ShaderCacheDirs),
            new("crash-dumps", "Zrzuty awarii (CrashDumps)", "Pliki zrzutów po awariach aplikacji.",
                "Zrzuty awarii nie są potrzebne do działania systemu. Jeśli diagnozujesz awarię, zachowaj je.", false, true,
                CategoryKind.Directory, _locations.CrashDumpDirs),
            new("thumbnail-cache", "Cache miniatur i ikon", "Baza miniatur Eksploratora (thumbcache_*.db).",
                "System odtworzy miniatury automatycznie. Pliki aktualnie używane przez Eksplorator zostaną pominięte.", false, false,
                CategoryKind.FileMask, new[] { explorer }, "thumbcache_*.db"),
            new("update-cache", "Pozostałości aktualizacji Windows", "Pobrane pliki z C:\\Windows\\SoftwareDistribution\\Download.",
                "Usuwane są tylko pobrane pliki aktualizacji. Nie wyłącza to Windows Update. Jeśli aktualizacja jest w toku, poczekaj na jej zakończenie.", true, false,
                CategoryKind.Directory, new[] { softwareDist }),
            new("recycle-bin", "Kosz", "Opróżnienie Kosza systemowego.",
                "Operacja trwale usuwa wszystkie elementy z Kosza. Nie można jej cofnąć.", false, false,
                CategoryKind.RecycleBin, Array.Empty<string>()),
        };

        if (!_locations.IncludeRecycleBin)
            categories.RemoveAll(c => c.Id == "recycle-bin");
        var settings = _settings();
        if (!settings.IncludeWindowsTempInCleanup)
            categories.RemoveAll(c => c.Id == "windows-temp");
        return categories;
    }

    public static string[] DiscoverBrowserCacheDirs(string local, string roaming)
    {
        var result = new List<string>();
        void AddProfileCaches(string userDataRoot)
        {
            try
            {
                if (!Directory.Exists(userDataRoot)) return;
                foreach (var profile in Directory.EnumerateDirectories(userDataRoot))
                {
                    var name = Path.GetFileName(profile);
                    if (name.Equals("System Profile", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Guest Profile", StringComparison.OrdinalIgnoreCase)) continue;
                    foreach (var sub in new[] { "Cache", "Code Cache", "GPUCache", "Service Worker" })
                    {
                        var cache = Path.Combine(profile, sub);
                        if (Directory.Exists(cache)) result.Add(cache);
                    }
                }
            }
            catch { /* inaccessible browser profile folders are skipped */ }
        }

        AddProfileCaches(Path.Combine(local, "Microsoft", "Edge", "User Data"));
        AddProfileCaches(Path.Combine(local, "Google", "Chrome", "User Data"));
        AddProfileCaches(Path.Combine(local, "BraveSoftware", "Brave-Browser", "User Data"));
        AddProfileCaches(Path.Combine(local, "Vivaldi", "User Data"));
        AddProfileCaches(Path.Combine(local, "Chromium", "User Data"));
        AddProfileCaches(Path.Combine(roaming, "Opera Software", "Opera Stable"));
        AddProfileCaches(Path.Combine(roaming, "Opera Software", "Opera GX Stable"));

        try
        {
            var mozilla = Path.Combine(local, "Mozilla", "Firefox", "Profiles");
            if (Directory.Exists(mozilla))
            {
                foreach (var profile in Directory.EnumerateDirectories(mozilla))
                {
                    var cache2 = Path.Combine(profile, "cache2");
                    if (Directory.Exists(cache2)) result.Add(cache2);
                }
            }
        }
        catch { }

        return result.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private readonly object _scanLock = new();
    private CleanerScanResult? _cachedScan;
    private DateTime _cachedScanAt = DateTime.MinValue;

    private int _backgroundScanRunning;

    /// <summary>Non-blocking lookup of a recent scan; returns null when no fresh result is cached.</summary>
    public CleanerScanResult? GetCachedScan(TimeSpan maxAge)
    {
        if (!Monitor.TryEnter(_scanLock)) return null;
        try
        {
            return _cachedScan is not null && DateTime.UtcNow - _cachedScanAt < maxAge ? _cachedScan : null;
        }
        finally { Monitor.Exit(_scanLock); }
    }

    /// <summary>Starts at most one background scan. Never blocks the caller.</summary>
    public void ScanInBackground()
    {
        if (Interlocked.CompareExchange(ref _backgroundScanRunning, 1, 0) != 0) return;
        _ = Task.Run(() =>
        {
            try { Scan(); }
            catch (Exception ex) { _db.AddLog("Warning", "Cleaner", $"Skanowanie w tle nie powiodło się: {ex.Message}"); }
            finally { Interlocked.Exchange(ref _backgroundScanRunning, 0); }
        });
    }

    /// <summary>Returns a cached scan result for up to 60 seconds so dashboard refreshes stay fast.</summary>
    public CleanerScanResult Scan(bool forceRefresh = false)
    {
        lock (_scanLock)
        {
            if (!forceRefresh && _cachedScan is not null && DateTime.UtcNow - _cachedScanAt < TimeSpan.FromSeconds(60))
                return _cachedScan;
            var scan = ScanCore();
            _cachedScan = scan;
            _cachedScanAt = DateTime.UtcNow;
            return scan;
        }
    }

    private CleanerScanResult ScanCore()
    {
        var settings = _settings();
        var now = DateTime.Now;
        var cutoff = now.AddHours(-Math.Max(0, settings.CleanupMinAgeHours));
        var result = new List<CleanupCategory>();

        foreach (var def in BuildCategories())
        {
            if (def.Kind == CategoryKind.RecycleBin)
            {
                result.Add(ScanRecycleBin(def));
                continue;
            }

            var existingRoots = def.Roots.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (existingRoots.Count == 0)
            {
                result.Add(new CleanupCategory(def.Id, def.Name, def.Description, def.SafetyNote, 0, 0, def.RequiresAdmin,
                    def.SelectedByDefault, false, "Nie znaleziono folderów tej kategorii na tym komputerze.", Array.Empty<CleanupItem>()));
                continue;
            }

            long totalBytes = 0;
            int count = 0;
            var largest = new List<CleanupItem>();
            try
            {
                foreach (var root in existingRoots)
                {
                    IEnumerable<string> files;
                    if (def.Kind == CategoryKind.FileMask)
                    {
                        files = Directory.EnumerateFiles(root, def.FileMask ?? "*", SearchOption.TopDirectoryOnly);
                    }
                    else
                    {
                        files = Directory.EnumerateFiles(root, "*", RecursiveFiles);
                    }
                    foreach (var file in files)
                    {
                        if (!PathSafety.IsSafeToDelete(root, file)) continue;
                        FileInfo fi;
                        try { fi = new FileInfo(file); } catch { continue; }
                        if (!fi.Exists) continue;
                        if (def.Kind == CategoryKind.Directory && fi.LastWriteTime > cutoff) continue;
                        totalBytes += fi.Length;
                        count++;
                        if (largest.Count < _previewItemLimit * 2)
                            largest.Add(new CleanupItem(fi.FullName, fi.Length, fi.LastWriteTime, false, null));
                    }
                }
            }
            catch (Exception ex)
            {
                _db.AddLog("Warning", "Cleaner", $"Skanowanie kategorii {def.Id} przerwane: {ex.Message}");
            }

            var hasAdmin = NativeMethods.IsElevated();
            var canDelete = count > 0 && (!def.RequiresAdmin || hasAdmin);
            var reason = def.RequiresAdmin && !hasAdmin
                ? "Ta kategoria wymaga uprawnień administratora. Uruchom program jako administrator, aby usunąć te pliki."
                : count == 0 ? "Brak plików do usunięcia." : null;

            var items = largest.OrderByDescending(i => i.SizeBytes).Take(_previewItemLimit).ToList();
            result.Add(new CleanupCategory(def.Id, def.Name, def.Description, def.SafetyNote, totalBytes, count,
                def.RequiresAdmin, def.SelectedByDefault, canDelete, reason, items));
        }

        return new CleanerScanResult(DateTime.Now, result.Sum(c => c.TotalBytes), result);
    }

    private CleanupCategory ScanRecycleBin(CategoryDefinition def)
    {
        var info = new SHQUERYRBINFO { cbSize = (uint)Marshal.SizeOf<SHQUERYRBINFO>() };
        try
        {
            var hr = NativeMethods.SHQueryRecycleBin(null, ref info);
            if (hr != 0) throw new COMException("SHQueryRecycleBin failed", hr);
            var count = (int)Math.Min(int.MaxValue, info.i64NumItems);
            var items = new List<CleanupItem>();
            if (info.i64NumItems > 0)
            {
                items.Add(new CleanupItem("Kosz systemowy (wszystkie dyski)", info.i64Size, null, false,
                    $"{info.i64NumItems} elementów w Koszu"));
            }
            return new CleanupCategory(def.Id, def.Name, def.Description, def.SafetyNote, info.i64Size, count,
                false, def.SelectedByDefault, info.i64NumItems > 0,
                info.i64NumItems > 0 ? null : "Kosz jest pusty.", items);
        }
        catch (Exception ex)
        {
            return new CleanupCategory(def.Id, def.Name, def.Description, def.SafetyNote, 0, 0, false,
                def.SelectedByDefault, false, $"Nie udało się odczytać Kosza: {ex.Message}", Array.Empty<CleanupItem>());
        }
    }

    public CleanResult Clean(CleanRequest request, bool confirmed)
    {
        if (!confirmed)
            return new CleanResult(false, 0, 0, Array.Empty<CleanCategoryResult>(), "Operacja wymaga potwierdzenia użytkownika.");
        if (request.CategoryIds.Count == 0)
            return new CleanResult(false, 0, 0, Array.Empty<CleanCategoryResult>(), "Nie wybrano żadnej kategorii.");

        var settings = _settings();
        var cutoff = DateTime.Now.AddHours(-Math.Max(0, settings.CleanupMinAgeHours));
        var defs = BuildCategories().ToDictionary(c => c.Id, StringComparer.OrdinalIgnoreCase);
        var results = new List<CleanCategoryResult>();

        foreach (var categoryId in request.CategoryIds.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!defs.TryGetValue(categoryId, out var def))
            {
                results.Add(new CleanCategoryResult(categoryId, categoryId, 0, 0, 0, new[] { "Nieznana kategoria." }));
                continue;
            }
            results.Add(def.Kind == CategoryKind.RecycleBin ? EmptyRecycleBin(def) : CleanDirectoryCategory(def, cutoff));
        }

        var totalBytes = results.Sum(r => r.BytesFreed);
        var totalFiles = results.Sum(r => r.FilesDeleted);
        var ok = results.All(r => r.Errors.Count == 0) || totalFiles > 0;
        var message = totalBytes == 0 && totalFiles == 0
            ? "Nie usunięto żadnych plików (mogą być w użyciu lub wymagać uprawnień administratora)."
            : $"Usunięto {totalFiles} plików i zwolniono {FormatBytes(totalBytes)}.";

        _db.AddHistory("cleaner", "Czyszczenie plików", string.Join(", ", results.Select(r => r.Name)),
            $"{message} Szczegóły: {string.Join("; ", results.Select(r => $"{r.Name}: {FormatBytes(r.BytesFreed)} ({r.FilesDeleted} plików, pominięto {r.Skipped})"))}",
            totalFiles > 0 ? "success" : "warning");
        _db.AddLog(totalFiles > 0 ? "Info" : "Warning", "Cleaner", message);

        if (totalBytes > 0)
        {
            var updated = _settings();
            _db.SaveSettings(updated with { LastCleanupAt = DateTime.Now });
        }

        lock (_scanLock) { _cachedScan = null; _cachedScanAt = DateTime.MinValue; }
        return new CleanResult(totalFiles > 0, totalBytes, totalFiles, results, message);
    }

    private CleanCategoryResult CleanDirectoryCategory(CategoryDefinition def, DateTime cutoff)
    {
        long freed = 0;
        int deleted = 0, skipped = 0;
        var errors = new List<string>();

        if (def.RequiresAdmin && !NativeMethods.IsElevated())
        {
            return new CleanCategoryResult(def.Id, def.Name, 0, 0, 0,
                new[] { "Wymagane uprawnienia administratora." });
        }

        foreach (var root in def.Roots.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var emptyDirs = new List<string>();
            IEnumerable<string> files;
            try
            {
                files = def.Kind == CategoryKind.FileMask
                    ? Directory.EnumerateFiles(root, def.FileMask ?? "*", SearchOption.TopDirectoryOnly)
                    : Directory.EnumerateFiles(root, "*", RecursiveFiles);
            }
            catch (Exception ex)
            {
                errors.Add($"{root}: {ex.Message}");
                continue;
            }

            foreach (var file in files)
            {
                try
                {
                    if (!PathSafety.IsSafeToDelete(root, file)) { skipped++; continue; }
                    var fi = new FileInfo(file);
                    if (!fi.Exists) continue;
                    if (def.Kind == CategoryKind.Directory && fi.LastWriteTime > cutoff) { skipped++; continue; }
                    var length = fi.Length;
                    File.SetAttributes(file, FileAttributes.Normal);
                    File.Delete(file);
                    freed += length;
                    deleted++;
                }
                catch (UnauthorizedAccessException)
                {
                    skipped++;
                }
                catch (IOException)
                {
                    skipped++;
                }
                catch (Exception ex)
                {
                    skipped++;
                    if (errors.Count < 10) errors.Add($"{Path.GetFileName(file)}: {ex.Message}");
                }
            }

            if (def.Kind == CategoryKind.Directory)
            {
                try { emptyDirs.AddRange(Directory.EnumerateDirectories(root, "*", RecursiveFiles)); }
                catch { }
                // deepest directories first, never the whitelisted root itself
                foreach (var dir in emptyDirs.OrderByDescending(d => d.Length))
                {
                    try
                    {
                        if (!PathSafety.IsSafeToDelete(root, dir)) continue;
                        if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir, false);
                    }
                    catch { /* a directory that became non-empty or locked is left alone */ }
                }
            }
        }

        return new CleanCategoryResult(def.Id, def.Name, freed, deleted, skipped, errors);
    }

    private CleanCategoryResult EmptyRecycleBin(CategoryDefinition def)
    {
        var info = new SHQUERYRBINFO { cbSize = (uint)Marshal.SizeOf<SHQUERYRBINFO>() };
        long sizeBefore = 0;
        try
        {
            if (NativeMethods.SHQueryRecycleBin(null, ref info) == 0) sizeBefore = info.i64Size;
            var hr = NativeMethods.SHEmptyRecycleBin(IntPtr.Zero, null,
                NativeMethods.SHERB_NOCONFIRMATION | NativeMethods.SHERB_NOPROGRESSUI | NativeMethods.SHERB_NOSOUND);
            if (hr < 0) throw new COMException("SHEmptyRecycleBin failed", hr);
            return new CleanCategoryResult(def.Id, def.Name, sizeBefore, (int)Math.Min(int.MaxValue, info.i64NumItems), 0, Array.Empty<string>());
        }
        catch (Exception ex)
        {
            return new CleanCategoryResult(def.Id, def.Name, 0, 0, 0, new[] { $"Nie udało się opróżnić Kosza: {ex.Message}" });
        }
    }

    public DiskUsageResult GetDiskUsage(string root)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(root)) return new DiskUsageResult(root, 0, 0, 0, Array.Empty<DiskUsageEntry>(), "Nie podano dysku.");
            // Only allow scanning drive roots such as "C:\" to avoid arbitrary path walking from the API.
            var normalized = Path.GetFullPath(root);
            if (normalized.Length > 3 || !char.IsLetter(normalized[0]) || normalized[1] != ':')
                return new DiskUsageResult(root, 0, 0, 0, Array.Empty<DiskUsageEntry>(), "Dozwolone są wyłącznie litery dysków (np. C:\\).");

            var di = new DriveInfo(normalized);
            if (!di.IsReady) return new DiskUsageResult(root, 0, 0, 0, Array.Empty<DiskUsageEntry>(), "Dysk nie jest gotowy.");
            var topDirs = new List<string>();
            foreach (var dir in Directory.EnumerateDirectories(normalized))
            {
                var name = Path.GetFileName(dir);
                if (name.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("$Recycle.Bin", StringComparison.OrdinalIgnoreCase)) continue;
                topDirs.Add(dir);
            }
            // Scan top-level folders concurrently — each uses native recursive enumeration.
            var sizes = new long[topDirs.Count];
            Parallel.For(0, topDirs.Count, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i => { sizes[i] = DirectorySize(topDirs[i]); });
            var entries = new List<DiskUsageEntry>();
            for (var i = 0; i < topDirs.Count; i++)
                entries.Add(new DiskUsageEntry(Path.GetFileName(topDirs[i]), topDirs[i], sizes[i], true));
            foreach (var file in Directory.EnumerateFiles(normalized))
            {
                try { entries.Add(new DiskUsageEntry(Path.GetFileName(file), file, new FileInfo(file).Length, false)); } catch { }
            }
            var total = di.TotalSize;
            var free = di.AvailableFreeSpace;
            return new DiskUsageResult(normalized, total, free, total - free,
                entries.OrderByDescending(e => e.SizeBytes).Take(40).ToList(), null);
        }
        catch (Exception ex)
        {
            return new DiskUsageResult(root, 0, 0, 0, Array.Empty<DiskUsageEntry>(), ex.Message);
        }
    }

    private static long DirectorySize(string dir)
    {
        long size = 0;
        try
        {
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint,
                ReturnSpecialDirectories = false,
            };
            // FileSystemEnumerable reads file length directly from the directory entry — no extra stat call per file.
            var files = new FileSystemEnumerable<long>(dir, (ref FileSystemEntry entry) => entry.Length, options);
            foreach (var length in files) size += length;
        }
        catch { /* inaccessible directories are skipped */ }
        return size;
    }

    public static string FormatBytes(long bytes)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double value = Math.Max(0, bytes);
        int unit = 0;
        while (value >= 1024 && unit < units.Length - 1) { value /= 1024; unit++; }
        return $"{value:0.##} {units[unit]}";
    }
}
