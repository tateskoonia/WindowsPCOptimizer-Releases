using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using WindowsPCOptimizer.Core.Data;
using WindowsPCOptimizer.Core.Infrastructure;
using WindowsPCOptimizer.Core.Models;

namespace WindowsPCOptimizer.Core.Services;

/// <summary>
/// Lists and toggles autostart entries using the same mechanism as Task Manager (StartupApproved registry values).
/// The original value is backed up before every change and can be restored later.
/// </summary>
public sealed class StartupService
{
    private readonly AppDatabase _db;
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunKeyWow = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedRun = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string ApprovedRun32 = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32";
    private const string ApprovedFolder = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder";

    private sealed record StartupItemInternal(StartupItem Item, RegistryRoot ApprovalRoot, string ApprovalKey, bool UseWow6432, bool IsFolder, string? FilePath, string? ApprovalValueName);

    public StartupService(AppDatabase db) => _db = db;

    public IReadOnlyList<StartupItem> GetItems() => Enumerate().Select(i => i.Item).ToList();

    private List<StartupItemInternal> Enumerate()
    {
        var items = new List<StartupItemInternal>();
        var elevated = NativeMethods.IsElevated();

        void ReadRun(RegistryRoot root, string keyPath, string approvalKey, bool useWow6432, string scope)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(root == RegistryRoot.CurrentUser ? RegistryHive.CurrentUser : RegistryHive.LocalMachine, useWow6432 ? RegistryView.Registry32 : RegistryView.Registry64);
                using var key = baseKey.OpenSubKey(keyPath, writable: false);
                if (key is null) return;
                foreach (var valueName in key.GetValueNames())
                {
                    string command;
                    try { command = key.GetValue(valueName, "", RegistryValueOptions.DoNotExpandEnvironmentNames)?.ToString() ?? ""; }
                    catch { continue; }
                    if (string.IsNullOrWhiteSpace(valueName) || string.IsNullOrWhiteSpace(command)) continue;
                    var location = $@"{(root == RegistryRoot.CurrentUser ? "HKCU" : "HKLM")}\{(useWow6432 ? @"SOFTWARE\WOW6432Node\" + keyPath.Substring("Software\\".Length) : keyPath)}";
                    items.Add(BuildItem("run", root, keyPath, approvalKey, valueName, useWow6432, useWow6432, scope, location, valueName, command, elevated));
                }
            }
            catch (Exception ex)
            {
                _db.AddLog("Warning", "Startup", $"Nie można odczytać {keyPath}: {ex.Message}");
            }
        }

        ReadRun(RegistryRoot.CurrentUser, RunKey, ApprovedRun, false, "Użytkownik");
        ReadRun(RegistryRoot.LocalMachine, RunKey, ApprovedRun, false, "Wszyscy użytkownicy");
        ReadRun(RegistryRoot.LocalMachine, RunKeyWow, ApprovedRun32, true, "Wszyscy użytkownicy (32-bit)");

        void ReadFolder(Environment.SpecialFolder folder, RegistryRoot approvalRoot, string scope)
        {
            try
            {
                var dir = Environment.GetFolderPath(folder);
                if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return;
                foreach (var file in Directory.EnumerateFiles(dir))
                {
                    if (Path.GetFileName(file).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                    var name = Path.GetFileNameWithoutExtension(file);
                    var location = folder == Environment.SpecialFolder.Startup
                        ? "Folder Autostart (użytkownik)"
                        : "Folder Autostart (wszyscy użytkownicy)";
                    items.Add(BuildItem("folder", approvalRoot, "", file, name, false, false, scope, location, name, file, elevated, isFolder: true, filePath: file));
                }
            }
            catch (Exception ex)
            {
                _db.AddLog("Warning", "Startup", $"Nie można odczytać folderu autostartu: {ex.Message}");
            }
        }

        ReadFolder(Environment.SpecialFolder.Startup, RegistryRoot.CurrentUser, "Użytkownik");
        ReadFolder(Environment.SpecialFolder.CommonStartup, RegistryRoot.LocalMachine, "Wszyscy użytkownicy");

        return items.GroupBy(i => i.Item.Id).Select(g => g.First()).OrderBy(i => i.Item.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private StartupItemInternal BuildItem(string source, RegistryRoot registryRoot, string registryKey, string approvalKeyBase,
        string sourceValueName, bool registryWow, bool approvalWow, string scope, string location, string approvalValueName,
        string command, bool elevated, bool isFolder = false, string? filePath = null)
    {
        var approvalKey = isFolder
            ? (registryRoot == RegistryRoot.CurrentUser ? ApprovedFolder : ApprovedFolder)
            : approvalKeyBase;

        bool enabled = true;
        string? disableReason = null;
        try
        {
            var snap = RegistryHelper.Read(registryRoot, approvalKey, approvalValueName, approvalWow);
            if (snap is { Existed: true, Kind: RegistryValueKind.Binary, SerializedValue: not null })
            {
                var bytes = Convert.FromBase64String(snap.SerializedValue);
                if (bytes.Length > 0) enabled = (bytes[0] & 1) == 0;
            }
        }
        catch (Exception ex)
        {
            disableReason = $"Nie można odczytać stanu autostartu: {ex.Message}";
        }

        var requiresAdmin = registryRoot == RegistryRoot.LocalMachine;
        var canToggle = disableReason is null && (!requiresAdmin || elevated);
        if (disableReason is null && requiresAdmin && !elevated)
            disableReason = "Wymaga uprawnień administratora.";

        string? executable = null;
        string? publisher = null;
        string? fileMissing = null;
        if (isFolder)
        {
            executable = filePath;
        }
        else
        {
            executable = ExtractExecutable(command);
        }

        if (!string.IsNullOrWhiteSpace(executable))
        {
            if (!File.Exists(executable))
            {
                fileMissing = "Plik programu nie istnieje (wpis może być pozostałością po odinstalowanej aplikacji).";
            }
            else
            {
                try
                {
                    var vi = FileVersionInfo.GetVersionInfo(executable);
                    publisher = string.IsNullOrWhiteSpace(vi.CompanyName) ? null : vi.CompanyName.Trim();
                }
                catch { }
            }
        }

        var idSource = $"{source}|{scope}|{registryKey}|{sourceValueName}|{filePath}";
        var id = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(idSource))).Substring(0, 16).ToLowerInvariant();
        var hasBackup = _db.GetLatestActiveStartupBackup(id) is not null;

        var item = new StartupItem(
            id, approvalValueName, command, executable, publisher, location, source, scope, enabled, canToggle,
            requiresAdmin, disableReason, fileMissing, hasBackup);

        return new StartupItemInternal(item, registryRoot, approvalKey, approvalWow, isFolder, filePath, approvalValueName);
    }

    private static string? ExtractExecutable(string command)
    {
        try
        {
            var expanded = Environment.ExpandEnvironmentVariables(command.Trim());
            if (expanded.StartsWith('"'))
            {
                var end = expanded.IndexOf('"', 1);
                return end > 1 ? expanded.Substring(1, end - 1) : null;
            }
            var exeIndex = expanded.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exeIndex > 0) return expanded.Substring(0, exeIndex + 4).Trim();
            var space = expanded.IndexOf(' ');
            return space > 0 ? expanded.Substring(0, space) : expanded;
        }
        catch
        {
            return null;
        }
    }

    public StartupToggleResult SetEnabled(string itemId, bool enabled)
    {
        var target = Enumerate().FirstOrDefault(i => i.Item.Id == itemId);
        if (target is null) return new StartupToggleResult(false, "Nie znaleziono wpisu autostartu (mógł zostać usunięty).");
        if (target.Item.Enabled == enabled)
            return new StartupToggleResult(true, enabled ? "Wpis jest już włączony." : "Wpis jest już wyłączony.", target.Item);
        if (!target.Item.CanToggle)
            return new StartupToggleResult(false, target.Item.DisableReason ?? "Nie można zmienić tego wpisu.");
        if (enabled && target.Item.FileMissing is not null)
            return new StartupToggleResult(false, "Nie można włączyć wpisu, ponieważ plik programu nie istnieje.");
        if (string.IsNullOrEmpty(target.ApprovalValueName))
            return new StartupToggleResult(false, "Nie można ustalić nazwy wartości autostartu dla tego wpisu.");

        try
        {
            var snapshot = RegistryHelper.Read(target.ApprovalRoot, target.ApprovalKey, target.ApprovalValueName, target.UseWow6432);
            if (snapshot is null)
                return new StartupToggleResult(false, "Nie można odczytać bieżącego stanu wpisu w rejestrze.");

            // Backup the approval value before modifying it.
            _db.AddStartupBackup(itemId, JsonSerializer.Serialize(snapshot));

            var data = new byte[12];
            if (enabled)
            {
                data[0] = 0x02;
            }
            else
            {
                data[0] = 0x03;
                var now = DateTime.UtcNow.ToFileTimeUtc();
                BitConverter.GetBytes(now).CopyTo(data, 4);
            }

            RegistryHelper.Write(target.ApprovalRoot, target.ApprovalKey, target.ApprovalValueName, RegistryValueKind.Binary, data);

            var after = RegistryHelper.Read(target.ApprovalRoot, target.ApprovalKey, target.ApprovalValueName, target.UseWow6432);
            var updated = Enumerate().FirstOrDefault(i => i.Item.Id == itemId);
            var actual = updated?.Item.Enabled ?? !enabled;
            if (actual != enabled)
                return new StartupToggleResult(false, "System nie potwierdził zmiany stanu wpisu. Sprawdź uprawnienia.");

            var action = enabled ? "Włączono autostart" : "Wyłączono autostart";
            _db.AddHistory("startup", action, target.Item.Name, $"Źródło: {target.Item.Location}; plik: {target.Item.ExecutablePath ?? "nieznany"}", "success", undoable: true, undoPayload: JsonSerializer.Serialize(new { itemId, previousEnabled = !enabled }));
            _db.AddLog("Info", "Startup", $"{action}: {target.Item.Name}");
            return new StartupToggleResult(true, $"{action}: {target.Item.Name}.", updated?.Item);
        }
        catch (UnauthorizedAccessException)
        {
            var msg = "Brak uprawnień administratora do zmiany tego wpisu.";
            _db.AddLog("Error", "Startup", $"{msg} ({target.Item.Name})");
            return new StartupToggleResult(false, msg);
        }
        catch (Exception ex)
        {
            _db.AddLog("Error", "Startup", $"Błąd zmiany autostartu {target.Item.Name}: {ex.Message}");
            return new StartupToggleResult(false, $"Nie udało się zmienić wpisu: {ex.Message}");
        }
    }

    public StartupToggleResult Restore(string itemId)
    {
        var backup = _db.GetLatestActiveStartupBackup(itemId);
        if (backup is null) return new StartupToggleResult(false, "Brak zapisanej kopii dla tego wpisu.");
        try
        {
            var snapshot = JsonSerializer.Deserialize<RegistryValueSnapshot>(backup.Value.BackupJson);
            if (snapshot is null) return new StartupToggleResult(false, "Kopia ustawienia jest uszkodzona.");
            var useWow = snapshot.KeyPath.Contains("StartupApproved\\Run32", StringComparison.OrdinalIgnoreCase);
            RegistryHelper.Restore(snapshot, useWow);
            _db.MarkStartupBackupReverted(backup.Value.Id);

            var updated = Enumerate().FirstOrDefault(i => i.Item.Id == itemId);
            var name = updated?.Item.Name ?? itemId;
            _db.AddHistory("startup", "Przywrócono autostart", name, "Przywrócono poprzedni stan z kopii zapasowej.", "success");
            _db.AddLog("Info", "Startup", $"Przywrócono poprzedni stan autostartu: {name}");
            return new StartupToggleResult(true, $"Przywrócono poprzedni stan wpisu: {name}.", updated?.Item);
        }
        catch (UnauthorizedAccessException)
        {
            return new StartupToggleResult(false, "Brak uprawnień administratora do przywrócenia tego wpisu.");
        }
        catch (Exception ex)
        {
            _db.AddLog("Error", "Startup", $"Błąd przywracania autostartu: {ex.Message}");
            return new StartupToggleResult(false, $"Nie udało się przywrócić wpisu: {ex.Message}");
        }
    }
}
