using System.Management;
using WindowsPCOptimizer.Core.Infrastructure;
using WindowsPCOptimizer.Core.Models;

namespace WindowsPCOptimizer.Core.Services;

public sealed class SystemInfoService
{
    private readonly MetricsService _metrics;
    private readonly StartupService _startup;
    private readonly Func<CleanerScanResult?> _cachedCleanerScan;
    private readonly Action? _triggerCleanerScan;

    /// <param name="cachedCleanerScan">Returns a recent cached cleaner scan or null — must never block the dashboard.</param>
    /// <param name="triggerCleanerScan">Starts a background scan when no cached result is available.</param>
    public SystemInfoService(MetricsService metrics, StartupService startup, Func<CleanerScanResult?> cachedCleanerScan, Action? triggerCleanerScan = null)
    {
        _metrics = metrics;
        _startup = startup;
        _cachedCleanerScan = cachedCleanerScan;
        _triggerCleanerScan = triggerCleanerScan;
    }

    public IReadOnlyList<TemperatureInfo> GetTemperatures(out string status)
    {
        var list = new List<TemperatureInfo>();
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\WMI", "SELECT InstanceName, CurrentTemperature FROM MSAcpi_ThermalZoneTemperature");
            foreach (var mo in searcher.Get())
            {
                var raw = WmiHelper.ToDouble(mo["CurrentTemperature"]);
                if (raw <= 0) continue;
                var celsius = (raw / 10.0) - 273.15;
                if (celsius is < -20 or > 150) continue;
                list.Add(new TemperatureInfo((mo["InstanceName"] as string) ?? "Strefa termiczna ACPI", Math.Round(celsius, 1)));
            }
        }
        catch { /* firmware without ACPI thermal zone or access denied */ }

        if (list.Count == 0)
        {
            status = NativeMethods.IsElevated()
                ? "Płyta główna nie udostępnia czujników temperatury przez ACPI (typowe dla wielu komputerów)."
                : "Czujniki temperatury ACPI są niedostępne bez uprawnień administratora lub nie są obsługiwane przez firmware.";
        }
        else
        {
            status = "Odczyt z czujników ACPI. Wartości mogą być orientacyjne — zależą od implementacji BIOS płyty głównej.";
        }
        return list;
    }

    public SystemOverview GetOverview()
    {
        var machine = WmiHelper.GetMachineInfo();
        var snapshot = _metrics.GetSnapshot();
        var temperatures = GetTemperatures(out var tempStatus);
        var uptime = Environment.TickCount64 / 1000;
        var bootTime = DateTime.Now.AddSeconds(-uptime);

        CleanerScanResult? scan = null;
        try
        {
            scan = _cachedCleanerScan();
            if (scan is null) _triggerCleanerScan?.Invoke();
        }
        catch { }
        var reclaimable = scan?.TotalReclaimableBytes ?? 0;

        int startupEnabled = 0;
        try { startupEnabled = _startup.GetItems().Count(s => s.Enabled); } catch { }

        var memory = snapshot.Memory;
        var worstDisk = snapshot.Disks.Where(d => d.TotalBytes > 0).OrderByDescending(d => d.UsedPercent).FirstOrDefault();
        var hotTemp = temperatures.OrderByDescending(t => t.Celsius).FirstOrDefault();

        var score = 100.0;
        if (memory.UsedPercent >= 90) score -= 22; else if (memory.UsedPercent >= 80) score -= 12; else if (memory.UsedPercent >= 70) score -= 4;
        if (snapshot.CpuPercent >= 90) score -= 12; else if (snapshot.CpuPercent >= 75) score -= 6;
        if (worstDisk is not null)
        {
            if (worstDisk.UsedPercent >= 95) score -= 15;
            else if (worstDisk.UsedPercent >= 90) score -= 10;
            else if (worstDisk.UsedPercent >= 80) score -= 4;
        }
        if (reclaimable >= 10L * 1024 * 1024 * 1024) score -= 10;
        else if (reclaimable >= 3L * 1024 * 1024 * 1024) score -= 6;
        else if (reclaimable >= 500L * 1024 * 1024) score -= 2;
        if (startupEnabled > 15) score -= 8; else if (startupEnabled > 8) score -= 4;
        if (hotTemp is not null) { if (hotTemp.Celsius >= 90) score -= 12; else if (hotTemp.Celsius >= 80) score -= 6; }
        score = Math.Clamp(Math.Round(score), 0, 100);

        var label = score >= 85 ? "Doskonała" : score >= 70 ? "Dobra" : score >= 50 ? "Wymaga uwagi" : "Krytyczna";
        var summary = score >= 85
            ? "System działa sprawnie. Utrzymuj regularne czyszczenie i aktualizacje."
            : score >= 70
                ? "System działa poprawnie, ale znaleziono obszary do optymalizacji."
                : score >= 50
                    ? "Wykryto kilka czynników obciążających system. Zalecamy przejrzenie rekomendacji."
                    : "System jest mocno obciążony lub brakuje mu zasobów. Wykonaj zalecane działania.";

        var recommendations = new List<QuickAction>();
        var biggestTemp = scan?.Categories.FirstOrDefault(c => c.Id == "user-temp" || c.Id == "windows-temp" || c.Id == "browser-cache");
        if (reclaimable >= 100L * 1024 * 1024)
        {
            recommendations.Add(new QuickAction(
                "clean-temp",
                "Oczyść pliki tymczasowe",
                $"Do odzyskania jest około {CleanerService.FormatBytes(reclaimable)} w plikach tymczasowych, cache i Koszu." +
                (biggestTemp is not null ? $" Największa kategoria: {biggestTemp.Name} ({CleanerService.FormatBytes(biggestTemp.TotalBytes)})." : ""),
                reclaimable >= 5L * 1024 * 1024 * 1024 ? "high" : "medium",
                "navigate", "cleaner", "cleaner"));
        }
        if (memory.UsedPercent >= 80)
        {
            var topMem = snapshot.TopProcesses.OrderByDescending(p => p.WorkingSetMb).FirstOrDefault(p => !p.IsCritical && p.CanTerminate);
            recommendations.Add(new QuickAction(
                "free-memory",
                "Zwolnij pamięć RAM",
                $"Wykorzystano {memory.UsedPercent:0.#}% pamięci RAM." + (topMem is not null ? $" Największy program: „{topMem.Name}” ({topMem.WorkingSetMb:0} MB)." : ""),
                memory.UsedPercent >= 90 ? "high" : "medium", "navigate", "performance", "performance"));
        }
        if (startupEnabled > 8)
        {
            recommendations.Add(new QuickAction(
                "review-startup", "Przejrzyj programy startowe",
                $"{startupEnabled} programów uruchamia się z systemem. Wyłącz te, których nie potrzebujesz.",
                startupEnabled > 15 ? "high" : "medium", "navigate", "startup", "startup"));
        }
        if (worstDisk is not null && worstDisk.UsedPercent >= 85)
        {
            recommendations.Add(new QuickAction(
                "disk-space", $"Zwolnij miejsce na dysku {worstDisk.Mount}",
                $"Dysk {worstDisk.Mount} jest zapełniony w {worstDisk.UsedPercent:0.#}%. Wolne miejsce: {CleanerService.FormatBytes((long)worstDisk.FreeBytes)}.",
                worstDisk.UsedPercent >= 93 ? "high" : "medium", "navigate", "cleaner", "cleaner"));
        }
        if (snapshot.CpuPercent >= 80)
        {
            var topCpu = snapshot.TopProcesses.FirstOrDefault();
            recommendations.Add(new QuickAction(
                "cpu-load", "Sprawdź obciążenie procesora",
                $"CPU jest obciążony w {snapshot.CpuPercent:0.#}%." + (topCpu is not null ? $" Najaktywniejszy proces: „{topCpu.Name}” ({topCpu.CpuPercent:0.#}%)." : ""),
                "medium", "navigate", "monitor", "monitor"));
        }
        if (recommendations.Count == 0)
        {
            recommendations.Add(new QuickAction(
                "all-clean", "Brak pilnych optymalizacji",
                "Nie znaleziono dużych ilości plików tymczasowych ani przeciążonych zasobów. Możesz uruchomić pełne skanowanie w module Cleaner.",
                "low", "navigate", "cleaner", "cleaner"));
        }

        var cpuStatic = machine.Cpu;
        var cpu = new CpuInfo(cpuStatic.Name, cpuStatic.LogicalCores, cpuStatic.PhysicalCores, cpuStatic.MaxClockMhz, snapshot.CpuPercent);

        return new SystemOverview(
            score, label, summary, cpu, memory, snapshot.Gpus, snapshot.Disks, temperatures, tempStatus,
            uptime, bootTime, recommendations, machine.MachineName, machine.OsName, machine.OsVersion,
            NativeMethods.IsElevated(), DateTime.Now);
    }
}
