using WindowsPCOptimizer.Core.Infrastructure;

namespace WindowsPCOptimizer.Tests;

public class PathSafetyTests
{
    private static readonly string TempRoot = Path.Combine(Path.GetTempPath(), "pco-safety-tests");

    [Fact]
    public void IsWithin_AcceptsChildrenAndRejectsSiblings()
    {
        var root = Path.Combine(TempRoot, "root");
        Assert.True(PathSafety.IsWithin(root, Path.Combine(root, "a", "b.txt")));
        Assert.True(PathSafety.IsWithin(root, root));
        Assert.False(PathSafety.IsWithin(root, Path.Combine(TempRoot, "root2", "b.txt")));
        Assert.False(PathSafety.IsWithin(root, TempRoot));
    }

    [Fact]
    public void IsSafeToDelete_RejectsRootItselfAndTraversal()
    {
        var root = Path.Combine(TempRoot, "root");
        Assert.False(PathSafety.IsSafeToDelete(root, root));
        Assert.True(PathSafety.IsSafeToDelete(root, Path.Combine(root, "sub", "file.tmp")));
        Assert.False(PathSafety.IsSafeToDelete(root, Path.Combine(root, "..", "root2", "file.tmp")));
        Assert.False(PathSafety.IsSafeToDelete(root, Path.Combine(root, "..", "..", "..", "Windows", "System32", "kernel32.dll")));
    }

    [Fact]
    public void IsSafeToDelete_RejectsCriticalSystemSubtree()
    {
        var system32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var kernel = Path.Combine(system32, "kernel32.dll");
        // Even if a category root were the whole Windows folder, System32 files must never be deletable.
        Assert.False(PathSafety.IsSafeToDelete(AppPaths.WindowsDir, kernel));
        Assert.False(PathSafety.IsSafeToDelete(string.Empty, kernel));
    }

    [Fact]
    public void IsSafeToDelete_AllowsWhitelistedTempSubfolderOfWindows()
    {
        var winTemp = Path.Combine(AppPaths.WindowsDir, "Temp");
        var candidate = Path.Combine(winTemp, "some-file.tmp");
        Assert.True(PathSafety.IsSafeToDelete(winTemp, candidate));
        Assert.False(PathSafety.IsSafeToDelete(winTemp, Path.Combine(winTemp, "..", "System32", "cmd.exe")));
    }

    [Fact]
    public void IsSafeToDelete_ReturnsFalseForInvalidPaths()
    {
        Assert.False(PathSafety.IsSafeToDelete("C:\\temp", "invalid\0path"));
    }

    [Fact]
    public void IsWithin_IsCaseInsensitiveOnWindows()
    {
        var root = Path.Combine(TempRoot, "RootCase");
        Assert.True(PathSafety.IsWithin(root, Path.Combine(root.ToUpperInvariant(), "x.txt")));
    }
}
