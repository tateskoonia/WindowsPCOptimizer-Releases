using System.Management;

namespace WindowsPCOptimizer.Core.Infrastructure;

public record StaticCpuInfo(string Name, int PhysicalCores, int LogicalCores, double MaxClockMhz);
public record StaticGpuInfo(string Name, string? DriverVersion);
public record StaticMachineInfo(string OsName, string OsVersion, string MachineName, string Manufacturer, string Model, StaticCpuInfo Cpu, IReadOnlyList<StaticGpuInfo> Gpus);

public static class WmiHelper
{
    private static readonly object CacheLock = new();
    private static StaticMachineInfo? _machine;

    public static StaticMachineInfo GetMachineInfo()
    {
        lock (CacheLock)
        {
            return _machine ??= LoadMachineInfo();
        }
    }

    private static StaticMachineInfo LoadMachineInfo()
    {
        string osName = "Windows", osVersion = Environment.OSVersion.Version.ToString(), machine = Environment.MachineName, manufacturer = "", model = "";
        string cpuName = "Nieznany procesor", gpuName = "";
        double maxClock = 0;
        int physicalCores = 0, logicalCores = Environment.ProcessorCount;
        var gpus = new List<StaticGpuInfo>();

        try
        {
            using var osSearcher = new ManagementObjectSearcher("SELECT Caption, Version, BuildNumber, CSName FROM Win32_OperatingSystem");
            foreach (var mo in osSearcher.Get())
            {
                osName = (mo["Caption"] as string)?.Trim() ?? osName;
                osVersion = $"{(mo["Version"] as string ?? Environment.OSVersion.Version.ToString())} (build {mo["BuildNumber"]})";
                machine = mo["CSName"] as string ?? machine;
                break;
            }
        }
        catch { /* WMI may be unavailable; fall back to environment values */ }

        try
        {
            using var csSearcher = new ManagementObjectSearcher("SELECT Manufacturer, Model FROM Win32_ComputerSystem");
            foreach (var mo in csSearcher.Get())
            {
                manufacturer = (mo["Manufacturer"] as string)?.Trim() ?? "";
                model = (mo["Model"] as string)?.Trim() ?? "";
                break;
            }
        }
        catch { }

        try
        {
            using var cpuSearcher = new ManagementObjectSearcher("SELECT Name, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed FROM Win32_Processor");
            var first = true;
            foreach (var mo in cpuSearcher.Get())
            {
                if (first)
                {
                    cpuName = (mo["Name"] as string)?.Trim() ?? cpuName;
                    maxClock = ToDouble(mo["MaxClockSpeed"]);
                    physicalCores = (int)ToDouble(mo["NumberOfCores"]);
                    var logical = (int)ToDouble(mo["NumberOfLogicalProcessors"]);
                    if (logical > 0) logicalCores = logical;
                    first = false;
                }
            }
        }
        catch { }
        if (physicalCores <= 0) physicalCores = Math.Max(1, logicalCores / 2);

        try
        {
            using var gpuSearcher = new ManagementObjectSearcher("SELECT Name, DriverVersion, AdapterRAM FROM Win32_VideoController");
            foreach (var mo in gpuSearcher.Get())
            {
                var name = (mo["Name"] as string)?.Trim();
                if (string.IsNullOrWhiteSpace(name)) continue;
                gpus.Add(new StaticGpuInfo(name, mo["DriverVersion"] as string));
            }
        }
        catch { }
        gpuName = gpus.FirstOrDefault()?.Name ?? "";

        return new StaticMachineInfo(
            osName, osVersion, machine, manufacturer, model,
            new StaticCpuInfo(cpuName, physicalCores, logicalCores, maxClock),
            gpus);
    }

    public static double ToDouble(object? value)
    {
        if (value is null) return 0;
        try { return Convert.ToDouble(value); } catch { return 0; }
    }
}
