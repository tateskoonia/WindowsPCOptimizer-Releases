namespace WindowsPCOptimizer.Core.Models;

public record CpuInfo(string Name, int LogicalCores, int PhysicalCores, double MaxClockMhz, double CurrentLoadPercent);

public record MemoryInfo(ulong TotalBytes, ulong AvailableBytes, ulong UsedBytes, double UsedPercent, ulong CommitTotalBytes, ulong CommitLimitBytes, ulong CachedBytes);

public record GpuInfo(string Name, double? UtilizationPercent, ulong? AdapterMemoryUsedBytes, ulong? AdapterMemoryTotalBytes, string? DriverVersion);

public record DiskInfo(string Mount, string Label, string FileSystem, string DriveType, ulong TotalBytes, ulong FreeBytes, double UsedPercent);

public record TemperatureInfo(string Sensor, double Celsius);

public record QuickAction(
    string Id,
    string Title,
    string Description,
    string Severity,
    string? ActionType,
    string? Target,
    string Navigation);

public record SystemOverview(
    double HealthScore,
    string HealthLabel,
    string HealthSummary,
    CpuInfo Cpu,
    MemoryInfo Memory,
    IReadOnlyList<GpuInfo> Gpus,
    IReadOnlyList<DiskInfo> Disks,
    IReadOnlyList<TemperatureInfo> Temperatures,
    string TemperatureStatus,
    long UptimeSeconds,
    DateTime BootTime,
    IReadOnlyList<QuickAction> Recommendations,
    string MachineName,
    string OsName,
    string OsVersion,
    bool IsElevated,
    DateTime CollectedAt);

public record ProcessSample(
    int Id,
    string Name,
    string? Path,
    string? Company,
    double CpuPercent,
    double WorkingSetMb,
    double PrivateMemoryMb,
    DateTime? StartTime,
    string Priority,
    int ThreadCount,
    bool IsCritical,
    bool CanTerminate);

public record NetworkAdapterSample(string Name, string Description, double DownloadBps, double UploadBps, long TotalReceived, long TotalSent);

public record MonitorSnapshot(
    DateTime Timestamp,
    double CpuPercent,
    IReadOnlyList<double> PerCorePercent,
    MemoryInfo Memory,
    IReadOnlyList<GpuInfo> Gpus,
    IReadOnlyList<DiskInfo> Disks,
    double DiskReadBps,
    double DiskWriteBps,
    IReadOnlyList<NetworkAdapterSample> NetworkAdapters,
    double NetworkDownloadBps,
    double NetworkUploadBps,
    IReadOnlyList<ProcessSample> TopProcesses,
    int ProcessCount);

public record KillProcessRequest(int Pid, string? ExpectedName, bool Confirmed);
public record ProcessActionResult(bool Success, string Message, int? Pid = null);

public record CleanupItem(string Path, long SizeBytes, DateTime? LastModified, bool IsDirectory, string? Note);

public record CleanupCategory(
    string Id,
    string Name,
    string Description,
    string SafetyNote,
    long TotalBytes,
    int ItemCount,
    bool RequiresAdmin,
    bool SelectedByDefault,
    bool CanDelete,
    string? UnavailableReason,
    IReadOnlyList<CleanupItem> Items);

public record CleanerScanResult(DateTime ScannedAt, long TotalReclaimableBytes, IReadOnlyList<CleanupCategory> Categories);

public record CleanRequest(IReadOnlyList<string> CategoryIds, bool Confirmed);

public record CleanCategoryResult(string CategoryId, string Name, long BytesFreed, int FilesDeleted, int Skipped, IReadOnlyList<string> Errors);

public record CleanResult(bool Success, long TotalBytesFreed, int TotalFilesDeleted, IReadOnlyList<CleanCategoryResult> Categories, string Message);

public record DiskUsageEntry(string Name, string Path, long SizeBytes, bool IsDirectory);

public record DiskUsageResult(string Root, long TotalBytes, long FreeBytes, long UsedBytes, IReadOnlyList<DiskUsageEntry> TopLevelEntries, string? Error);

public record StartupItem(
    string Id,
    string Name,
    string Command,
    string? ExecutablePath,
    string? Publisher,
    string Location,
    string Source,
    string Scope,
    bool Enabled,
    bool CanToggle,
    bool RequiresAdmin,
    string? DisableReason,
    string? FileMissing,
    bool HasBackup);

public record ToggleStartupRequest(bool Enabled);
public record StartupToggleResult(bool Success, string Message, StartupItem? Item = null);

public record Recommendation(
    string Id,
    string Title,
    string Description,
    string Severity,
    string Category,
    string? ActionType,
    string? Target,
    string Impact);

public record PerformanceAnalysis(
    DateTime AnalyzedAt,
    double CpuPercent,
    double MemoryUsedPercent,
    ulong CommitUsedBytes,
    ulong CommitLimitBytes,
    int ProcessCount,
    int StartupEnabledCount,
    IReadOnlyList<ProcessSample> TopCpuProcesses,
    IReadOnlyList<ProcessSample> TopMemoryProcesses,
    IReadOnlyList<Recommendation> Recommendations,
    string Summary);

public record TweakDefinition(
    string Id,
    string Name,
    string Description,
    string Category,
    string RiskLevel,
    string WhatItDoes,
    bool RequiresAdmin,
    bool CanApply,
    bool CanRevert,
    string State,
    string StateDetail);

public record TweakApplyResult(bool Success, string Message, TweakDefinition? Tweak = null);

public record DiagnosticCheck(
    string Id,
    string Name,
    string Description,
    string Status,
    string Summary,
    IReadOnlyList<string> Details,
    IReadOnlyList<string> Recommendations,
    DateTime CompletedAt,
    bool RequiresAdmin);

public record DiagnosticJob(
    string Id,
    string CheckId,
    string Status,
    int ProgressPercent,
    string? Message,
    DiagnosticCheck? Result,
    DateTime StartedAt,
    DateTime? CompletedAt,
    string? Error);

public record DiagnosticReport(
    long Id,
    DateTime CreatedAt,
    double HealthScore,
    string Summary,
    IReadOnlyList<DiagnosticCheck> Checks);

public record HistoryEntry(
    long Id,
    DateTime Timestamp,
    string Category,
    string Action,
    string Target,
    string Details,
    string Status,
    bool Undoable,
    bool Undone);

public record LogEntry(long Id, DateTime Timestamp, string Level, string Source, string Message);

public record AppSettings(
    string Theme,
    bool MinimizeToTray,
    bool ConfirmDestructiveActions,
    int MonitorRefreshIntervalMs,
    bool IncludeWindowsTempInCleanup,
    int CleanupMinAgeHours,
    string UpdateFeedUrl,
    bool TelemetryEnabled,
    bool StartMinimized,
    DateTime? LastCleanupAt,
    DateTime? LastUpdateCheckAt,
    string? LatestKnownVersion);

public record UpdateInfo(string CurrentVersion, string? LatestVersion, bool UpdateAvailable, string Message, string? DownloadUrl, string? ReleaseNotes, DateTime CheckedAt);

public record SettingsBackupInfo(string FileName, string FullPath, long SizeBytes, DateTime CreatedAt);

public record SettingsRestoreRequest(string FileName, bool Confirmed);

public record ApiMessage(bool Success, string Message);
