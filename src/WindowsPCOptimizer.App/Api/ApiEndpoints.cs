using System.ComponentModel;
using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using WindowsPCOptimizer.Core.Data;
using WindowsPCOptimizer.Core.Infrastructure;
using WindowsPCOptimizer.Core.Models;
using WindowsPCOptimizer.Core.Services;

namespace WindowsPCOptimizer.App.Api;

public static class ApiEndpoints
{
    public static void MapApiEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/app/info", (AppPaths paths, AppDatabase db) =>
        {
            var machine = WmiHelper.GetMachineInfo();
            return Results.Ok(new
            {
                version = SettingsService.GetCurrentVersion(),
                isElevated = NativeMethods.IsElevated(),
                dataDir = paths.DataDir,
                databasePath = paths.DatabasePath,
                osName = machine.OsName,
                osVersion = machine.OsVersion,
                machineName = machine.MachineName,
                processArchitecture = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString(),
                framework = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
            });
        });

        api.MapPost("/app/elevate", () =>
        {
            if (NativeMethods.IsElevated()) return Results.Ok(new ApiMessage(true, "Program działa już z uprawnieniami administratora."));
            try
            {
                var exe = Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(exe)) return Results.BadRequest(new ApiMessage(false, "Nie można ustalić ścieżki programu."));
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, Verb = "runas", Arguments = LaunchOptions.BuildElevatedArguments(Environment.GetCommandLineArgs()) });
                _ = Task.Delay(600).ContinueWith(_ =>
                {
                    try { Environment.Exit(0); } catch { }
                });
                return Results.Ok(new ApiMessage(true, "Uruchamianie nowej instancji z uprawnieniami administratora..."));
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                return Results.BadRequest(new ApiMessage(false, "Anulowano podniesienie uprawnień (UAC)."));
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new ApiMessage(false, $"Nie udało się uruchomić jako administrator: {ex.Message}"));
            }
        });

        // ---------------- Dashboard / Monitor ----------------

        api.MapGet("/overview", (SystemInfoService svc) => Safe(() => Results.Ok(svc.GetOverview())));

        api.MapGet("/monitor/snapshot", (MetricsService svc) => Safe(() => Results.Ok(svc.GetSnapshot())));

        api.MapGet("/processes", (MetricsService svc) =>
        {
            var list = svc.GetProcesses().OrderByDescending(p => p.WorkingSetMb).ToList();
            return Results.Ok(list);
        });

        api.MapPost("/processes/kill", (KillProcessRequest req, PerformanceService svc) =>
        {
            var result = svc.TerminateProcess(req.Pid, req.ExpectedName, req.Confirmed);
            return Results.Ok(result);
        });

        // ---------------- Cleaner ----------------

        api.MapPost("/cleaner/scan", (HttpRequest http, CleanerService svc) =>
        {
            var force = http.Query["force"].ToString() is "true" or "1";
            return Safe(() => Results.Ok(svc.Scan(force)));
        });

        api.MapPost("/cleaner/clean", (CleanRequest req, CleanerService svc) =>
            Safe(() => Results.Ok(svc.Clean(req, req.Confirmed))));

        api.MapGet("/cleaner/disk-usage", (string? root, CleanerService svc) =>
        {
            var target = string.IsNullOrWhiteSpace(root) ? Path.GetPathRoot(AppPaths.WindowsDir) ?? "C:\\" : root!;
            return Safe(() => Results.Ok(svc.GetDiskUsage(target)));
        });

        // ---------------- Startup ----------------

        api.MapGet("/startup", (StartupService svc) => Safe(() => Results.Ok(svc.GetItems())));

        api.MapPost("/startup/{id}/toggle", (string id, ToggleStartupRequest req, StartupService svc) =>
            Safe(() => Results.Ok(svc.SetEnabled(id, req.Enabled))));

        api.MapPost("/startup/{id}/restore", (string id, StartupService svc) =>
            Safe(() => Results.Ok(svc.Restore(id))));

        // ---------------- Performance ----------------

        api.MapGet("/performance/analysis", (PerformanceService svc) => Safe(() => Results.Ok(svc.Analyze())));

        api.MapPost("/performance/kill", (KillProcessRequest req, PerformanceService svc) =>
            Results.Ok(svc.TerminateProcess(req.Pid, req.ExpectedName, req.Confirmed)));

        // ---------------- Tweaks ----------------

        api.MapGet("/tweaks", (TweakService svc) => Safe(() => Results.Ok(svc.GetTweaks())));

        api.MapPost("/tweaks/{id}/apply", (string id, TweakService svc) => Safe(() => Results.Ok(svc.Apply(id))));

        api.MapPost("/tweaks/{id}/revert", (string id, TweakService svc) => Safe(() => Results.Ok(svc.Revert(id))));

        // ---------------- Diagnostics ----------------

        api.MapGet("/diagnostics/catalog", (DiagnosticsService svc) =>
        {
            var catalog = DiagnosticsService.CheckCatalog.Select(c => new
            {
                id = c.Id, name = c.Name, description = c.Description, isLong = c.IsLong, requiresAdmin = c.RequiresAdmin,
            }).ToList();
            return Results.Ok(new { catalog, recentJobs = svc.GetRecentJobs(), hasResults = svc.HasResults });
        });

        api.MapPost("/diagnostics/run/{checkId}", (string checkId, DiagnosticsService svc) =>
            Safe(() => Results.Ok(svc.StartJob(checkId))));

        api.MapPost("/diagnostics/run-all", (DiagnosticsService svc) =>
            Safe(() => Results.Ok(DiagnosticsService.CheckCatalog.Select(c => svc.StartJob(c.Id)).ToList())));

        api.MapGet("/diagnostics/jobs/{jobId}", (string jobId, DiagnosticsService svc) =>
        {
            var job = svc.GetJob(jobId);
            return job is null ? Results.NotFound(new ApiMessage(false, "Nie znaleziono zadania diagnostycznego.")) : Results.Ok(job);
        });

        api.MapGet("/diagnostics/jobs", (DiagnosticsService svc) => Results.Ok(svc.GetRecentJobs()));

        api.MapPost("/diagnostics/reports", (DiagnosticsService svc) =>
        {
            try { return Results.Ok(svc.SaveCurrentReport()); }
            catch (InvalidOperationException ex) { return Results.BadRequest(new ApiMessage(false, ex.Message)); }
        });

        api.MapGet("/diagnostics/reports", (DiagnosticsService svc) => Results.Ok(svc.GetReports()));

        // ---------------- Settings / history / logs ----------------

        api.MapGet("/settings", (SettingsService svc) => Results.Ok(svc.Get()));

        api.MapPut("/settings", (AppSettings settings, SettingsService svc) => Safe(() => Results.Ok(svc.Update(settings))));

        api.MapGet("/history", (int? limit, AppDatabase db) => Results.Ok(db.GetHistory(limit ?? 200)));

        api.MapPost("/history/{id:long}/undo", (long id, UndoService svc) => Results.Ok(svc.UndoHistoryEntry(id)));

        api.MapGet("/logs", (int? limit, string? level, string? source, AppDatabase db) =>
        {
            var lvl = string.IsNullOrWhiteSpace(level) || level.Equals("all", StringComparison.OrdinalIgnoreCase) ? null : level;
            var src = string.IsNullOrWhiteSpace(source) || source.Equals("all", StringComparison.OrdinalIgnoreCase) ? null : source;
            return Results.Ok(db.GetLogs(limit ?? 300, lvl, src));
        });

        api.MapPost("/settings/backup", (SettingsService svc) => Safe(() => Results.Ok(svc.CreateBackup())));

        api.MapGet("/settings/backups", (SettingsService svc) => Results.Ok(svc.ListBackups()));

        api.MapPost("/settings/restore", (SettingsRestoreRequest req, SettingsService svc) =>
            Results.Ok(svc.RestoreBackup(req.FileName, req.Confirmed)));

        api.MapPost("/updates/check", async (SettingsService svc) => await svc.CheckForUpdatesAsync());

        // "app" lets a second launch of the exe recognise our own server on localhost (see Program.TryOpenRunningInstance).
        api.MapGet("/health", () => Results.Ok(new { status = "ok", app = "WindowsPCOptimizer", time = DateTime.Now }));
    }

    private static IResult Safe(Func<IResult> action)
    {
        try { return action(); }
        catch (Exception ex)
        {
            return Results.Json(new ApiMessage(false, ex.Message), statusCode: 500);
        }
    }
}
