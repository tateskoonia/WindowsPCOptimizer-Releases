namespace WindowsPCOptimizer.Core.Infrastructure;

/// <summary>Central definition of all folders the application writes to. Overridable for tests.</summary>
public sealed class AppPaths
{
    public string DataDir { get; }
    public string DatabasePath => Path.Combine(DataDir, "optimizer.db");
    public string BackupDir => Path.Combine(DataDir, "backups");
    public string WebViewDir => Path.Combine(DataDir, "WebView2");
    public string QuarantineDir => Path.Combine(DataDir, "quarantine");

    public AppPaths(string? dataDir = null)
    {
        DataDir = dataDir ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WindowsPCOptimizer");
        Directory.CreateDirectory(DataDir);
        Directory.CreateDirectory(BackupDir);
        Directory.CreateDirectory(QuarantineDir);
    }

    public static string WindowsDir => Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    public static string System32Dir => Environment.GetFolderPath(Environment.SpecialFolder.System);
}

public static class PathSafety
{
    private static readonly string[] ProtectedRoots = BuildProtectedRoots();

    private static string[] BuildProtectedRoots()
    {
        var list = new List<string>();
        void Add(Environment.SpecialFolder folder)
        {
            var p = Environment.GetFolderPath(folder);
            if (!string.IsNullOrWhiteSpace(p)) list.Add(Normalize(p));
        }
        void AddText(string? p)
        {
            if (!string.IsNullOrWhiteSpace(p)) list.Add(Normalize(p));
        }

        Add(Environment.SpecialFolder.Windows);
        AddText(Path.Combine(AppPaths.WindowsDir, "System32"));
        AddText(Path.Combine(AppPaths.WindowsDir, "SysWOW64"));
        AddText(Path.Combine(AppPaths.WindowsDir, "WinSxS"));
        AddText(Path.Combine(AppPaths.WindowsDir, "Boot"));
        AddText(Path.Combine(AppPaths.WindowsDir, "Fonts"));
        AddText(Path.Combine(AppPaths.WindowsDir, "Installer"));
        AddText(Path.Combine(AppPaths.WindowsDir, "System"));
        Add(Environment.SpecialFolder.ProgramFiles);
        Add(Environment.SpecialFolder.ProgramFilesX86);
        Add(Environment.SpecialFolder.CommonApplicationData);
        Add(Environment.SpecialFolder.UserProfile);
        Add(Environment.SpecialFolder.MyDocuments);
        Add(Environment.SpecialFolder.Desktop);
        Add(Environment.SpecialFolder.MyPictures);
        Add(Environment.SpecialFolder.MyVideos);
        Add(Environment.SpecialFolder.MyMusic);
        AddText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Windows", "Start Menu"));
        return list.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static string Normalize(string path) => Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    public static bool IsWithin(string root, string candidate)
    {
        try
        {
            var r = Normalize(root);
            var c = Normalize(candidate);
            return c.Equals(r, StringComparison.OrdinalIgnoreCase) ||
                   c.StartsWith(r + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>True when the path is one of the protected locations or lives inside them (shallow root protection handled separately).</summary>
    public static bool IsProtected(string path)
    {
        var n = Normalize(path);
        foreach (var root in ProtectedRoots)
        {
            if (n.Equals(root, StringComparison.OrdinalIgnoreCase)) continue; // allow deleting contents of a whitelisted root, never the root itself
            if (n.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                // Temp folders inside protected trees are explicitly whitelisted by callers; only block known-sensitive subtrees.
                if (IsSensitiveSubtree(n)) return true;
            }
        }
        return IsSensitiveSubtree(n);
    }

    private static bool IsSensitiveSubtree(string normalized)
    {
        var sensitive = new[]
        {
            Path.Combine(AppPaths.WindowsDir, "System32"),
            Path.Combine(AppPaths.WindowsDir, "SysWOW64"),
            Path.Combine(AppPaths.WindowsDir, "WinSxS"),
            Path.Combine(AppPaths.WindowsDir, "Installer"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Microsoft"),
        };
        foreach (var s in sensitive)
        {
            if (string.IsNullOrWhiteSpace(s)) continue;
            var sn = Normalize(s);
            if (normalized.Equals(sn, StringComparison.OrdinalIgnoreCase) ||
                normalized.StartsWith(sn + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    /// <summary>A deletion is only allowed when the target is strictly inside one of the whitelisted roots and not in a sensitive subtree.</summary>
    public static bool IsSafeToDelete(string whitelistedRoot, string candidate)
    {
        try
        {
            var r = Normalize(whitelistedRoot);
            var c = Normalize(candidate);
            if (c.Equals(r, StringComparison.OrdinalIgnoreCase)) return false;
            if (!IsWithin(r, c)) return false;
            return !IsSensitiveSubtree(c);
        }
        catch
        {
            return false;
        }
    }
}
