using System.Diagnostics;
using WindowsPCOptimizer.Core.Data;

namespace WindowsPCOptimizer.App;

/// <summary>
/// Keeps the process (and therefore the localhost server) alive in the notification area when the UI runs
/// in the user's default web browser. Closing the browser tab does not stop the server; the tray menu does.
/// </summary>
public sealed class TrayHost : ApplicationContext
{
    private readonly NotifyIcon _tray;
    private readonly string _url;
    private readonly AppDatabase _db;
    private bool _exiting;

    public TrayHost(string url, AppDatabase db)
    {
        _url = url;
        _db = db;

        var menu = new ContextMenuStrip();
        var openItem = new ToolStripMenuItem("Otwórz w przeglądarce", null, (_, _) => OpenInBrowser(_url)) { Font = new Font(menu.Font, FontStyle.Bold) };
        menu.Items.Add(openItem);
        menu.Items.Add(new ToolStripMenuItem("Kopiuj adres", null, (_, _) => CopyUrl()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Zakończ", null, (_, _) => Exit()));

        _tray = new NotifyIcon
        {
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath),
            Text = $"Windows PC Optimizer ({_url})",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _tray.DoubleClick += (_, _) => OpenInBrowser(_url);
        _tray.BalloonTipTitle = "Windows PC Optimizer";
        _tray.BalloonTipText = $"Program działa w tle. Interfejs jest dostępny w przeglądarce pod adresem {_url}. Kliknij dwukrotnie ikonę, aby otworzyć go ponownie.";
        _tray.ShowBalloonTip(4000);
    }

    public string Url => _url;

    public static void OpenInBrowser(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }

    private void CopyUrl()
    {
        try { Clipboard.SetText(_url); } catch { }
    }

    private void Exit()
    {
        if (_exiting) return;
        _exiting = true;
        _tray.Visible = false;
        _tray.Dispose();
        ExitThread();
    }
}
