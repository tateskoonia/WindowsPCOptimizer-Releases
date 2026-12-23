using System.Diagnostics;
using WindowsPCOptimizer.Core.Data;
using WindowsPCOptimizer.Core.Models;

namespace WindowsPCOptimizer.Core.Services;

public sealed class PerformanceService
{
    private readonly MetricsService _metrics;
    private readonly StartupService _startup;
    private readonly AppDatabase _db;

    public PerformanceService(MetricsService metrics, StartupService startup, AppDatabase db)
    {
        _metrics = metrics;
        _startup = startup;
        _db = db;
    }

    public PerformanceAnalysis Analyze()
    {
        var cpu = _metrics.SampleCpuPercent();
        var memory = _metrics.GetMemory();
        var processes = _metrics.GetProcesses();
        var disks = _metrics.GetDisks();
        var startupEnabled = _startup.GetItems().Count(s => s.Enabled);

        var topCpu = processes.OrderByDescending(p => p.CpuPercent).ThenByDescending(p => p.WorkingSetMb).Take(8).ToList();
        var topMemory = processes.OrderByDescending(p => p.WorkingSetMb).Take(8).ToList();
        var recommendations = new List<Recommendation>();

        // Heavy processes — only non-critical ones get an actionable recommendation.
        foreach (var p in processes.Where(p => !p.IsCritical && p.CanTerminate)
                     .Where(p => p.CpuPercent >= 15 || p.WorkingSetMb >= 1024)
                     .OrderByDescending(p => p.CpuPercent + p.WorkingSetMb / 100.0)
                     .Take(5))
        {
            var heavyCpu = p.CpuPercent >= 15;
            var heavyMem = p.WorkingSetMb >= 1024;
            var severity = p.CpuPercent >= 40 || p.WorkingSetMb >= 3072 ? "high" : "medium";
            var desc = heavyCpu && heavyMem
                ? $"Proces „{p.Name}” (PID {p.Id}) zużywa obecnie {p.CpuPercent:0.#}% CPU oraz {p.WorkingSetMb:0} MB pamięci RAM."
                : heavyCpu
                    ? $"Proces „{p.Name}” (PID {p.Id}) zużywa obecnie {p.CpuPercent:0.#}% CPU."
                    : $"Proces „{p.Name}” (PID {p.Id}) zajmuje {p.WorkingSetMb:0} MB pamięci RAM.";
            recommendations.Add(new Recommendation(
                $"proc-{p.Id}",
                heavyCpu ? "Proces mocno obciąża procesor" : "Proces zajmuje dużo pamięci",
                desc + " Jeśli nie jest teraz potrzebny, możesz go bezpiecznie zakończyć. Niezapisane dane w programie zostaną utracone.",
                severity, "Procesy", "end-process", p.Id.ToString(),
                heavyCpu ? $"Do {p.CpuPercent:0.#}% CPU" : $"Do {p.WorkingSetMb:0} MB RAM"));
        }

        if (memory.UsedPercent >= 80)
        {
            var biggest = topMemory.FirstOrDefault(p => !p.IsCritical && p.CanTerminate);
            recommendations.Add(new Recommendation(
                "memory-pressure",
                memory.UsedPercent >= 90 ? "Bardzo wysokie użycie pamięci RAM" : "Wysokie użycie pamięci RAM",
                $"Wykorzystano {memory.UsedPercent:0.#}% pamięci fizycznej ({CleanerService.FormatBytes((long)memory.UsedBytes)} z {CleanerService.FormatBytes((long)memory.TotalBytes)})." +
                (biggest is not null ? $" Największy program użytkownika to „{biggest.Name}” ({biggest.WorkingSetMb:0} MB)." : "") +
                " Zamknij nieużywane programy lub karty przeglądarki.",
                memory.UsedPercent >= 90 ? "high" : "medium", "Pamięć", biggest is not null ? "end-process" : "navigate",
                biggest?.Id.ToString(), "Więcej wolnej pamięci RAM"));
        }

        if (memory.CommitLimitBytes > 0)
        {
            var commitPercent = memory.CommitTotalBytes * 100.0 / memory.CommitLimitBytes;
            if (commitPercent >= 85)
            {
                recommendations.Add(new Recommendation(
                    "commit-pressure", "Pamięć wirtualna (plik stronicowania) jest mocno obciążona",
                    $"Zobowiązania pamięci wynoszą {CleanerService.FormatBytes((long)memory.CommitTotalBytes)} z limitu {CleanerService.FormatBytes((long)memory.CommitLimitBytes)} ({commitPercent:0.#}%). " +
                    "Zamknij nieużywane programy. Jeśli problem powraca, rozważ zwiększenie pliku stronicowania w ustawieniach systemu.",
                    commitPercent >= 95 ? "high" : "medium", "Pamięć", "navigate", "monitor", "Stabilniejsza praca przy dużej liczbie aplikacji"));
            }
        }

        if (startupEnabled > 10)
        {
            recommendations.Add(new Recommendation(
                "startup-load", "Duża liczba programów w autostarcie",
                $"{startupEnabled} programów uruchamia się razem z systemem. Każdy z nich wydłuża start i zużywa zasoby w tle. Przejrzyj listę i wyłącz programy, których nie potrzebujesz od razu po starcie.",
                startupEnabled > 18 ? "high" : "medium", "Autostart", "navigate", "startup", "Szybszy start systemu i mniej procesów w tle"));
        }

        foreach (var disk in disks.Where(d => d.UsedPercent >= 85))
        {
            recommendations.Add(new Recommendation(
                $"disk-{disk.Mount}", $"Mało wolnego miejsca na dysku {disk.Mount}",
                $"Dysk {disk.Mount} jest zapełniony w {disk.UsedPercent:0.#}% (wolne: {CleanerService.FormatBytes((long)disk.FreeBytes)}). " +
                "Uruchom oczyszczanie plików tymczasowych i sprawdź analizę zajętości dysku.",
                disk.UsedPercent >= 95 ? "high" : "medium", "Dyski", "navigate", "cleaner", "Więcej wolnego miejsca"));
        }

        if (cpu >= 85)
        {
            var top = topCpu.FirstOrDefault(p => !p.IsCritical);
            recommendations.Add(new Recommendation(
                "cpu-load", "Bardzo wysokie obciążenie CPU",
                $"Procesor jest obciążony w {cpu:0.#}%." + (top is not null ? $" Najbardziej aktywny program to „{top.Name}” ({top.CpuPercent:0.#}% CPU)." : " Sprawdź listę procesów w monitorze systemu."),
                "medium", "Procesor", top is not null ? "navigate" : "none", top is not null ? "monitor" : null, "Mniejsze obciążenie procesora"));
        }

        if (recommendations.Count == 0)
        {
            recommendations.Add(new Recommendation(
                "all-good", "Nie wykryto istotnych problemów wydajnościowych",
                $"CPU {cpu:0.#}%, RAM {memory.UsedPercent:0.#}%, uruchomionych procesów: {processes.Count}. System pracuje stabilnie — nie ma potrzeby wykonywania dodatkowych działań.",
                "low", "Ogólne", "none", null, "Brak"));
        }

        var summary = $"CPU {cpu:0.#}% · RAM {memory.UsedPercent:0.#}% · {processes.Count} procesów · {startupEnabled} programów w autostarcie";
        return new PerformanceAnalysis(
            DateTime.Now, Math.Round(cpu, 1), memory.UsedPercent, memory.CommitTotalBytes, memory.CommitLimitBytes,
            processes.Count, startupEnabled, topCpu, topMemory, recommendations, summary);
    }

    public ProcessActionResult TerminateProcess(int pid, string? expectedName, bool confirmed)
    {
        if (!confirmed) return new ProcessActionResult(false, "Zakończenie procesu wymaga potwierdzenia użytkownika.", pid);
        if (pid <= 4) return new ProcessActionResult(false, "Nie można zakończyć procesu systemowego.", pid);
        if (pid == Environment.ProcessId) return new ProcessActionResult(false, "Nie można zakończyć procesu optymalizatora.", pid);

        Process process;
        try { process = Process.GetProcessById(pid); }
        catch (ArgumentException) { return new ProcessActionResult(false, "Proces już nie istnieje.", pid); }

        using (process)
        {
            string name;
            try { name = process.ProcessName; }
            catch (Exception ex) { return new ProcessActionResult(false, $"Nie można odczytać nazwy procesu: {ex.Message}", pid); }

            if (MetricsService.IsCriticalProcess(name))
            {
                _db.AddLog("Warning", "Performance", $"Zablokowano próbę zakończenia procesu krytycznego: {name} (PID {pid})");
                return new ProcessActionResult(false, $"Proces „{name}” jest krytyczny dla działania systemu i nie może zostać zakończony.", pid);
            }
            if (!string.IsNullOrWhiteSpace(expectedName) && !name.Equals(expectedName, StringComparison.OrdinalIgnoreCase))
                return new ProcessActionResult(false, "Nazwa procesu nie zgadza się z PID — operacja przerwana dla bezpieczeństwa.", pid);

            try
            {
                process.Kill();
                if (!process.WaitForExit(3000))
                    return new ProcessActionResult(false, "Proces nie zakończył się w ciągu 3 sekund.", pid);
                _db.AddHistory("performance", "Zakończono proces", $"{name} (PID {pid})", "Proces zakończony na żądanie użytkownika.", "success");
                _db.AddLog("Info", "Performance", $"Zakończono proces {name} (PID {pid})");
                return new ProcessActionResult(true, $"Zakończono proces „{name}” (PID {pid}).", pid);
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException)
            {
                var msg = ex is System.ComponentModel.Win32Exception { NativeErrorCode: 5 }
                    ? "Odmowa dostępu — proces należy do innego użytkownika lub wymaga uprawnień administratora."
                    : $"Nie udało się zakończyć procesu: {ex.Message}";
                _db.AddLog("Warning", "Performance", $"Nie udało się zakończyć {name} (PID {pid}): {ex.Message}");
                return new ProcessActionResult(false, msg, pid);
            }
        }
    }
}
