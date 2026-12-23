namespace WindowsPCOptimizer.Core.Infrastructure;

public enum LaunchMode
{
    /// <summary>Local Kestrel server on http://localhost:5099 + default web browser + tray icon (default).</summary>
    Browser,
    /// <summary>Native WinForms window hosting WebView2 (--desktop).</summary>
    Desktop,
    /// <summary>Only the HTTP API on 127.0.0.1, no UI and no tray (--headless).</summary>
    Headless,
}

/// <summary>Command-line switches of WindowsPCOptimizer.exe.</summary>
public sealed record LaunchOptions
{
    public const int DefaultPort = 5099;
    /// <summary>How many consecutive ports are tried (and probed for an already running instance) starting from <see cref="Port"/>.</summary>
    public const int BrowserPortSearchRange = 20;

    public LaunchMode Mode { get; init; } = LaunchMode.Browser;
    public int Port { get; init; } = DefaultPort;
    /// <summary>Do not open the default browser on startup (--no-open); the server and tray icon still start.</summary>
    public bool NoOpen { get; init; }
    public bool Elevated { get; init; }

    public bool IsBrowser => Mode == LaunchMode.Browser;
    public bool IsDesktop => Mode == LaunchMode.Desktop;
    public bool IsHeadless => Mode == LaunchMode.Headless;

    public static LaunchOptions Parse(string[] args)
    {
        bool Has(string flag) => args.Any(a => string.Equals(a, flag, StringComparison.OrdinalIgnoreCase));

        var mode = LaunchMode.Browser;
        if (Has("--headless")) mode = LaunchMode.Headless;
        else if (Has("--desktop")) mode = LaunchMode.Desktop;

        var port = DefaultPort;
        var idx = Array.FindIndex(args, a => string.Equals(a, "--port", StringComparison.OrdinalIgnoreCase));
        if (idx >= 0 && idx + 1 < args.Length && int.TryParse(args[idx + 1], out var parsed) && parsed is >= 1 and <= 65535)
            port = parsed;

        return new LaunchOptions
        {
            Mode = mode,
            Port = port,
            NoOpen = Has("--no-open"),
            Elevated = Has("--elevated"),
        };
    }

    /// <summary>
    /// Arguments for the elevated relaunch (UAC) so the new instance keeps the same mode and port.
    /// In browser mode the tab already points at the same localhost address, so no second browser window is opened.
    /// </summary>
    public static string BuildElevatedArguments(string[] currentArgs)
    {
        var options = Parse(currentArgs);
        var parts = new List<string> { "--elevated" };
        if (options.IsDesktop) parts.Add("--desktop");
        if (options.IsBrowser)
        {
            parts.Add("--port");
            parts.Add(options.Port.ToString());
            parts.Add("--no-open");
        }
        return string.Join(' ', parts);
    }
}
