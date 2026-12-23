using System.Text;
using WindowsPCOptimizer.Core.Data;
using WindowsPCOptimizer.Core.Models;
using WindowsPCOptimizer.Core.Services;

namespace WindowsPCOptimizer.Tests;

public class CleanerServiceTests : IDisposable
{
    private readonly string _sandbox;
    private readonly AppDatabase _db;
    private readonly string _userTemp, _winTemp, _browserCache, _shaderCache, _crashDumps, _explorer, _updateCache;
    private readonly CleanerService _service;

    public CleanerServiceTests()
    {
        _sandbox = Path.Combine(Path.GetTempPath(), "pco-cleaner-tests", Guid.NewGuid().ToString("N"));
        _userTemp = Path.Combine(_sandbox, "usertemp");
        _winTemp = Path.Combine(_sandbox, "wintemp");
        _browserCache = Path.Combine(_sandbox, "browser-cache");
        _shaderCache = Path.Combine(_sandbox, "shader-cache");
        _crashDumps = Path.Combine(_sandbox, "crash-dumps");
        _explorer = Path.Combine(_sandbox, "explorer");
        _updateCache = Path.Combine(_sandbox, "update-cache");
        foreach (var d in new[] { _userTemp, _winTemp, _browserCache, _shaderCache, _crashDumps, _explorer, _updateCache }) Directory.CreateDirectory(d);

        _db = new AppDatabase(Path.Combine(_sandbox, "test.db"));
        var locations = new CleanerService.CleanerLocations(
            _userTemp, _winTemp, new[] { _browserCache }, new[] { _shaderCache }, new[] { _crashDumps }, _explorer, _updateCache, false);
        _service = new CleanerService(_db, () => _db.GetSettings(), locations);
    }

    public void Dispose()
    {
        try { Directory.Delete(_sandbox, true); } catch { }
    }

    private static string WriteFile(string path, int bytes, DateTime? modified = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, new string('x', bytes), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        if (modified is not null) File.SetLastWriteTime(path, modified.Value);
        return path;
    }

    private CleanupCategory Category(CleanerScanResult scan, string id) => scan.Categories.Single(c => c.Id == id);

    [Fact]
    public void Scan_RespectsAgeFilterAndWhitelistedRoots()
    {
        _db.SaveSettings(_db.GetSettings() with { CleanupMinAgeHours = 24 });
        var old = DateTime.Now.AddDays(-3);
        WriteFile(Path.Combine(_userTemp, "old.tmp"), 100, old);
        WriteFile(Path.Combine(_userTemp, "fresh.tmp"), 50, DateTime.Now);
        WriteFile(Path.Combine(_browserCache, "cache.bin"), 200, old);
        WriteFile(Path.Combine(_sandbox, "outside.txt"), 999, old);

        var scan = _service.Scan(forceRefresh: true);
        Assert.Equal(100, Category(scan, "user-temp").TotalBytes);
        Assert.Equal(1, Category(scan, "user-temp").ItemCount);
        Assert.Equal(200, Category(scan, "browser-cache").TotalBytes);
        Assert.DoesNotContain(scan.Categories, c => c.Id == "recycle-bin"); // disabled for the sandbox
        Assert.Equal(300, scan.TotalReclaimableBytes);
    }

    [Fact]
    public void Scan_ThumbnailCategoryOnlyMatchesThumbcacheFiles_AndIgnoresAge()
    {
        var recent = DateTime.Now;
        WriteFile(Path.Combine(_explorer, "thumbcache_96.db"), 300, recent);
        WriteFile(Path.Combine(_explorer, "thumbcache_256.db"), 150, recent);
        WriteFile(Path.Combine(_explorer, "important.txt"), 5000, recent);

        var scan = _service.Scan(forceRefresh: true);
        var thumbs = Category(scan, "thumbnail-cache");
        Assert.Equal(450, thumbs.TotalBytes);
        Assert.Equal(2, thumbs.ItemCount);
        Assert.All(thumbs.Items, i => Assert.EndsWith(".db", i.Path));
    }

    [Fact]
    public void Scan_HidesWindowsTempWhenDisabledInSettings()
    {
        WriteFile(Path.Combine(_winTemp, "win.tmp"), 333, DateTime.Now.AddDays(-5));
        Assert.Contains(_service.Scan(forceRefresh: true).Categories, c => c.Id == "windows-temp" && c.TotalBytes == 333);

        _db.SaveSettings(_db.GetSettings() with { IncludeWindowsTempInCleanup = false });
        Assert.DoesNotContain(_service.Scan(forceRefresh: true).Categories, c => c.Id == "windows-temp");
    }

    [Fact]
    public void Clean_WithoutConfirmation_DeletesNothing()
    {
        WriteFile(Path.Combine(_userTemp, "old.tmp"), 100, DateTime.Now.AddDays(-3));
        var result = _service.Clean(new CleanRequest(new[] { "user-temp" }, Confirmed: false), confirmed: false);
        Assert.False(result.Success);
        Assert.Equal(0, result.TotalFilesDeleted);
        Assert.True(File.Exists(Path.Combine(_userTemp, "old.tmp")));
    }

    [Fact]
    public void Clean_DeletesOnlySelectedCategoriesAndKeepsFreshFilesAndSiblings()
    {
        _db.SaveSettings(_db.GetSettings() with { CleanupMinAgeHours = 24 });
        var old = DateTime.Now.AddDays(-3);
        var oldTemp = WriteFile(Path.Combine(_userTemp, "old.tmp"), 100, old);
        var freshTemp = WriteFile(Path.Combine(_userTemp, "fresh.tmp"), 50, DateTime.Now);
        var nested = WriteFile(Path.Combine(_userTemp, "nested", "deeper", "old2.tmp"), 10, old);
        var browser = WriteFile(Path.Combine(_browserCache, "cache.bin"), 200, old);
        var thumb = WriteFile(Path.Combine(_explorer, "thumbcache_96.db"), 300, DateTime.Now);
        var explorerOther = WriteFile(Path.Combine(_explorer, "keep.txt"), 400, DateTime.Now);

        var result = _service.Clean(new CleanRequest(new[] { "user-temp", "thumbnail-cache" }, Confirmed: true), confirmed: true);

        Assert.True(result.Success);
        Assert.Equal(3, result.TotalFilesDeleted); // old.tmp + nested\old2.tmp + thumbcache_96.db
        Assert.Equal(410, result.TotalBytesFreed);
        Assert.False(File.Exists(oldTemp));
        Assert.False(File.Exists(nested));
        Assert.False(File.Exists(thumb));
        Assert.True(File.Exists(freshTemp));
        Assert.True(File.Exists(browser));
        Assert.True(File.Exists(explorerOther));
        Assert.False(Directory.Exists(Path.Combine(_userTemp, "nested"))); // empty subdirectories are tidied up
        Assert.True(Directory.Exists(_userTemp));                             // whitelisted root itself is never removed

        // Operation is recorded in history and logs.
        Assert.Contains(_db.GetHistory(), h => h.Category == "cleaner");
        Assert.Contains(_db.GetLogs(), l => l.Source == "Cleaner");
        Assert.NotNull(_db.GetSettings().LastCleanupAt);
    }

    [Fact]
    public void Clean_ReportsUnknownCategoryWithoutTouchingOthers()
    {
        WriteFile(Path.Combine(_userTemp, "old.tmp"), 100, DateTime.Now.AddDays(-3));
        var result = _service.Clean(new CleanRequest(new[] { "does-not-exist", "user-temp" }, Confirmed: true), confirmed: true);
        Assert.Equal(2, result.Categories.Count);
        Assert.Contains(result.Categories, c => c.CategoryId == "does-not-exist" && c.Errors.Count > 0);
        Assert.Equal(1, result.TotalFilesDeleted);
    }

    [Fact]
    public void Clean_EmptySelection_DoesNothing()
    {
        var result = _service.Clean(new CleanRequest(Array.Empty<string>(), Confirmed: true), confirmed: true);
        Assert.False(result.Success);
        Assert.Equal(0, result.TotalFilesDeleted);
    }

    [Fact]
    public void Scan_CacheIsReusedUntilInvalidated()
    {
        WriteFile(Path.Combine(_userTemp, "a.tmp"), 10, DateTime.Now.AddDays(-2));
        var first = _service.Scan(forceRefresh: true);
        Assert.Equal(10, first.TotalReclaimableBytes);

        WriteFile(Path.Combine(_userTemp, "b.tmp"), 20, DateTime.Now.AddDays(-2));
        var cached = _service.Scan();
        Assert.Equal(10, cached.TotalReclaimableBytes); // still cached

        var refreshed = _service.Scan(forceRefresh: true);
        Assert.Equal(30, refreshed.TotalReclaimableBytes);
        Assert.NotNull(_service.GetCachedScan(TimeSpan.FromMinutes(1)));
    }

    [Fact]
    public void DiskUsage_RejectsPathsThatAreNotDriveRoots()
    {
        Assert.NotNull(_service.GetDiskUsage("").Error);
        Assert.NotNull(_service.GetDiskUsage(@"C:\Windows\System32").Error);
        Assert.NotNull(_service.GetDiskUsage("relative\\path").Error);
        Assert.NotNull(_service.GetDiskUsage("not-a-drive").Error);
    }

    [Fact]
    public void DiskUsage_ScansDriveRoot()
    {
        var result = _service.GetDiskUsage(Path.GetPathRoot(_sandbox)!);
        Assert.Null(result.Error);
        Assert.True(result.TotalBytes > 0);
        Assert.Equal(3, result.Root.Length);
        Assert.True(result.UsedBytes >= 0);
    }

    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(1023, "1023 B")]
    [InlineData(1024, "1 KB")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(1048576, "1 MB")]
    [InlineData(1073741824, "1 GB")]
    [InlineData(1099511627776, "1 TB")]
    public void FormatBytes_FormatsHumanReadable(long bytes, string expected)
    {
        Assert.Equal(expected, CleanerService.FormatBytes(bytes));
    }
}
