using System.Collections.Concurrent;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using WindowsPCOptimizer.Core.Data;
using WindowsPCOptimizer.Core.Infrastructure;
using WindowsPCOptimizer.Core.Models;

namespace WindowsPCOptimizer.Core.Services;

/// <summary>
/// Runs real Windows diagnostics. Long-running checks (SFC, DISM, CHKDSK) execute as background jobs
/// and stream progress, so the UI stays responsive. No check modifies the system.
/// </summary>
public sealed class DiagnosticsService
{
    private readonly AppDatabase _db;
    private readonly object _lock = new();
    private readonly ConcurrentDictionary<string, JobState> _jobs = new();
    private readonly Dictionary<string, DiagnosticCheck> _latestResults = new(StringComparer.OrdinalIgnoreCase);

    private sealed class JobState
    {
        public required string Id { get; init; }
        public required string CheckId { get; init; }
        public string Status { get; set; } = "running";
        public int ProgressPercent { get; set; }
        public string? Message { get; set; }
        public DiagnosticCheck? Result { get; set; }
        public DateTime StartedAt { get; init; } = DateTime.Now;
        public DateTime? CompletedAt { get; set; }
        public string? Error { get; set; }
    }

    public static readonly (string Id, string Name, string Description, bool IsLong, bool RequiresAdmin)[] CheckCatalog =
    {
        ("system-info", "Informacje o systemie", "Wersja Windows, sprzęt, BIOS, Secure Boot, czas pracy.", false, false),
        ("security", "Zabezpieczenia systemu", "Status Microsoft Defender, zapory i aktualności ochrony.", false, false),
        ("pending-reboot", "Oczekujące ponowne uruchomienie", "Sprawdza, czy system oczekuje na restart po aktualizacjach.", false, false),
        ("disk-health", "Kondycja dysków (SMART)", "Stan dysków fizycznych, licznik niezawodności i zapełnienie woluminów.", false, false),
        ("network", "Łączność sieciowa", "Aktywne karty sieciowe, adresy IP i test połączenia.", false, false),
        ("event-errors", "Analiza dziennika zdarzeń", "Błędy i zdarzenia krytyczne z 7 dni (System i Aplikacje).", false, false),
        ("sfc", "Kontrola integralności plików (SFC)", "Uruchamia sfc /scannow — skanuje pliki systemowe. Może potrwać kilka minut.", true, true),
        ("dism", "Stan magazynu komponentów (DISM)", "Uruchamia DISM /CheckHealth — szybka kontrola magazynu komponentów.", true, true),
        ("chkdsk", "Skanowanie dysku systemowego (CHKDSK)", "Uruchamia chkdsk /scan w trybie tylko do odczytu. Może potrwać kilkanaście minut.", true, true),
    };

    public DiagnosticsService(AppDatabase db) => _db = db;

    public static bool IsKnownCheck(string id) => CheckCatalog.Any(c => c.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    public DiagnosticJob StartJob(string checkId)
    {
        var entry = CheckCatalog.FirstOrDefault(c => c.Id.Equals(checkId, StringComparison.OrdinalIgnoreCase));
        if (string.IsNullOrEmpty(entry.Id)) throw new ArgumentException("Nieznana diagnostyka.", nameof(checkId));

        var job = new JobState { Id = Guid.NewGuid().ToString("N"), CheckId = entry.Id, Message = "Uruchamianie..." };
        _jobs[job.Id] = job;
        // Keep at most 30 jobs in memory.
        foreach (var old in _jobs.Values.OrderBy(j => j.StartedAt).Take(Math.Max(0, _jobs.Count - 30)).ToList()) _jobs.TryRemove(old.Id, out _);

        _ = Task.Run(async () =>
        {
            try
            {
                var check = await RunCheckAsync(job, entry.Id).ConfigureAwait(false);
                lock (_lock)
                {
                    job.Result = check;
                    job.Status = "completed";
                    job.ProgressPercent = 100;
                    job.Message = check.Summary;
                    job.CompletedAt = DateTime.Now;
                    _latestResults[entry.Id] = check;
                }
                _db.AddLog(check.Status is "warning" or "error" ? "Warning" : "Info", "Diagnostics", $"{entry.Name}: {check.Summary}");
            }
            catch (Exception ex)
            {
                lock (_lock)
                {
                    job.Status = "failed";
                    job.Error = ex.Message;
                    job.Message = $"Błąd diagnostyki: {ex.Message}";
                    job.CompletedAt = DateTime.Now;
                }
                _db.AddLog("Error", "Diagnostics", $"{entry.Name}: {ex.Message}");
            }
        });
        return Snapshot(job);
    }

    public IReadOnlyList<string> StartAllJobs()
    {
        return CheckCatalog.Select(c => StartJob(c.Id).Id).ToList();
    }

    public DiagnosticJob? GetJob(string jobId)
    {
        return _jobs.TryGetValue(jobId, out var job) ? Snapshot(job) : null;
    }

    public IReadOnlyList<DiagnosticJob> GetRecentJobs()
    {
        lock (_lock) { return _jobs.Values.OrderByDescending(j => j.StartedAt).Take(20).Select(Snapshot).ToList(); }
    }

    private static DiagnosticJob Snapshot(JobState j) => new(j.Id, j.CheckId, j.Status, j.ProgressPercent, j.Message, j.Result, j.StartedAt, j.CompletedAt, j.Error);

    private void Report(JobState job, int progress, string? message)
    {
        lock (_lock)
        {
            job.ProgressPercent = Math.Clamp(progress, 0, 100);
            if (message is not null) job.Message = message;
        }
    }

    private async Task<DiagnosticCheck> RunCheckAsync(JobState job, string checkId)
    {
        Report(job, 5, "Zbieranie danych...");
        return checkId switch
        {
            "system-info" => await CheckSystemInfoAsync().ConfigureAwait(false),
            "security" => await CheckSecurityAsync().ConfigureAwait(false),
            "pending-reboot" => CheckPendingReboot(),
            "disk-health" => await CheckDiskHealthAsync().ConfigureAwait(false),
            "network" => await CheckNetworkAsync().ConfigureAwait(false),
            "event-errors" => await CheckEventErrorsAsync().ConfigureAwait(false),
            "sfc" => await RunSystemToolAsync(job, "sfc", "sfc.exe", new[] { "/scannow" }, TimeSpan.FromMinutes(30),
                "Nie znaleziono naruszeń integralności plików systemowych.",
                "Narzędzie SFC zgłosiło problemy z plikami systemowymi. Rozważ uruchomienie DISM /RestoreHealth jako administrator, a następnie ponownie SFC.",
                "Nie udało się uruchomić SFC.").ConfigureAwait(false),
            "dism" => await RunSystemToolAsync(job, "dism", "dism.exe", new[] { "/Online", "/Cleanup-Image", "/CheckHealth" }, TimeSpan.FromMinutes(15),
                "Magazyn komponentów jest zdrowy — nie wykryto uszkodzeń.",
                "DISM zgłosiło możliwe uszkodzenia magazynu komponentów. Uruchom DISM /Online /Cleanup-Image /RestoreHealth jako administrator.",
                "Nie udało się uruchomić DISM.").ConfigureAwait(false),
            "chkdsk" => await RunSystemToolAsync(job, "chkdsk", "chkdsk.exe", new[] { Path.GetPathRoot(AppPaths.WindowsDir) ?? "C:\\", "/scan" }, TimeSpan.FromMinutes(40),
                "Dysk systemowy nie zgłasza błędów (skan online zakończony pomyślnie).",
                "CHKDSK zgłosiło problemy na dysku systemowym. Wykonaj kopię zapasową danych i zaplanuj pełne skanowanie (chkdsk C: /f) po restarcie.",
                "Nie udało się uruchomić CHKDSK.").ConfigureAwait(false),
            _ => throw new ArgumentException("Nieznana diagnostyka."),
        };
    }

    private static DiagnosticCheck Result(string id, string name, string status, string summary, IEnumerable<string>? details = null,
        IEnumerable<string>? recommendations = null, bool requiresAdmin = false)
        => new(id, name, CheckCatalog.FirstOrDefault(c => c.Id == id).Description ?? "", status, summary,
            (details ?? Array.Empty<string>()).Where(d => !string.IsNullOrWhiteSpace(d)).ToList(),
            (recommendations ?? Array.Empty<string>()).Where(r => !string.IsNullOrWhiteSpace(r)).ToList(),
            DateTime.Now, requiresAdmin);

    private static async Task<JsonDocument?> RunPsJsonAsync(string script, TimeSpan timeout)
    {
        var result = await ProcessRunner.RunPowerShellAsync(script, timeout).ConfigureAwait(false);
        var text = result.StdOut.Trim();
        if (string.IsNullOrWhiteSpace(text)) return null;
        try { return JsonDocument.Parse(text); } catch { return null; }
    }

    private static string? JsonString(JsonElement obj, string name)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(name, out var prop)) return null;
        return prop.ValueKind switch
        {
            JsonValueKind.String => prop.GetString(),
            JsonValueKind.Number => prop.GetRawText(),
            JsonValueKind.True => "True",
            JsonValueKind.False => "False",
            _ => null,
        };
    }

    private static bool? JsonBool(JsonElement obj, string name)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(name, out var prop)) return null;
        return prop.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => null };
    }

    private static IEnumerable<JsonElement> AsArray(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Array) return element.EnumerateArray().ToList();
        if (element.ValueKind == JsonValueKind.Object) return new[] { element };
        return Array.Empty<JsonElement>();
    }

    private async Task<DiagnosticCheck> CheckSystemInfoAsync()
    {
        var machine = WmiHelper.GetMachineInfo();
        var uptime = TimeSpan.FromMilliseconds(Environment.TickCount64);
        var details = new List<string>
        {
            $"System: {machine.OsName} {machine.OsVersion}",
            $"Komputer: {machine.Manufacturer} {machine.Model} ({machine.MachineName})",
            $"Procesor: {machine.Cpu.Name} · {Environment.ProcessorCount} wątków logicznych",
            $"Czas pracy: {(int)uptime.TotalDays} dni {uptime.Hours} godz. {uptime.Minutes} min",
            $"Uprawnienia: {(NativeMethods.IsElevated() ? "Administrator" : "Użytkownik standardowy")}",
        };

        string secureBoot = "Nieobsługiwany / nie można odczytać";
        string? bios = null;
        try
        {
            var ps = await RunPsJsonAsync(
                "$b=(Get-CimInstance Win32_BIOS -ErrorAction SilentlyContinue).SMBIOSBIOSVersion; " +
                "$sb=''; try { $sb = if (Confirm-SecureBootUEFI -ErrorAction Stop) { 'Włączony' } else { 'Wyłączony' } } catch { $sb = 'Nieobsługiwany (BIOS Legacy lub brak dostępu)' }; " +
                "[pscustomobject]@{ Bios=$b; SecureBoot=$sb } | ConvertTo-Json -Compress", TimeSpan.FromSeconds(20)).ConfigureAwait(false);
            if (ps is not null)
            {
                bios = JsonString(ps.RootElement, "Bios");
                secureBoot = JsonString(ps.RootElement, "SecureBoot") ?? secureBoot;
            }
        }
        catch { }
        if (!string.IsNullOrWhiteSpace(bios)) details.Add($"BIOS: {bios}");
        details.Add($"Secure Boot: {secureBoot}");

        var warnings = new List<string>();
        var recommendations = new List<string>();
        if (uptime.TotalDays > 14)
        {
            warnings.Add("System nie był uruchamiany od ponad 14 dni.");
            recommendations.Add("Zaplanuj restart, aby dokończyć instalację aktualizacji i wyczyścić pamięć.");
        }
        if (secureBoot.StartsWith("Wyłączony", StringComparison.OrdinalIgnoreCase) || secureBoot.StartsWith("Nieobsługiwany", StringComparison.OrdinalIgnoreCase))
            recommendations.Add("Rozważ włączenie Secure Boot w UEFI (jeśli sprzęt i system na to pozwalają) dla lepszej ochrony przed rootkitami.");

        var status = warnings.Count > 0 ? "warning" : "ok";
        var summary = warnings.Count > 0 ? warnings[0] : $"System {machine.OsName} działa, uptime {uptime.Days} dni.";
        return Result("system-info", "Informacje o systemie", status, summary, details, recommendations);
    }

    private async Task<DiagnosticCheck> CheckSecurityAsync()
    {
        var details = new List<string>();
        var recommendations = new List<string>();
        var warnings = 0;

        JsonDocument? ps = null;
        try
        {
            ps = await RunPsJsonAsync(
                "$d = Get-MpComputerStatus -ErrorAction SilentlyContinue; " +
                "$f = @(Get-NetFirewallProfile -ErrorAction SilentlyContinue | Select-Object Name, Enabled); " +
                "[pscustomobject]@{ Antivirus=$d.AntivirusEnabled; RealTime=$d.RealTimeProtectionEnabled; Antispyware=$d.AntispywareEnabled; " +
                "SignatureAge=$d.AntivirusSignatureAge; SignatureVersion=$d.AntivirusSignatureVersion; Tamper=$d.IsTamperProtected; Firewall=$f } | ConvertTo-Json -Depth 4 -Compress",
                TimeSpan.FromSeconds(25)).ConfigureAwait(false);
        }
        catch { }

        if (ps is null)
        {
            details.Add("Nie udało się odczytać statusu Microsoft Defender (usługa może być zarządzana przez inny program AV).");
            details.Add("Zapora: status nieodczytany.");
            return Result("security", "Zabezpieczenia systemu", "info", "Brak dostępu do szczegółowego statusu zabezpieczeń.", details, recommendations);
        }

        var root = ps.RootElement;
        var av = JsonBool(root, "Antivirus");
        var rt = JsonBool(root, "RealTime");
        var tamper = JsonBool(root, "Tamper");
        var sigAge = JsonString(root, "SignatureAge");
        details.Add($"Microsoft Defender — antywirus: {(av == true ? "włączony" : av == false ? "wyłączony" : "nieznany")}");
        details.Add($"Ochrona w czasie rzeczywistym: {(rt == true ? "włączona" : rt == false ? "wyłączona" : "nieznana")}");
        if (tamper is not null) details.Add($"Ochrona przed manipulacją: {(tamper == true ? "włączona" : "wyłączona")}");
        if (sigAge is not null) details.Add($"Wiek sygnatur wirusów: {sigAge} dni");

        if (av == false || rt == false)
        {
            warnings++;
            recommendations.Add("Microsoft Defender jest częściowo wyłączony. Włącz ochronę w Zabezpieczeniach Windows — optymalizator celowo nie wyłącza zabezpieczeń.");
        }
        if (int.TryParse(sigAge, out var age) && age > 3)
        {
            warnings++;
            recommendations.Add("Sygnatury wirusów są starsze niż 3 dni. Uruchom aktualizację definicji w Zabezpieczeniach Windows.");
        }

        if (root.TryGetProperty("Firewall", out var fw))
        {
            foreach (var profile in AsArray(fw))
            {
                var name = JsonString(profile, "Name") ?? "Profil";
                var enabled = JsonBool(profile, "Enabled");
                details.Add($"Zapora Windows — profil {name}: {(enabled == true ? "włączona" : "wyłączona")}");
                if (enabled == false)
                {
                    warnings++;
                    recommendations.Add($"Zapora Windows dla profilu „{name}” jest wyłączona. Włącz ją w ustawieniach zapory.");
                }
            }
        }

        var status = warnings > 0 ? "warning" : "ok";
        var summary = warnings > 0 ? $"Wykryto {warnings} problemów z zabezpieczeniami." : "Microsoft Defender i zapora Windows są aktywne.";
        return Result("security", "Zabezpieczenia systemu", status, summary, details, recommendations.Distinct());
    }

    private DiagnosticCheck CheckPendingReboot()
    {
        var reasons = new List<string>();
        try
        {
            using (var k = RegistryHelper.OpenSubKey(RegistryRoot.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending"))
                if (k is not null) reasons.Add("Oczekująca aktualizacja komponentów systemu (CBS RebootPending)");
            using (var k = RegistryHelper.OpenSubKey(RegistryRoot.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired"))
                if (k is not null) reasons.Add("Windows Update wymaga ponownego uruchomienia");
            using (var k = RegistryHelper.OpenSubKey(RegistryRoot.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager"))
            {
                var pending = k?.GetValue("PendingFileRenameOperations") as string[];
                if (pending is not null && pending.Any(p => !string.IsNullOrWhiteSpace(p)))
                    reasons.Add("Zaplanowane zmiany nazw plików przy ponownym uruchomieniu (PendingFileRenameOperations)");
            }
        }
        catch (Exception ex)
        {
            return Result("pending-reboot", "Oczekujące ponowne uruchomienie", "info", $"Nie udało się odczytać pełnego stanu: {ex.Message}");
        }

        if (reasons.Count > 0)
            return Result("pending-reboot", "Oczekujące ponowne uruchomienie", "warning",
                "System oczekuje na ponowne uruchomienie, aby dokończyć zmiany.",
                reasons, new[] { "Zapisz pracę i uruchom komputer ponownie, aby dokończyć aktualizacje." });

        return Result("pending-reboot", "Oczekujące ponowne uruchomienie", "ok",
            "Brak oczekujących zmian wymagających restartu.", new[] { "Nie wykryto oczekujących operacji wymagających restartu." });
    }

    private async Task<DiagnosticCheck> CheckDiskHealthAsync()
    {
        var details = new List<string>();
        var recommendations = new List<string>();
        var warnings = 0;

        JsonDocument? ps = null;
        try
        {
            ps = await RunPsJsonAsync(
                "$phys = @(Get-PhysicalDisk -ErrorAction SilentlyContinue | ForEach-Object { " +
                "  $r = $_ | Get-StorageReliabilityCounter -ErrorAction SilentlyContinue; " +
                "  [pscustomobject]@{ Name=$_.FriendlyName; Media=[string]$_.MediaType; Health=[string]$_.HealthStatus; Op=[string]$_.OperationalStatus; SizeGB=[math]::Round($_.Size/1GB,1); Temp=$r.Temperature; Wear=$r.Wear; ReadErr=$r.ReadErrorsTotal; WriteErr=$r.WriteErrorsTotal } }); " +
                "$log = @(Get-CimInstance Win32_LogicalDisk -Filter 'DriveType=3' -ErrorAction SilentlyContinue | ForEach-Object { [pscustomobject]@{ Id=$_.DeviceID; SizeGB=[math]::Round($_.Size/1GB,1); FreeGB=[math]::Round($_.FreeSpace/1GB,1) } }); " +
                "[pscustomobject]@{ Physical=$phys; Logical=$log } | ConvertTo-Json -Depth 5 -Compress", TimeSpan.FromSeconds(30)).ConfigureAwait(false);
        }
        catch { }

        if (ps is null)
            return Result("disk-health", "Kondycja dysków (SMART)", "info", "Nie udało się odczytać danych o dyskach fizycznych (WMI/Storage).", details, recommendations);

        var root = ps.RootElement;
        if (root.TryGetProperty("Physical", out var phys))
        {
            foreach (var d in AsArray(phys))
            {
                var name = JsonString(d, "Name") ?? "Dysk";
                var media = JsonString(d, "Media");
                var health = JsonString(d, "Health") ?? "Nieznany";
                var op = JsonString(d, "Op");
                var size = JsonString(d, "SizeGB");
                var temp = JsonString(d, "Temp");
                var wear = JsonString(d, "Wear");
                var readErr = JsonString(d, "ReadErr");
                var writeErr = JsonString(d, "WriteErr");
                var line = $"Dysk: {name} · {media} · {size} GB · stan: {health} ({op})";
                if (temp is not null) line += $" · temperatura: {temp} °C";
                if (wear is not null) line += $" · zużycie: {wear}%";
                if (readErr is not null || writeErr is not null) line += $" · błędy odczytu/zapisu: {readErr ?? "?"}/{writeErr ?? "?"}";
                details.Add(line);
                if (!string.Equals(health, "Healthy", StringComparison.OrdinalIgnoreCase) && !string.Equals(health, "OK", StringComparison.OrdinalIgnoreCase))
                {
                    warnings++;
                    recommendations.Add($"Dysk „{name}” zgłasza stan „{health}”. Wykonaj kopię zapasową danych i sprawdź dysk narzędziem producenta.");
                }
                if (int.TryParse(wear, out var wearValue) && wearValue >= 80)
                {
                    warnings++;
                    recommendations.Add($"Dysk „{name}” jest zużyty w {wearValue}%. Zaplanuj wymianę nośnika i wykonaj kopię zapasową.");
                }
            }
        }

        if (root.TryGetProperty("Logical", out var log))
        {
            foreach (var d in AsArray(log))
            {
                var id = JsonString(d, "Id") ?? "?";
                if (!double.TryParse(JsonString(d, "SizeGB"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var sizeGb) || sizeGb <= 0) continue;
                double.TryParse(JsonString(d, "FreeGB"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var freeGb);
                var usedPct = (sizeGb - freeGb) / sizeGb * 100;
                details.Add($"Wolumin {id}: zajęte {usedPct:0.#}% ({sizeGb - freeGb:0.#} GB z {sizeGb:0.#} GB, wolne {freeGb:0.#} GB)");
                if (usedPct >= 90)
                {
                    warnings++;
                    recommendations.Add($"Wolumin {id} jest zapełniony w {usedPct:0.#}%. Zwolnij miejsce (Cleaner) — przy zapełnionym dysku system może działać wolniej.");
                }
            }
        }

        if (details.Count == 0) details.Add("Nie znaleziono dysków fizycznych do zbadania (np. maszyna wirtualna).");
        var status = warnings > 0 ? "warning" : "ok";
        var summary = warnings > 0 ? $"Wykryto {warnings} ostrzeżeń dotyczących dysków." : "Wszystkie badane dyski są w dobrym stanie.";
        return Result("disk-health", "Kondycja dysków (SMART)", status, summary, details, recommendations.Distinct());
    }

    private async Task<DiagnosticCheck> CheckNetworkAsync()
    {
        var details = new List<string>();
        var active = 0;
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                active++;
                var ips = ni.GetIPProperties().UnicastAddresses
                    .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                    .Select(a => a.Address.ToString()).ToList();
                var speedMbps = ni.Speed > 0 ? ni.Speed / 1_000_000.0 : 0;
                details.Add($"{ni.Name} ({ni.Description}) · {(ips.Count > 0 ? string.Join(", ", ips) : "brak IPv4")} · {(speedMbps > 0 ? $"{speedMbps:0.#} Mb/s" : "prędkość nieznana")}");
            }
        }
        catch (Exception ex) { details.Add($"Błąd enumeracji kart: {ex.Message}"); }

        var pingOk = false;
        string pingInfo = "";
        try
        {
            using var ping = new Ping();
            var reply = await ping.SendPingAsync("1.1.1.1", 2000).ConfigureAwait(false);
            pingOk = reply.Status == IPStatus.Success;
            pingInfo = pingOk ? $"Test połączenia (1.1.1.1): OK, czas {reply.RoundtripTime} ms" : $"Test połączenia (1.1.1.1): {reply.Status}";
        }
        catch (Exception ex) { pingInfo = $"Test połączenia nieudany: {ex.Message}"; }
        details.Add(pingInfo);

        if (active == 0)
            return Result("network", "Łączność sieciowa", "warning", "Brak aktywnych kart sieciowych.",
                details, new[] { "Sprawdź kabel Wi-Fi / router i włącz adapter sieciowy." });

        if (!pingOk)
            return Result("network", "Łączność sieciowa", "warning", "Karty sieciowe działają, ale test połączenia z internetem nie powiódł się (ICMP może być blokowany).",
                details, new[] { "Sprawdź router i ustawienia DNS. Jeśli masz internet, zignoruj ten wynik — niektóre sieci blokują ping." });

        return Result("network", "Łączność sieciowa", "ok", $"Połączenie sieciowe działa ({active} aktywnych interfejsów, ping OK).", details);
    }

    private async Task<DiagnosticCheck> CheckEventErrorsAsync()
    {
        JsonDocument? ps = null;
        try
        {
            ps = await RunPsJsonAsync(
                "$events = @(Get-WinEvent -FilterHashtable @{LogName='System','Application'; Level=1,2; StartTime=(Get-Date).AddDays(-7)} -MaxEvents 400 -ErrorAction SilentlyContinue); " +
                "$groups = @($events | Group-Object ProviderName | Sort-Object Count -Descending | Select-Object -First 10 | ForEach-Object { [pscustomobject]@{ Provider=$_.Name; Count=$_.Count } }); " +
                "$critical = @($events | Where-Object { $_.Level -eq 1 }).Count; " +
                "[pscustomobject]@{ Total=$events.Count; Critical=$critical; Groups=$groups } | ConvertTo-Json -Depth 4 -Compress",
                TimeSpan.FromSeconds(45)).ConfigureAwait(false);
        }
        catch { }

        if (ps is null)
            return Result("event-errors", "Analiza dziennika zdarzeń", "info", "Nie udało się odczytać dzienników zdarzeń.", new[] { "Dzienniki mogą być niedostępne lub usługa Event Log jest wyłączona." });

        var root = ps.RootElement;
        int.TryParse(JsonString(root, "Total"), out var total);
        int.TryParse(JsonString(root, "Critical"), out var critical);
        var details = new List<string> { $"Zdarzenia błędu/krytyczne z ostatnich 7 dni: {total} (krytycznych: {critical})" };
        if (root.TryGetProperty("Groups", out var groups))
        {
            foreach (var g in AsArray(groups))
                details.Add($"{JsonString(g, "Provider")}: {JsonString(g, "Count")} zdarzeń");
        }

        var recommendations = new List<string>();
        if (total == 0)
            return Result("event-errors", "Analiza dziennika zdarzeń", "ok", "Brak błędów w dziennikach System i Application z ostatnich 7 dni.", details);

        recommendations.Add("Otwórz Podgląd zdarzeń (eventvwr.msc) i sprawdź najczęstsze źródła błędów. Pojedyncze błędy aplikacji są zwykle nieszkodliwe.");
        if (critical >= 3)
        {
            recommendations.Add("Wystąpiły liczne zdarzenia krytyczne (np. nieoczekiwane restarty). Sprawdź sterowniki, temperaturę i wykonaj SFC oraz badanie dysku.");
            return Result("event-errors", "Analiza dziennika zdarzeń", "warning",
                $"Wykryto {total} zdarzeń błędu, w tym {critical} krytycznych w ciągu 7 dni.", details, recommendations);
        }
        return Result("event-errors", "Analiza dziennika zdarzeń", "info", $"Wykryto {total} zdarzeń błędu w ciągu 7 dni (krytycznych: {critical}).", details, recommendations);
    }

    private async Task<DiagnosticCheck> RunSystemToolAsync(JobState job, string id, string fileName, string[] args, TimeSpan timeout,
        string okSummary, string warningSummary, string unavailableSummary)
    {
        var name = CheckCatalog.First(c => c.Id == id).Name;
        if (!NativeMethods.IsElevated())
        {
            Report(job, 100, "Wymagane uprawnienia administratora.");
            return Result(id, name, "unavailable",
                "Ta diagnostyka wymaga uruchomienia programu jako administrator.",
                new[] { "Narzędzie nie zostało uruchomione, aby nie wykonywać operacji bez wymaganych uprawnień." },
                new[] { "Uruchom ponownie Windows PC Optimizer z uprawnieniami administratora i powtórz diagnostykę." }, requiresAdmin: true);
        }

        Report(job, 10, "Uruchamianie narzędzia...");
        var lastPercent = 10;
        var outputTail = new List<string>();
        var percentRegex = new Regex(@"(\d{1,3})\s*%", RegexOptions.Compiled);
        var result = await ProcessRunner.RunAsync(fileName, args, timeout, line =>
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0) return;
            var match = percentRegex.Match(trimmed);
            if (match.Success && int.TryParse(match.Groups[1].Value, out var pct))
            {
                var mapped = 10 + (int)(Math.Clamp(pct, 0, 100) * 0.85);
                if (mapped > lastPercent)
                {
                    lastPercent = mapped;
                    Report(job, mapped, $"Postęp: {pct}%");
                }
            }
        }).ConfigureAwait(false);

        var details = new List<string>();
        foreach (var line in result.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries).TakeLast(12)) details.Add(line.Trim());
        if (!string.IsNullOrWhiteSpace(result.StdErr))
            foreach (var line in result.StdErr.Split('\n', StringSplitOptions.RemoveEmptyEntries).TakeLast(4)) details.Add("STDERR: " + line.Trim());

        if (result.TimedOut)
        {
            return Result(id, name, "warning", $"Narzędzie nie zakończyło pracy w wyznaczonym czasie ({timeout.TotalMinutes:0} min).",
                details.Prepend($"Przekroczono limit czasu: {timeout.TotalMinutes:0} min."), new[] { "Uruchom narzędzie ręcznie z wiersza polecenia jako administrator." }, requiresAdmin: true);
        }
        if (result.ExitCode == 0)
        {
            details.Insert(0, "Kod wyjścia: 0");
            return Result(id, name, "ok", okSummary, details, null, requiresAdmin: true);
        }

        details.Insert(0, $"Kod wyjścia: {result.ExitCode}");
        var summary = result.ExitCode == -1 && result.StdErr.Length > 0 && result.StdOut.Length == 0
            ? $"{unavailableSummary} {result.StdErr.Split('\n')[0].Trim()}"
            : warningSummary;
        return Result(id, name, "warning", summary, details,
            new[] { "Nie wykonuj automatycznych „napraw” bez kopii zapasowej. Skonsultuj szczegóły (CBS.log) lub użyj DISM /RestoreHealth jako administrator." }, requiresAdmin: true);
    }

    public bool HasResults { get { lock (_lock) return _latestResults.Count > 0; } }

    public DiagnosticReport SaveCurrentReport()
    {
        List<DiagnosticCheck> checks;
        lock (_lock)
        {
            if (_latestResults.Count == 0) throw new InvalidOperationException("Brak wyników diagnostyki. Uruchom najpierw kontrole.");
            checks = CheckCatalog.Where(c => _latestResults.ContainsKey(c.Id)).Select(c => _latestResults[c.Id]).ToList();
        }

        var scored = checks.Where(c => c.Status is "ok" or "info" or "warning" or "error").ToList();
        double score = 100;
        if (scored.Count > 0)
        {
            // Each scored check is worth 100 points: ok/info keep the full value, a warning costs 30, an error costs 70.
            // Checks that are "unavailable" (e.g. administrator tools in a standard-user session) are not scored.
            var penalties = scored.Sum(c => c.Status switch { "error" => 70, "warning" => 30, _ => 0 });
            score = Math.Clamp(100 - penalties / (double)scored.Count, 0, 100);
        }
        var warnings = checks.Count(c => c.Status == "warning");
        var errors = checks.Count(c => c.Status == "error");
        var unavailable = checks.Count(c => c.Status == "unavailable");
        var summary = $"Wykonano {checks.Count} kontroli: {checks.Count(c => c.Status is "ok" or "info")} w normie, {warnings} ostrzeżeń, {errors} błędów" +
                      (unavailable > 0 ? $", {unavailable} niedostępnych (brak uprawnień)." : ".");
        var id = _db.AddDiagnosticReport(Math.Round(score), summary, checks);
        _db.AddHistory("diagnostics", "Zapisano raport diagnostyczny", $"Raport #{id}", summary, "success");
        _db.AddLog("Info", "Diagnostics", $"Zapisano raport #{id}: {summary}");
        return new DiagnosticReport(id, DateTime.Now, Math.Round(score), summary, checks);
    }

    public IReadOnlyList<DiagnosticReport> GetReports(int limit = 20) => _db.GetDiagnosticReports(limit);
}
