using Microsoft.Win32;
using WindowsPCOptimizer.Core.Infrastructure;
using WindowsPCOptimizer.Core.Models;
using WindowsPCOptimizer.Core.Services;

namespace WindowsPCOptimizer.Tests;

public class RegistryHelperTests : IDisposable
{
    private readonly string _keyPath = @"Software\WindowsPCOptimizerTests\" + Guid.NewGuid().ToString("N");

    public void Dispose()
    {
        try { Registry.CurrentUser.DeleteSubKeyTree(_keyPath, throwOnMissingSubKey: false); } catch { }
    }

    [Fact]
    public void Read_ReturnsExistedFalseForMissingKeyOrValue()
    {
        var missingKey = RegistryHelper.Read(RegistryRoot.CurrentUser, _keyPath, "Value");
        Assert.NotNull(missingKey);
        Assert.False(missingKey!.Existed);
        Assert.Null(missingKey.Kind);

        RegistryHelper.Write(RegistryRoot.CurrentUser, _keyPath, "Other", RegistryValueKind.DWord, 5);
        var missingValue = RegistryHelper.Read(RegistryRoot.CurrentUser, _keyPath, "Value");
        Assert.False(missingValue!.Existed);
    }

    [Fact]
    public void ReadWriteRestore_StringDwordAndBinary()
    {
        RegistryHelper.Write(RegistryRoot.CurrentUser, _keyPath, "Str", RegistryValueKind.String, "original");
        RegistryHelper.Write(RegistryRoot.CurrentUser, _keyPath, "Num", RegistryValueKind.DWord, 42);
        var binary = new byte[] { 1, 2, 3, 4 };
        RegistryHelper.Write(RegistryRoot.CurrentUser, _keyPath, "Bin", RegistryValueKind.Binary, binary);

        var strSnap = RegistryHelper.Read(RegistryRoot.CurrentUser, _keyPath, "Str")!;
        var numSnap = RegistryHelper.Read(RegistryRoot.CurrentUser, _keyPath, "Num")!;
        var binSnap = RegistryHelper.Read(RegistryRoot.CurrentUser, _keyPath, "Bin")!;
        Assert.True(strSnap.Existed);
        Assert.Equal(RegistryValueKind.String, strSnap.Kind);
        Assert.Equal("HKEY_CURRENT_USER\\" + _keyPath, strSnap.KeyPath);

        // Change values, then restore the snapshots.
        RegistryHelper.Write(RegistryRoot.CurrentUser, _keyPath, "Str", RegistryValueKind.String, "changed");
        RegistryHelper.Write(RegistryRoot.CurrentUser, _keyPath, "Num", RegistryValueKind.DWord, 7);
        RegistryHelper.Write(RegistryRoot.CurrentUser, _keyPath, "Bin", RegistryValueKind.Binary, new byte[] { 9 });
        RegistryHelper.Write(RegistryRoot.CurrentUser, _keyPath, "NewValue", RegistryValueKind.DWord, 1);

        RegistryHelper.Restore(strSnap);
        RegistryHelper.Restore(numSnap);
        RegistryHelper.Restore(binSnap);

        using var key = RegistryHelper.OpenSubKey(RegistryRoot.CurrentUser, _keyPath);
        Assert.NotNull(key);
        Assert.Equal("original", key!.GetValue("Str"));
        Assert.Equal(42, key.GetValue("Num"));
        Assert.Equal(binary, key.GetValue("Bin"));
        Assert.Equal(1, key.GetValue("NewValue")); // untouched value stays
    }

    [Fact]
    public void Restore_DeletesValueThatDidNotExistBefore()
    {
        RegistryHelper.Write(RegistryRoot.CurrentUser, _keyPath, "Temp", RegistryValueKind.DWord, 1);
        var snapshot = new RegistryValueSnapshot(@"HKEY_CURRENT_USER\" + _keyPath, "Temp", null, null, false);
        RegistryHelper.Restore(snapshot);
        using var key = RegistryHelper.OpenSubKey(RegistryRoot.CurrentUser, _keyPath);
        Assert.Null(key!.GetValue("Temp"));
    }
}

public class MetricsServiceTests
{
    [Fact]
    public void Snapshot_ReturnsRealSystemDataWithinValidRanges()
    {
        var metrics = new MetricsService();
        metrics.SampleCpuPercent(); // prime counters
        Thread.Sleep(120);
        var snapshot = metrics.GetSnapshot();

        Assert.InRange(snapshot.CpuPercent, 0, 100);
        Assert.True(snapshot.Memory.TotalBytes > 0);
        Assert.InRange(snapshot.Memory.UsedPercent, 0, 100);
        Assert.Equal(snapshot.Memory.TotalBytes - snapshot.Memory.AvailableBytes, snapshot.Memory.UsedBytes);
        Assert.NotEmpty(snapshot.Disks);
        Assert.Contains(snapshot.Disks, d => d.Mount.Equals(Path.GetPathRoot(Environment.SystemDirectory)!.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
        Assert.True(snapshot.ProcessCount > 0);
        Assert.NotEmpty(snapshot.TopProcesses);
        Assert.True(snapshot.TopProcesses.Count <= 12);
        Assert.NotNull(snapshot.Gpus);
        Assert.NotNull(snapshot.NetworkAdapters);
        Assert.True(snapshot.NetworkDownloadBps >= 0);
        Assert.True(snapshot.DiskReadBps >= 0);
    }

    [Fact]
    public void GetProcesses_ContainsCurrentProcessAndNeverMarksItTerminable()
    {
        var metrics = new MetricsService();
        var processes = metrics.GetProcesses();
        var self = processes.FirstOrDefault(p => p.Id == Environment.ProcessId);
        Assert.NotNull(self);
        Assert.False(self!.CanTerminate);
        Assert.Contains(processes, p => p.Name.Equals("System", StringComparison.OrdinalIgnoreCase) && p.IsCritical && !p.CanTerminate);
        Assert.All(processes, p => Assert.True(p.WorkingSetMb >= 0));
    }

    [Theory]
    [InlineData("svchost", true)]
    [InlineData("lsass.exe", false)]
    [InlineData("System", true)]
    [InlineData("notepad", false)]
    public void IsCriticalProcess_FlagsSystemProcesses(string name, bool expected)
    {
        Assert.Equal(expected, MetricsService.IsCriticalProcess(name));
    }

    [Fact]
    public void WmiHelper_ReadsMachineInfo()
    {
        var info = WmiHelper.GetMachineInfo();
        Assert.False(string.IsNullOrWhiteSpace(info.OsName));
        Assert.Contains("Windows", info.OsName, StringComparison.OrdinalIgnoreCase);
        Assert.False(string.IsNullOrWhiteSpace(info.MachineName));
        Assert.False(string.IsNullOrWhiteSpace(info.Cpu.Name));
        Assert.True(info.Cpu.LogicalCores >= 1);
        Assert.True(info.Cpu.PhysicalCores >= 1);
        Assert.True(info.Cpu.PhysicalCores <= info.Cpu.LogicalCores);
    }
}
