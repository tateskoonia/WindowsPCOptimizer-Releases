using Microsoft.Win32;

namespace WindowsPCOptimizer.Core.Infrastructure;

public enum RegistryRoot { CurrentUser, LocalMachine }

public record RegistryValueSnapshot(string KeyPath, string ValueName, RegistryValueKind? Kind, string? SerializedValue, bool Existed)
{
    public object? ToRegistryValue() => RegistryValueSerializer.Deserialize(Kind, SerializedValue);
}

public static class RegistryHelper
{
    public static RegistryKey OpenBase(RegistryRoot root, bool writable)
        => root == RegistryRoot.CurrentUser
            ? RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64)
            : RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);

    public static RegistryValueSnapshot? Read(RegistryRoot root, string keyPath, string valueName, bool useWow6432 = false)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(
                root == RegistryRoot.CurrentUser ? RegistryHive.CurrentUser : RegistryHive.LocalMachine,
                useWow6432 ? RegistryView.Registry32 : RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(keyPath, writable: false);
            var fullPath = (root == RegistryRoot.CurrentUser ? "HKEY_CURRENT_USER\\" : "HKEY_LOCAL_MACHINE\\") + keyPath;
            if (key is null) return new RegistryValueSnapshot(fullPath, valueName, null, null, false);
            RegistryValueKind kind;
            try
            {
                kind = key.GetValueKind(valueName);
            }
            catch (ArgumentException)
            {
                return new RegistryValueSnapshot(fullPath, valueName, null, null, false);
            }
            catch (IOException)
            {
                return new RegistryValueSnapshot(fullPath, valueName, null, null, false);
            }
            var value = key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            return new RegistryValueSnapshot(fullPath, valueName, kind, RegistryValueSerializer.Serialize(kind, value), true);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static void Write(RegistryRoot root, string keyPath, string valueName, RegistryValueKind kind, object value)
    {
        using var baseKey = OpenBase(root, writable: true);
        using var key = baseKey.CreateSubKey(keyPath, writable: true)
            ?? throw new InvalidOperationException($"Nie można utworzyć klucza rejestru {keyPath}.");
        key.SetValue(valueName, value, kind);
    }

    public static void Restore(RegistryValueSnapshot snapshot, bool useWow6432 = false)
    {
        var root = snapshot.KeyPath.StartsWith("HKEY_LOCAL_MACHINE", StringComparison.OrdinalIgnoreCase)
            ? RegistryRoot.LocalMachine
            : RegistryRoot.CurrentUser;
        var path = snapshot.KeyPath;
        if (root == RegistryRoot.LocalMachine)
            path = path.Substring("HKEY_LOCAL_MACHINE\\".Length);
        else if (path.StartsWith("HKEY_CURRENT_USER\\", StringComparison.OrdinalIgnoreCase))
            path = path.Substring("HKEY_CURRENT_USER\\".Length);

        if (!snapshot.Existed)
        {
            DeleteValue(root, path, snapshot.ValueName, useWow6432);
            return;
        }
        if (snapshot.Kind is null) return;
        var value = snapshot.ToRegistryValue();
        if (value is null && snapshot.SerializedValue is not null) return;
        Write(root, path, snapshot.ValueName, snapshot.Kind.Value, value!);
    }

    public static void DeleteValue(RegistryRoot root, string keyPath, string valueName, bool useWow6432 = false)
    {
        using var baseKey = RegistryKey.OpenBaseKey(
            root == RegistryRoot.CurrentUser ? RegistryHive.CurrentUser : RegistryHive.LocalMachine,
            useWow6432 ? RegistryView.Registry32 : RegistryView.Registry64);
        using var key = baseKey.OpenSubKey(keyPath, writable: true);
        key?.DeleteValue(valueName, throwOnMissingValue: false);
    }

    public static RegistryKey? OpenSubKey(RegistryRoot root, string keyPath, bool useWow6432 = false)
    {
        using var baseKey = RegistryKey.OpenBaseKey(
            root == RegistryRoot.CurrentUser ? RegistryHive.CurrentUser : RegistryHive.LocalMachine,
            useWow6432 ? RegistryView.Registry32 : RegistryView.Registry64);
        return baseKey.OpenSubKey(keyPath, writable: false);
    }
}

public static class RegistryValueSerializer
{
    public static string? Serialize(RegistryValueKind kind, object? value)
    {
        return kind switch
        {
            RegistryValueKind.String or RegistryValueKind.ExpandString => value as string,
            RegistryValueKind.DWord => Convert.ToInt32(value).ToString(),
            RegistryValueKind.QWord => Convert.ToInt64(value).ToString(),
            RegistryValueKind.Binary => value is byte[] bytes ? Convert.ToBase64String(bytes) : null,
            RegistryValueKind.MultiString => value is string[] arr ? System.Text.Json.JsonSerializer.Serialize(arr) : null,
            _ => value?.ToString(),
        };
    }

    public static object? Deserialize(RegistryValueKind? kind, string? serialized)
    {
        if (kind is null) return null;
        return kind switch
        {
            RegistryValueKind.String or RegistryValueKind.ExpandString => serialized ?? string.Empty,
            RegistryValueKind.DWord => int.Parse(serialized ?? "0"),
            RegistryValueKind.QWord => long.Parse(serialized ?? "0"),
            RegistryValueKind.Binary => Convert.FromBase64String(serialized ?? string.Empty),
            RegistryValueKind.MultiString => System.Text.Json.JsonSerializer.Deserialize<string[]>(serialized ?? "[]") ?? Array.Empty<string>(),
            _ => serialized,
        };
    }
}
