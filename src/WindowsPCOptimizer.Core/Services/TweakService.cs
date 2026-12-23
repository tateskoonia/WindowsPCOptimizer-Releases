using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using WindowsPCOptimizer.Core.Data;
using WindowsPCOptimizer.Core.Infrastructure;
using WindowsPCOptimizer.Core.Models;

namespace WindowsPCOptimizer.Core.Services;

/// <summary>
/// A curated list of safe, reversible Windows tweaks. Each tweak is implemented with a real registry/powercfg operation,
/// backs up the previous value before changing it, and can be reverted to that exact value.
/// </summary>
public sealed class TweakService
{
    private readonly AppDatabase _db;
    private static readonly Guid HighPerformancePlan = Guid.Parse("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    private sealed record RegistryChange(RegistryRoot Root, string KeyPath, string ValueName, RegistryValueKind Kind, object NewValue);
    private sealed record TweakBackup(string Kind, List<RegistryValueSnapshot>? Values, string? PreviousPlanGuid);

    private sealed record TweakDescriptor(
        string Id, string Name, string Description, string Category, string RiskLevel, string WhatItDoes, bool RequiresAdmin,
        Func<(bool Applied, string Detail)> ReadState, Func<List<RegistryChange>>? GetChanges, bool IsPowerPlan = false)
    {
        public bool IsRegistry => GetChanges is not null;
    }

    public TweakService(AppDatabase db) => _db = db;

    private static string QueryHkcuDword(RegistryRoot root, string key, string name, string appliedDetail, string notAppliedDetail, int appliedValue)
    {
        var snap = RegistryHelper.Read(root, key, name);
        if (snap is null) return "Nieznany (brak dostępu do rejestru)";
        if (!snap.Existed) return "Domyślny systemowy (nie zastosowano)";
        if (snap.Kind == RegistryValueKind.DWord && int.TryParse(snap.SerializedValue, out var value))
            return value == appliedValue ? appliedDetail : notAppliedDetail;
        return notAppliedDetail;
    }

    private List<TweakDescriptor> BuildTweaks()
    {
        const string VisualFxKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects";
        const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        const string WindowMetricsKey = @"Control Panel\Desktop\WindowMetrics";
        const string DesktopKey = @"Control Panel\Desktop";
        const string BackgroundKey = @"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications";
        const string GameConfigKey = @"System\GameConfigStore";
        const string GameDvrKey = @"Software\Microsoft\Windows\CurrentVersion\GameDVR";

        return new List<TweakDescriptor>
        {
            new("visual-effects", "Efekty wizualne — najlepsza wydajność",
                "Przełącza efekty wizualne Windows na „Dostosuj do najlepszej wydajności” (wyłącza animacje, cienie i przezroczystość menedżera okien).",
                "Wygląd", "Niskie ryzyko",
                "Zmienia wartość VisualFXSetting w HKCU na 2. Nie wyłącza żadnych usług ani funkcji bezpieczeństwa. Pełny efekt widoczny po ponownym zalogowaniu.",
                false,
                () => { var detail = ReadVisualFx(); return (detail == "Zastosowano: najlepsza wydajność", detail); },
                () => new List<RegistryChange> { new(RegistryRoot.CurrentUser, VisualFxKey, "VisualFXSetting", RegistryValueKind.DWord, 2) }),

            new("transparency", "Wyłącz przezroczystość okien",
                "Wyłącza efekt przezroczystości (Akrylu) paska zadań i okien. Może nieznacznie zmniejszyć obciążenie GPU na starszych kartach.",
                "Wygląd", "Niskie ryzyko",
                "Ustawia EnableTransparency = 0 w HKCU\\...\\Themes\\Personalize. Łatwo cofnąć jednym kliknięciem.",
                false,
                () =>
                {
                    var snap = RegistryHelper.Read(RegistryRoot.CurrentUser, PersonalizeKey, "EnableTransparency");
                    var applied = snap is { Existed: true, Kind: RegistryValueKind.DWord } && snap.SerializedValue == "0";
                    return (applied, snap is { Existed: true } ? $"EnableTransparency = {snap.SerializedValue}" : "EnableTransparency = domyślna (1)");
                },
                () => new List<RegistryChange> { new(RegistryRoot.CurrentUser, PersonalizeKey, "EnableTransparency", RegistryValueKind.DWord, 0) }),

            new("animations", "Wyłącz animacje minimalizacji i maksymalizacji okien",
                "Wyłącza animację rozwijania i zwijania okien (MinAnimate = 0). Interfejs reaguje natychmiastowo.",
                "Wygląd", "Niskie ryzyko",
                "Ustawia MinAnimate = \"0\" w HKCU\\Control Panel\\Desktop\\WindowMetrics. Nie wpływa na działanie programów.",
                false,
                () =>
                {
                    var snap = RegistryHelper.Read(RegistryRoot.CurrentUser, WindowMetricsKey, "MinAnimate");
                    var applied = snap is { Existed: true } && snap.SerializedValue == "0";
                    return (applied, snap is { Existed: true } ? $"MinAnimate = {snap.SerializedValue}" : "MinAnimate = domyślna (1)");
                },
                () => new List<RegistryChange> { new(RegistryRoot.CurrentUser, WindowMetricsKey, "MinAnimate", RegistryValueKind.String, "0") }),

            new("power-plan", "Plan zasilania: wysoka wydajność",
                "Przełącza aktywny plan zasilania na „Wysoka wydajność”, który wolniej obniża taktowanie procesora. Na laptopach zwiększa zużycie baterii.",
                "Wydajność", "Niskie ryzyko",
                "Wykonuje polecenie powercfg /setactive dla standardowego planu Wysoka wydajność. Poprzedni plan jest zapisywany i przywracany przy cofnięciu.",
                false,
                ReadPowerPlanState, null, IsPowerPlan: true),

            new("background-apps", "Ogranicz aplikacje w tle (Microsoft Store)",
                "Blokuje uruchamianie aplikacji ze Sklepu Microsoft w tle dla bieżącego użytkownika. Mogą przestać przychodzić powiadomienia z tych aplikacji.",
                "Wydajność", "Niskie ryzyko",
                "Ustawia GlobalUserDisabled = 1 w HKCU\\...\\BackgroundAccessApplications. Nie dotyczy klasycznych programów desktopowych ani usług systemowych.",
                false,
                () =>
                {
                    var snap = RegistryHelper.Read(RegistryRoot.CurrentUser, BackgroundKey, "GlobalUserDisabled");
                    var applied = snap is { Existed: true, Kind: RegistryValueKind.DWord } && snap.SerializedValue == "1";
                    return (applied, snap is { Existed: true } ? $"GlobalUserDisabled = {snap.SerializedValue}" : "Aplikacje w tle dozwolone (domyślnie)");
                },
                () => new List<RegistryChange> { new(RegistryRoot.CurrentUser, BackgroundKey, "GlobalUserDisabled", RegistryValueKind.DWord, 1) }),

            new("game-dvr", "Wyłącz nagrywanie w tle (Game DVR)",
                "Wyłącza przechwytywanie gier w tle przez pasek Xbox Game Bar dla bieżącego użytkownika. Zwolnione zostają zasoby podczas grania.",
                "Gry", "Niskie ryzyko",
                "Ustawia GameDVR_Enabled = 0 oraz AppCaptureEnabled = 0 w HKCU. Nie odinstalowuje Xbox Game Bar i nie wpływa na sterowniki. Nie gwarantujemy wzrostu FPS.",
                false,
                () =>
                {
                    var snap = RegistryHelper.Read(RegistryRoot.CurrentUser, GameConfigKey, "GameDVR_Enabled");
                    var applied = snap is { Existed: true, Kind: RegistryValueKind.DWord } && snap.SerializedValue == "0";
                    return (applied, snap is { Existed: true } ? $"GameDVR_Enabled = {snap.SerializedValue}" : "Game DVR włączony (domyślnie)");
                },
                () => new List<RegistryChange>
                {
                    new(RegistryRoot.CurrentUser, GameConfigKey, "GameDVR_Enabled", RegistryValueKind.DWord, 0),
                    new(RegistryRoot.CurrentUser, GameDvrKey, "AppCaptureEnabled", RegistryValueKind.DWord, 0),
                }),

            new("menu-delay", "Skróć opóźnienie otwierania menu",
                "Zmniejsza opóźnienie rozwinięcia menu systemowego ze standardowych 400 ms do 100 ms. Menu otwierają się żwawiej.",
                "Interfejs", "Niskie ryzyko",
                "Ustawia MenuShowDelay = \"100\" w HKCU\\Control Panel\\Desktop. Wartość można przywrócić przyciskiem cofnięcia.",
                false,
                () =>
                {
                    var snap = RegistryHelper.Read(RegistryRoot.CurrentUser, DesktopKey, "MenuShowDelay");
                    var applied = snap is { Existed: true } && int.TryParse(snap.SerializedValue, out var v) && v <= 100;
                    return (applied, snap is { Existed: true } ? $"MenuShowDelay = {snap.SerializedValue} ms" : "MenuShowDelay = domyślna (400 ms)");
                },
                () => new List<RegistryChange> { new(RegistryRoot.CurrentUser, DesktopKey, "MenuShowDelay", RegistryValueKind.String, "100") }),
        };
    }

    private static string ReadVisualFx()
    {
        var snap = RegistryHelper.Read(RegistryRoot.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting");
        if (snap is { Existed: true } && snap.SerializedValue == "2") return "Zastosowano: najlepsza wydajność";
        return snap is { Existed: true } ? $"VisualFXSetting = {snap.SerializedValue}" : "Domyślne ustawienia systemu";
    }

    private (bool Applied, string Detail) ReadPowerPlanState()
    {
        var active = GetActivePowerPlan();
        if (active is null) return (false, "Nie udało się odczytać aktywnego planu zasilania");
        if (active.Value == HighPerformancePlan) return (true, $"Aktywny plan: Wysoka wydajność ({active.Value})");
        var name = active.Value == Guid.Parse("381b4222-f694-41f0-9685-ff5bb260df2e") ? "Zrównoważony" : "Inny plan";
        return (false, $"Aktywny plan: {name} ({active.Value})");
    }

    private static Guid? GetActivePowerPlan()
    {
        try
        {
            var result = ProcessRunner.RunAsync("powercfg.exe", new[] { "/getactivescheme" }, TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
            if (result.ExitCode != 0) return null;
            var match = Regex.Match(result.StdOut, @"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");
            return match.Success ? Guid.Parse(match.Value) : null;
        }
        catch { return null; }
    }

    private static bool PowerPlanExists(Guid guid)
    {
        try
        {
            var result = ProcessRunner.RunAsync("powercfg.exe", new[] { "/list" }, TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
            return result.ExitCode == 0 && result.StdOut.Contains(guid.ToString("D", System.Globalization.CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private TweakDefinition ToDefinition(TweakDescriptor d)
    {
        bool applied;
        string detail;
        try { (applied, detail) = d.ReadState(); }
        catch (Exception ex) { applied = false; detail = $"Nie można odczytać stanu: {ex.Message}"; }

        var hasBackup = _db.GetLatestActiveTweakBackup(d.Id) is not null;
        var elevated = NativeMethods.IsElevated();
        var canApply = !applied && (d.IsPowerPlan || d.IsRegistry) && (!d.RequiresAdmin || elevated);
        var canRevert = hasBackup && (!d.RequiresAdmin || elevated);
        var state = applied ? "applied" : "not-applied";
        var stateDetail = detail + (d.RequiresAdmin && !elevated ? " · wymaga administratora" : "");
        return new TweakDefinition(d.Id, d.Name, d.Description, d.Category, d.RiskLevel, d.WhatItDoes, d.RequiresAdmin,
            canApply, canRevert, state, stateDetail);
    }

    public IReadOnlyList<TweakDefinition> GetTweaks() => BuildTweaks().Select(ToDefinition).ToList();

    public TweakApplyResult Apply(string tweakId)
    {
        var d = BuildTweaks().FirstOrDefault(t => t.Id == tweakId);
        if (d is null) return new TweakApplyResult(false, "Nieznane ustawienie.");
        if (d.RequiresAdmin && !NativeMethods.IsElevated())
            return new TweakApplyResult(false, "Ta zmiana wymaga uprawnień administratora.", ToDefinition(d));

        var current = ToDefinition(d);
        if (current.State == "applied")
            return new TweakApplyResult(true, "To ustawienie jest już zastosowane.", current);

        try
        {
            if (d.IsPowerPlan) return ApplyPowerPlan(d, current);

            var changes = d.GetChanges!();
            var snapshots = new List<RegistryValueSnapshot>();
            foreach (var c in changes)
            {
                var snap = RegistryHelper.Read(c.Root, c.KeyPath, c.ValueName);
                if (snap is null) return new TweakApplyResult(false, "Nie można odczytać poprzedniej wartości z rejestru — zmiana przerwana.", current);
                snapshots.Add(snap);
            }

            var backup = new TweakBackup("registry", snapshots, null);
            var backupId = _db.AddTweakBackup(d.Id, JsonSerializer.Serialize(backup, JsonOptions));

            try
            {
                foreach (var c in changes) RegistryHelper.Write(c.Root, c.KeyPath, c.ValueName, c.Kind, c.NewValue);
            }
            catch (Exception ex)
            {
                // Roll back immediately if a partial write fails.
                try
                {
                    foreach (var snap in snapshots) RegistryHelper.Restore(snap);
                    _db.MarkTweakBackupReverted(backupId);
                }
                catch { }
                return new TweakApplyResult(false, $"Nie udało się zapisać ustawienia: {ex.Message}", ToDefinition(d));
            }

            var after = ToDefinition(d);
            if (after.State != "applied")
                return new TweakApplyResult(false, "System nie potwierdził zmiany ustawienia. Sprawdź uprawnienia i spróbuj ponownie.", after);

            _db.AddHistory("tweaks", "Zastosowano ustawienie", d.Name, d.WhatItDoes, "success", undoable: true, undoPayload: JsonSerializer.Serialize(new { tweakId = d.Id }));
            _db.AddLog("Info", "Tweaks", $"Zastosowano: {d.Name}");
            return new TweakApplyResult(true, $"Zastosowano: {d.Name}. Poprzednie ustawienie zapisano w kopii zapasowej.", after);
        }
        catch (UnauthorizedAccessException)
        {
            _db.AddLog("Error", "Tweaks", $"Brak uprawnień do zmiany: {d.Name}");
            return new TweakApplyResult(false, "Brak uprawnień administratora do zmiany tego ustawienia.", current);
        }
        catch (Exception ex)
        {
            _db.AddLog("Error", "Tweaks", $"Błąd zmiany {d.Name}: {ex.Message}");
            return new TweakApplyResult(false, $"Nie udało się zastosować ustawienia: {ex.Message}", current);
        }
    }

    private TweakApplyResult ApplyPowerPlan(TweakDescriptor d, TweakDefinition current)
    {
        var active = GetActivePowerPlan();
        if (active is null) return new TweakApplyResult(false, "Nie udało się odczytać aktywnego planu zasilania (powercfg).", current);
        if (!PowerPlanExists(HighPerformancePlan))
            return new TweakApplyResult(false, "Plan „Wysoka wydajność” nie jest dostępny w tym systemie (np. Modern Standby).", current);

        var backupId = _db.AddTweakBackup(d.Id, JsonSerializer.Serialize(new TweakBackup("powerplan", null, active.Value.ToString()), JsonOptions));
        var result = ProcessRunner.RunAsync("powercfg.exe", new[] { "/setactive", HighPerformancePlan.ToString() }, TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
        if (result.ExitCode != 0)
        {
            _db.MarkTweakBackupReverted(backupId);
            return new TweakApplyResult(false, $"powercfg nie zmienił planu zasilania: {result.StdErr.Trim()}", ToDefinition(d));
        }
        var after = ToDefinition(d);
        _db.AddHistory("tweaks", "Zastosowano ustawienie", d.Name, $"Poprzedni plan: {active.Value}; nowy plan: {HighPerformancePlan}", "success", undoable: true, undoPayload: JsonSerializer.Serialize(new { tweakId = d.Id }));
        _db.AddLog("Info", "Tweaks", $"Zastosowano: {d.Name}");
        return new TweakApplyResult(true, $"Zastosowano: {d.Name}. Poprzedni plan zapisano w kopii zapasowej.", after);
    }

    public TweakApplyResult Revert(string tweakId)
    {
        var d = BuildTweaks().FirstOrDefault(t => t.Id == tweakId);
        if (d is null) return new TweakApplyResult(false, "Nieznane ustawienie.");
        var current = ToDefinition(d);
        var backupRow = _db.GetLatestActiveTweakBackup(tweakId);
        if (backupRow is null) return new TweakApplyResult(false, "Brak zapisanej kopii poprzedniego ustawienia dla tej opcji.", current);

        try
        {
            var backup = JsonSerializer.Deserialize<TweakBackup>(backupRow.Value.BackupJson);
            if (backup is null) return new TweakApplyResult(false, "Kopia zapasowa ustawienia jest uszkodzona.", current);

            if (backup.Kind == "powerplan" && Guid.TryParse(backup.PreviousPlanGuid, out var previousGuid))
            {
                if (!PowerPlanExists(previousGuid))
                    return new TweakApplyResult(false, "Poprzedni plan zasilania nie jest już dostępny w systemie.", current);
                var result = ProcessRunner.RunAsync("powercfg.exe", new[] { "/setactive", previousGuid.ToString() }, TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
                if (result.ExitCode != 0)
                    return new TweakApplyResult(false, $"Nie udało się przywrócić planu zasilania: {result.StdErr.Trim()}", current);
            }
            else if (backup.Kind == "registry" && backup.Values is not null)
            {
                foreach (var snap in backup.Values) RegistryHelper.Restore(snap);
            }
            else
            {
                return new TweakApplyResult(false, "Nieznany format kopii zapasowej.", current);
            }

            _db.MarkTweakBackupReverted(backupRow.Value.Id);
            var after = ToDefinition(d);
            _db.AddHistory("tweaks", "Przywrócono ustawienie", d.Name, "Przywrócono wartość sprzed zmiany z kopii zapasowej.", "success");
            _db.AddLog("Info", "Tweaks", $"Przywrócono: {d.Name}");
            return new TweakApplyResult(true, $"Przywrócono poprzednie ustawienie: {d.Name}.", after);
        }
        catch (UnauthorizedAccessException)
        {
            return new TweakApplyResult(false, "Brak uprawnień administratora do przywrócenia ustawienia.", current);
        }
        catch (Exception ex)
        {
            _db.AddLog("Error", "Tweaks", $"Błąd przywracania {d.Name}: {ex.Message}");
            return new TweakApplyResult(false, $"Nie udało się przywrócić ustawienia: {ex.Message}", current);
        }
    }
}
