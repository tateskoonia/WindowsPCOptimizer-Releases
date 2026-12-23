using System.Diagnostics;
using System.Net.Http;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using WindowsPCOptimizer.App.Api;
using WindowsPCOptimizer.Core.Data;
using WindowsPCOptimizer.Core.Infrastructure;
using WindowsPCOptimizer.Core.Services;

namespace WindowsPCOptimizer.App;

public static class Program
{
    private const string MutexName = "Global\\WindowsPCOptimizer_SingleInstance";
    private const string AppIdentity = "WindowsPCOptimizer";

    private static Mutex? _singleInstanceMutex;

    [STAThread]
    public static void Main(string[] args)
    {
        // Default: local server on http://localhost:5099 + default browser + tray icon.
        // --desktop: native WebView2 window.  --headless: API only (automated tests).
        var options = LaunchOptions.Parse(args);
        if (options.IsHeadless)
        {
            RunHeadlessAsync(options).GetAwaiter().GetResult();
            return;
        }

        _singleInstanceMutex = new Mutex(true, MutexName, out var createdNew);
        if (!createdNew && options.Elevated)
        {
            // The non-elevated instance hands over to us and exits within ~600 ms — wait for its mutex to be released.
            try
            {
                using var existing = Mutex.OpenExisting(MutexName);
                createdNew = existing.WaitOne(TimeSpan.FromSeconds(6));
            }
            catch (AbandonedMutexException) { createdNew = true; }
            catch { createdNew = false; }
        }
        if (!createdNew)
        {
            // Launching the exe again in browser mode just focuses the already-running localhost UI in the default browser.
            if (options.IsBrowser && TryOpenRunningInstance(options.Port, options.NoOpen)) return;
            MessageBox.Show("Windows PC Optimizer jest już uruchomiony.", "Windows PC Optimizer", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => ShowFatal(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => ShowFatal(e.ExceptionObject as Exception);

        if (options.IsBrowser)
        {
            RunBrowserMode(options, args);
            return;
        }

        RunDesktopMode(args);
    }

    /// <summary>Default mode: Kestrel on http://localhost:&lt;port&gt;, UI in the default browser, tray icon keeps the process alive.</summary>
    private static void RunBrowserMode(LaunchOptions options, string[] args)
    {
        WebApplication? app = null;
        string url = "";
        string? lastError = null;

        for (var port = options.Port; port < options.Port + LaunchOptions.BrowserPortSearchRange; port++)
        {
            var candidate = $"http://localhost:{port}";
            var attempt = BuildWebApp(args, candidate);
            try
            {
                attempt.StartAsync().GetAwaiter().GetResult();
                app = attempt;
                url = candidate;
                break;
            }
            catch (Exception ex)
            {
                lastError = ex.GetBaseException().Message;
                try { attempt.DisposeAsync().AsTask().GetAwaiter().GetResult(); } catch { }
            }
        }

        if (app is null)
        {
            MessageBox.Show(
                $"Nie udało się uruchomić lokalnego serwera na portach {options.Port}–{options.Port + LaunchOptions.BrowserPortSearchRange - 1}:\n{lastError}\n\nZamknij program zajmujący te porty lub uruchom WindowsPCOptimizer.exe z parametrem --port <inny_port>.",
                "Windows PC Optimizer", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        var db = app.Services.GetRequiredService<AppDatabase>();
        db.AddLog("Info", "App", $"Uruchomiono w trybie przeglądarki: {url}");
        if (!options.NoOpen) TrayHost.OpenInBrowser(url);

        using var host = new TrayHost(url, db);
        Application.Run(host);

        try { app.StopAsync(TimeSpan.FromSeconds(3)).GetAwaiter().GetResult(); } catch { }
        db.AddLog("Info", "App", "Zamknięto aplikację.");
        try { app.DisposeAsync().AsTask().GetAwaiter().GetResult(); } catch { }
    }

    /// <summary>Legacy native window (WebView2): WindowsPCOptimizer.exe --desktop</summary>
    private static void RunDesktopMode(string[] args)
    {
        var paths = new AppPaths();
        var db = new AppDatabase(paths.DatabasePath);
        var app = BuildWebApp(args);
        try
        {
            app.StartAsync().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Nie udało się uruchomić lokalnego serwera aplikacji:\n{ex.Message}", "Windows PC Optimizer", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        var url = app.Urls.FirstOrDefault() ?? "http://127.0.0.1:5099";
        using var form = new MainForm(url, paths, db);
        Application.Run(form);

        try { app.StopAsync(TimeSpan.FromSeconds(3)).GetAwaiter().GetResult(); } catch { }
        db.AddLog("Info", "App", "Zamknięto aplikację.");
        try { app.DisposeAsync().AsTask().GetAwaiter().GetResult(); } catch { }
    }

    /// <summary>
    /// When another instance already owns the single-instance mutex, probe the localhost ports for our own server
    /// (identified by /api/health) and open it in the default browser.
    /// </summary>
    private static bool TryOpenRunningInstance(int startPort, bool noOpen)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromMilliseconds(800) };
        for (var port = startPort; port < startPort + LaunchOptions.BrowserPortSearchRange; port++)
        {
            var candidate = $"http://localhost:{port}";
            try
            {
                var health = http.GetStringAsync($"{candidate}/api/health").GetAwaiter().GetResult();
                if (health.Contains($"\"app\":\"{AppIdentity}\"", StringComparison.Ordinal))
                {
                    if (!noOpen) TrayHost.OpenInBrowser(candidate);
                    return true;
                }
            }
            catch { /* port closed or belongs to another program */ }
        }
        return false;
    }

    private static async Task RunHeadlessAsync(LaunchOptions options)
    {
        var app = BuildWebApp(Array.Empty<string>(), $"http://127.0.0.1:{options.Port}");
        await app.RunAsync();
    }

    private static void ShowFatal(Exception? ex)
    {
        try
        {
            new AppPaths().ToString();
            MessageBox.Show($"Wystąpił nieoczekiwany błąd:\n{ex?.Message}\n\nSzczegóły zapisano w logach aplikacji.", "Windows PC Optimizer", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        catch { }
    }

    public static WebApplication BuildWebApp(string[] args, string? url = null)
    {
        var baseDir = AppContext.BaseDirectory;
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            ContentRootPath = baseDir,
            WebRootPath = Path.Combine(baseDir, "wwwroot"),
        });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls(url ?? "http://127.0.0.1:0");
        builder.Services.Configure<Microsoft.AspNetCore.Server.Kestrel.Core.KestrelServerOptions>(o => o.AddServerHeader = false);

        var paths = new AppPaths();
        var db = new AppDatabase(paths.DatabasePath);
        builder.Services.AddSingleton(paths);
        builder.Services.AddSingleton(db);
        builder.Services.AddSingleton<MetricsService>();
        builder.Services.AddSingleton<StartupService>();
        builder.Services.AddSingleton<TweakService>();
        builder.Services.AddSingleton<CleanerService>(sp => new CleanerService(db, () => db.GetSettings()));
        builder.Services.AddSingleton<PerformanceService>();
        builder.Services.AddSingleton<SystemInfoService>(sp => new SystemInfoService(
            sp.GetRequiredService<MetricsService>(), sp.GetRequiredService<StartupService>(),
            () => sp.GetRequiredService<CleanerService>().GetCachedScan(TimeSpan.FromMinutes(2)),
            () => sp.GetRequiredService<CleanerService>().ScanInBackground()));
        builder.Services.AddSingleton<DiagnosticsService>();
        builder.Services.AddSingleton<SettingsService>();
        builder.Services.AddSingleton<UndoService>();

        var app = builder.Build();
        app.UseDefaultFiles();
        app.UseStaticFiles(new StaticFileOptions
        {
            OnPrepareResponse = ctx =>
            {
                if (ctx.File.Name.Equals("index.html", StringComparison.OrdinalIgnoreCase))
                    ctx.Context.Response.Headers.CacheControl = "no-cache, no-store";
            },
        });
        app.MapApiEndpoints();
        app.MapFallbackToFile("index.html");

        // Warm the cleaner cache right after startup so the dashboard has real reclaimable-space figures quickly.
        var cleaner = app.Services.GetRequiredService<CleanerService>();
        _ = Task.Run(async () =>
        {
            await Task.Delay(1200).ConfigureAwait(false);
            cleaner.ScanInBackground();
        });
        return app;
    }
}
