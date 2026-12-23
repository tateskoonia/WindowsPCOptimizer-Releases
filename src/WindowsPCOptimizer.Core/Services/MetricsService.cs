using System.Diagnostics;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using WindowsPCOptimizer.Core.Infrastructure;
using WindowsPCOptimizer.Core.Models;

namespace WindowsPCOptimizer.Core.Services;

/// <summary>Collects live, real system telemetry. All counters are derived from OS APIs — no synthetic data.</summary>
public sealed class MetricsService
{
    private readonly object _lock = new();
    private readonly int _coreCount = Math.Max(1, Environment.ProcessorCount);

    private ulong _prevIdle, _prevKernel, _prevUser;
    private bool _hasCpuSample;

    private readonly Dictionary<int, (TimeSpan Cpu, DateTime At)> _processSamples = new();
    private DateTime _processSampleAt = DateTime.MinValue;

    private readonly Dictionary<string, (long Received, long Sent)> _networkSamples = new();
    private DateTime _networkSampleAt = DateTime.MinValue;

    private IReadOnlyList<GpuInfo> _gpuCache = Array.Empty<GpuInfo>();
    private DateTime _gpuCacheAt = DateTime.MinValue;
    private (double Read, double Write) _diskIoCache;
    private DateTime _diskIoCacheAt = DateTime.MinValue;

    private static readonly HashSet<string> CriticalProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "Registry", "Memory Compression", "Secure System", "smss", "csrss", "wininit",
        "services", "lsass", "winlogon", "svchost", "fontdrvhost", "dwm", "MsMpEng", "SecurityHealthService",
        "NisSrv", "WUDFHost", "audiodg", "SystemSettingsBroker", "LockApp", "LogonUI", "spoolsv", "wininit.exe",
    };

    public static bool IsCriticalProcess(string name) => CriticalProcessNames.Contains(name);

    public double SampleCpuPercent()
    {
        if (!NativeMethods.GetSystemTimes(out var idle, out var kernel, out var user)) return 0;
        lock (_lock)
        {
            if (!_hasCpuSample)
            {
                _prevIdle = idle.ToUInt64();
                _prevKernel = kernel.ToUInt64();
                _prevUser = user.ToUInt64();
                _hasCpuSample = true;
                return 0;
            }
            var idleNow = idle.ToUInt64();
            var kernelNow = kernel.ToUInt64();
            var userNow = user.ToUInt64();
            var idleDelta = idleNow - _prevIdle;
            var kernelDelta = kernelNow - _prevKernel;
            var userDelta = userNow - _prevUser;
            _prevIdle = idleNow;
            _prevKernel = kernelNow;
            _prevUser = userNow;
            var total = kernelDelta + userDelta;
            if (total == 0) return 0;
            var busy = total > idleDelta ? total - idleDelta : 0;
            return Math.Clamp(busy * 100.0 / total, 0, 100);
        }
    }

    public MemoryInfo GetMemory()
    {
        if (!NativeMethods.TryGetMemoryStatus(out var status))
            return new MemoryInfo(0, 0, 0, 0, 0, 0, 0);
        var total = status.ullTotalPhys;
        var available = status.ullAvailPhys;
        var used = total >= available ? total - available : 0;
        ulong cached = 0;
        var perf = new PERFORMANCE_INFORMATION { cb = (uint)Marshal.SizeOf<PERFORMANCE_INFORMATION>() };
        if (NativeMethods.GetPerformanceInfo(out perf, perf.cb) && perf.PageSize > 0)
            cached = (ulong)perf.SystemCache * perf.PageSize;
        return new MemoryInfo(
            total, available, used,
            total == 0 ? 0 : Math.Round(used * 100.0 / total, 1),
            status.ullTotalPageFile >= status.ullAvailPageFile ? status.ullTotalPageFile - status.ullAvailPageFile : 0,
            status.ullTotalPageFile,
            cached);
    }

    public IReadOnlyList<DiskInfo> GetDisks()
    {
        var list = new List<DiskInfo>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady) continue;
                if (drive.DriveType != DriveType.Fixed && drive.DriveType != DriveType.Removable) continue;
                if (drive.TotalSize <= 0) continue;
                var total = (ulong)drive.TotalSize;
                var free = (ulong)drive.AvailableFreeSpace;
                var used = total >= free ? total - free : 0;
                list.Add(new DiskInfo(
                    drive.Name.TrimEnd('\\'),
                    string.IsNullOrWhiteSpace(drive.VolumeLabel) ? drive.DriveType.ToString() : drive.VolumeLabel,
                    drive.DriveFormat,
                    drive.DriveType.ToString(),
                    total, free, Math.Round(used * 100.0 / total, 1)));
            }
            catch { /* drives can disappear mid-enumeration */ }
        }
        return list;
    }

    public IReadOnlyList<GpuInfo> GetGpus(bool forceRefresh = false)
    {
        if (!forceRefresh && DateTime.UtcNow - _gpuCacheAt < TimeSpan.FromSeconds(3)) return _gpuCache;

        var staticGpus = WmiHelper.GetMachineInfo().Gpus;
        double? utilization = null;
        ulong? memUsed = null;
        try
        {
            var sum = 0.0;
            var found = false;
            using var searcher = new ManagementObjectSearcher(@"root\cimv2", "SELECT Name, UtilizationPercentage FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine");
            foreach (var mo in searcher.Get())
            {
                var instance = mo["Name"] as string ?? "";
                if (!instance.Contains("engtype_3D", StringComparison.OrdinalIgnoreCase)) continue;
                sum += WmiHelper.ToDouble(mo["UtilizationPercentage"]);
                found = true;
            }
            if (found) utilization = Math.Clamp(sum, 0, 100);
        }
        catch { /* GPU performance counters are not available on every system/driver */ }

        try
        {
            ulong total = 0;
            var found = false;
            using var searcher = new ManagementObjectSearcher(@"root\cimv2", "SELECT Name, DedicatedUsage FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUAdapterMemory");
            foreach (var mo in searcher.Get())
            {
                total += (ulong)Math.Max(0, WmiHelper.ToDouble(mo["DedicatedUsage"]));
                found = true;
            }
            if (found) memUsed = total;
        }
        catch { }

        var list = new List<GpuInfo>();
        if (staticGpus.Count == 0)
        {
            list.Add(new GpuInfo("Brak danych o karcie graficznej", utilization, memUsed, null, null));
        }
        else
        {
            var first = true;
            foreach (var g in staticGpus)
            {
                list.Add(new GpuInfo(g.Name, first ? utilization : null, first ? memUsed : null, null, g.DriverVersion));
                first = false;
            }
        }
        _gpuCache = list;
        _gpuCacheAt = DateTime.UtcNow;
        return list;
    }

    public (double ReadBps, double WriteBps) GetDiskIo(bool forceRefresh = false)
    {
        if (!forceRefresh && DateTime.UtcNow - _diskIoCacheAt < TimeSpan.FromSeconds(2)) return _diskIoCache;
        try
        {
            double read = 0, write = 0;
            using var searcher = new ManagementObjectSearcher(@"root\cimv2", "SELECT Name, DiskReadBytesPersec, DiskWriteBytesPersec FROM Win32_PerfFormattedData_PerfDisk_PhysicalDisk");
            foreach (var mo in searcher.Get())
            {
                var name = mo["Name"] as string ?? "";
                if (name.Equals("_Total", StringComparison.OrdinalIgnoreCase)) continue;
                read += WmiHelper.ToDouble(mo["DiskReadBytesPersec"]);
                write += WmiHelper.ToDouble(mo["DiskWriteBytesPersec"]);
            }
            _diskIoCache = (Math.Max(0, read), Math.Max(0, write));
            _diskIoCacheAt = DateTime.UtcNow;
        }
        catch { _diskIoCache = (0, 0); }
        return _diskIoCache;
    }

    public IReadOnlyList<NetworkAdapterSample> GetNetwork()
    {
        var now = DateTime.UtcNow;
        var list = new List<NetworkAdapterSample>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                IPv4InterfaceStatistics stats;
                try { stats = ni.GetIPv4Statistics(); } catch { continue; }
                var key = ni.Id;
                seen.Add(key);
                var received = stats.BytesReceived;
                var sent = stats.BytesSent;
                double down = 0, up = 0;
                if (_networkSamples.TryGetValue(key, out var prev) && _networkSampleAt != DateTime.MinValue)
                {
                    var seconds = Math.Max(0.001, (now - _networkSampleAt).TotalSeconds);
                    down = Math.Max(0, (received - prev.Received) / seconds);
                    up = Math.Max(0, (sent - prev.Sent) / seconds);
                }
                _networkSamples[key] = (received, sent);
                list.Add(new NetworkAdapterSample(ni.Name, ni.Description, down, up, received, sent));
            }
        }
        catch { /* network enumeration failure should not break the snapshot */ }

        foreach (var stale in _networkSamples.Keys.Where(k => !seen.Contains(k)).ToList()) _networkSamples.Remove(stale);
        _networkSampleAt = now;
        return list;
    }

    public IReadOnlyList<ProcessSample> GetProcesses()
    {
        var now = DateTime.UtcNow;
        var elapsed = _processSampleAt == DateTime.MinValue ? 0 : Math.Max(0.05, (now - _processSampleAt).TotalSeconds);
        var result = new List<ProcessSample>();
        var alive = new HashSet<int>();
        Process[] processes;
        try { processes = Process.GetProcesses(); } catch { return result; }

        foreach (var p in processes)
        {
            try
            {
                var id = p.Id;
                alive.Add(id);
                var name = p.ProcessName;
                TimeSpan cpu = TimeSpan.Zero;
                try { cpu = p.TotalProcessorTime; } catch { }

                double cpuPercent = 0;
                if (elapsed > 0 && _processSamples.TryGetValue(id, out var prev))
                    cpuPercent = Math.Clamp((cpu - prev.Cpu).TotalSeconds / (elapsed * _coreCount) * 100.0, 0, 100);

                _processSamples[id] = (cpu, now);

                string? path = null;
                try { path = p.MainModule?.FileName; } catch { }
                string? company = null;
                if (!string.IsNullOrWhiteSpace(path))
                {
                    try
                    {
                        var info = FileVersionInfo.GetVersionInfo(path);
                        company = info.CompanyName;
                    }
                    catch { }
                }

                DateTime? start = null;
                try { start = p.StartTime; } catch { }
                string priority = "Normalny";
                try { priority = TranslatePriority(p.PriorityClass); } catch { }

                double workingSet = 0, privateMem = 0;
                try { workingSet = p.WorkingSet64 / 1048576.0; } catch { }
                try { privateMem = p.PrivateMemorySize64 / 1048576.0; } catch { }
                int threads = 0;
                try { threads = p.Threads.Count; } catch { }

                var critical = IsCriticalProcess(name);
                var canTerminate = !critical && id != Environment.ProcessId && id > 4;

                result.Add(new ProcessSample(
                    id, name, path, company, Math.Round(cpuPercent, 1), Math.Round(workingSet, 1), Math.Round(privateMem, 1),
                    start, priority, threads, critical, canTerminate));
            }
            catch { /* process exited or access denied */ }
            finally { p.Dispose(); }
        }

        if (elapsed > 0) _processSampleAt = now;
        else _processSampleAt = now;

        foreach (var dead in _processSamples.Keys.Where(k => !alive.Contains(k)).ToList()) _processSamples.Remove(dead);
        return result;
    }

    private static string TranslatePriority(ProcessPriorityClass pc) => pc switch
    {
        ProcessPriorityClass.Idle => "Niski (Idle)",
        ProcessPriorityClass.BelowNormal => "Poniżej normalnego",
        ProcessPriorityClass.Normal => "Normalny",
        ProcessPriorityClass.AboveNormal => "Powyżej normalnego",
        ProcessPriorityClass.High => "Wysoki",
        ProcessPriorityClass.RealTime => "Czas rzeczywisty",
        _ => pc.ToString(),
    };

    public MonitorSnapshot GetSnapshot()
    {
        var cpu = SampleCpuPercent();
        var memory = GetMemory();
        var disks = GetDisks();
        var gpus = GetGpus();
        var diskIo = GetDiskIo();
        var adapters = GetNetwork();
        var processes = GetProcesses();
        var top = processes
            .OrderByDescending(p => p.CpuPercent)
            .ThenByDescending(p => p.WorkingSetMb)
            .Take(12)
            .ToList();

        return new MonitorSnapshot(
            DateTime.Now, Math.Round(cpu, 1), Array.Empty<double>(), memory, gpus, disks,
            Math.Round(diskIo.ReadBps), Math.Round(diskIo.WriteBps),
            adapters, adapters.Sum(a => a.DownloadBps), adapters.Sum(a => a.UploadBps),
            top, processes.Count);
    }
}
