using System.Diagnostics;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using WindowsPCOptimizer.Core.Data;
using WindowsPCOptimizer.Core.Infrastructure;

namespace WindowsPCOptimizer.App;

public sealed class MainForm : Form
{
    private readonly string _url;
    private readonly AppPaths _paths;
    private readonly AppDatabase _db;
    private readonly WebView2 _webView;
    private readonly NotifyIcon _trayIcon;
    private readonly System.Windows.Forms.Timer _settingsTimer;
    private bool _closeToTray;
    private bool _reallyExit;

    public MainForm(string url, AppPaths paths, AppDatabase db)
    {
        _url = url;
        _paths = paths;
        _db = db;

        Text = "Windows PC Optimizer";
        Width = 1420;
        Height = 900;
        MinimumSize = new Size(1040, 680);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(9, 12, 17);
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        try { WindowState = _db.GetSettings().StartMinimized ? FormWindowState.Minimized : FormWindowState.Normal; } catch { }

        _webView = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(9, 12, 17) };
        Controls.Add(_webView);

        _trayIcon = new NotifyIcon
        {
            Icon = Icon,
            Text = "Windows PC Optimizer",
            Visible = false,
            ContextMenuStrip = BuildTrayMenu(),
        };
        _trayIcon.DoubleClick += (_, _) => RestoreFromTray();

        _settingsTimer = new System.Windows.Forms.Timer { Interval = 2000 };
        _settingsTimer.Tick += (_, _) => RefreshTraySetting();
        _settingsTimer.Start();

        Load += async (_, _) => await InitializeWebViewAsync();
        FormClosing += OnFormClosing;
        Resize += (_, _) => { if (WindowState == FormWindowState.Minimized && _closeToTray) HideToTray(); };
    }

    private ContextMenuStrip BuildTrayMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Pokaż okno", null, (_, _) => RestoreFromTray());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Zakończ", null, (_, _) => { _reallyExit = true; Close(); });
        return menu;
    }

    private void RefreshTraySetting()
    {
        try { _closeToTray = _db.GetSettings().MinimizeToTray; } catch { _closeToTray = false; }
    }

    private void HideToTray()
    {
        Hide();
        _trayIcon.Visible = true;
    }

    private void RestoreFromTray()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
        _trayIcon.Visible = false;
    }

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (!_reallyExit && _closeToTray && WindowState == FormWindowState.Minimized && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }
        if (!_reallyExit && _closeToTray && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }
        _settingsTimer.Stop();
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
    }

    private async Task InitializeWebViewAsync()
    {
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(null, _paths.WebViewDir);
            await _webView.EnsureCoreWebView2Async(env);
            var core = _webView.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreDevToolsEnabled = Debugger.IsAttached;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;
                if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
                {
                    try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); } catch { }
                }
            };
            core.NavigationCompleted += (_, e) =>
            {
                if (!e.IsSuccess) _webView.NavigateToString(
                    "<html><body style='background:#0b0f17;color:#e5e7eb;font-family:Segoe UI;padding:40px'><h2>Nie udało się załadować interfejsu</h2><p>Uruchom ponownie aplikację lub przeinstaluj program.</p></body></html>");
            };
            _webView.Source = new Uri(_url);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            MessageBox.Show(
                "Brak środowiska Microsoft Edge WebView2 Runtime, które jest wymagane do wyświetlenia interfejsu.\n\nZainstaluj „Microsoft Edge WebView2 Runtime Evergreen Bootstrapper” ze strony Microsoft, a następnie uruchom program ponownie.",
                "Windows PC Optimizer", MessageBoxButtons.OK, MessageBoxIcon.Error);
            _reallyExit = true;
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Nie udało się zainicjalizować interfejsu WebView2:\n{ex.Message}", "Windows PC Optimizer", MessageBoxButtons.OK, MessageBoxIcon.Error);
            _reallyExit = true;
            Close();
        }
    }
}
