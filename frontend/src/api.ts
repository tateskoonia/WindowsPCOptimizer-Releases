import type {
  ApiMessage, AppInfo, AppSettings, CleanRequest, CleanResult, CleanerScanResult, DiagnosticCatalog, DiagnosticJob,
  DiagnosticReport, DiskUsageResult, HistoryEntry, LogEntry, MonitorSnapshot, PerformanceAnalysis, ProcessActionResult,
  ProcessSample, SettingsBackupInfo, StartupItem, StartupToggleResult, SystemOverview, TweakApplyResult, TweakDefinition,
  UpdateInfo,
} from './types';

export class ApiError extends Error {
  status: number;
  constructor(message: string, status: number) {
    super(message);
    this.status = status;
  }
}

async function request<T>(path: string, init?: RequestInit): Promise<T> {
  let response: Response;
  try {
    response = await fetch(path, {
      ...init,
      headers: { 'Content-Type': 'application/json', ...(init?.headers ?? {}) },
    });
  } catch {
    throw new ApiError('Brak połączenia z lokalnym serwerem aplikacji. Sprawdź, czy program nadal działa.', 0);
  }

  const text = await response.text();
  let data: unknown = null;
  if (text) {
    try { data = JSON.parse(text); } catch { data = null; }
  }
  if (!response.ok) {
    const msg = data && typeof data === 'object' && 'message' in data ? String((data as { message: unknown }).message) : `Błąd serwera (${response.status}).`;
    throw new ApiError(msg, response.status);
  }
  return data as T;
}

const get = <T>(path: string) => request<T>(path);
const post = <T>(path: string, body?: unknown) => request<T>(path, { method: 'POST', body: body === undefined ? undefined : JSON.stringify(body) });

export const api = {
  info: () => get<AppInfo>('/api/app/info'),
  elevate: () => post<ApiMessage>('/api/app/elevate'),

  overview: () => get<SystemOverview>('/api/overview'),
  snapshot: () => get<MonitorSnapshot>('/api/monitor/snapshot'),
  processes: () => get<ProcessSample[]>('/api/processes'),
  killProcess: (pid: number, expectedName: string | null, confirmed: boolean) =>
    post<ProcessActionResult>('/api/processes/kill', { pid, expectedName, confirmed }).catch(async (err) => {
      // legacy endpoint is the same handler; nothing else to do
      throw err;
    }),

  cleanerScan: (force = false) => post<CleanerScanResult>(`/api/cleaner/scan${force ? '?force=true' : ''}`),
  cleanerClean: (req: CleanRequest) => post<CleanResult>('/api/cleaner/clean', req),
  diskUsage: (root: string) => get<DiskUsageResult>(`/api/cleaner/disk-usage?root=${encodeURIComponent(root)}`),

  startup: () => get<StartupItem[]>('/api/startup'),
  toggleStartup: (id: string, enabled: boolean) => post<StartupToggleResult>(`/api/startup/${encodeURIComponent(id)}/toggle`, { enabled }),
  restoreStartup: (id: string) => post<StartupToggleResult>(`/api/startup/${encodeURIComponent(id)}/restore`),

  performanceAnalysis: () => get<PerformanceAnalysis>('/api/performance/analysis'),
  performanceKill: (pid: number, expectedName: string | null, confirmed: boolean) =>
    post<ProcessActionResult>('/api/performance/kill', { pid, expectedName, confirmed }),

  tweaks: () => get<TweakDefinition[]>('/api/tweaks'),
  applyTweak: (id: string) => post<TweakApplyResult>(`/api/tweaks/${encodeURIComponent(id)}/apply`),
  revertTweak: (id: string) => post<TweakApplyResult>(`/api/tweaks/${encodeURIComponent(id)}/revert`),

  diagnosticsCatalog: () => get<DiagnosticCatalog>('/api/diagnostics/catalog'),
  runDiagnostic: (id: string) => post<DiagnosticJob>(`/api/diagnostics/run/${encodeURIComponent(id)}`),
  runAllDiagnostics: () => post<DiagnosticJob[]>('/api/diagnostics/run-all'),
  diagnosticJob: (id: string) => get<DiagnosticJob>(`/api/diagnostics/jobs/${encodeURIComponent(id)}`),
  saveDiagnosticReport: () => post<DiagnosticReport>('/api/diagnostics/reports'),
  diagnosticReports: () => get<DiagnosticReport[]>('/api/diagnostics/reports'),

  settings: () => get<AppSettings>('/api/settings'),
  updateSettings: (settings: AppSettings) => request<AppSettings>('/api/settings', { method: 'PUT', body: JSON.stringify(settings) }),
  history: (limit = 200) => get<HistoryEntry[]>(`/api/history?limit=${limit}`),
  undoHistory: (id: number) => post<ApiMessage>(`/api/history/${id}/undo`),
  logs: (limit = 300, level = '', source = '') => {
    const params = new URLSearchParams({ limit: String(limit) });
    if (level) params.set('level', level);
    if (source) params.set('source', source);
    return get<LogEntry[]>(`/api/logs?${params.toString()}`);
  },
  backupSettings: () => post<SettingsBackupInfo>('/api/settings/backup'),
  settingsBackups: () => get<SettingsBackupInfo[]>('/api/settings/backups'),
  restoreSettingsBackup: (fileName: string, confirmed: boolean) => post<ApiMessage>('/api/settings/restore', { fileName, confirmed }),
  checkUpdates: () => post<UpdateInfo>('/api/updates/check'),
};
