export interface AppInfo {
  version: string;
  isElevated: boolean;
  dataDir: string;
  databasePath: string;
  osName: string;
  osVersion: string;
  machineName: string;
  processArchitecture: string;
  framework: string;
}

export interface CpuInfo {
  name: string;
  logicalCores: number;
  physicalCores: number;
  maxClockMhz: number;
  currentLoadPercent: number;
}

export interface MemoryInfo {
  totalBytes: number;
  availableBytes: number;
  usedBytes: number;
  usedPercent: number;
  commitTotalBytes: number;
  commitLimitBytes: number;
  cachedBytes: number;
}

export interface GpuInfo {
  name: string;
  utilizationPercent: number | null;
  adapterMemoryUsedBytes: number | null;
  adapterMemoryTotalBytes: number | null;
  driverVersion: string | null;
}

export interface DiskInfo {
  mount: string;
  label: string;
  fileSystem: string;
  driveType: string;
  totalBytes: number;
  freeBytes: number;
  usedPercent: number;
}

export interface TemperatureInfo {
  sensor: string;
  celsius: number;
}

export interface QuickAction {
  id: string;
  title: string;
  description: string;
  severity: 'low' | 'medium' | 'high' | string;
  actionType: string | null;
  target: string | null;
  navigation: string;
}

export interface SystemOverview {
  healthScore: number;
  healthLabel: string;
  healthSummary: string;
  cpu: CpuInfo;
  memory: MemoryInfo;
  gpus: GpuInfo[];
  disks: DiskInfo[];
  temperatures: TemperatureInfo[];
  temperatureStatus: string;
  uptimeSeconds: number;
  bootTime: string;
  recommendations: QuickAction[];
  machineName: string;
  osName: string;
  osVersion: string;
  isElevated: boolean;
  collectedAt: string;
}

export interface ProcessSample {
  id: number;
  name: string;
  path: string | null;
  company: string | null;
  cpuPercent: number;
  workingSetMb: number;
  privateMemoryMb: number;
  startTime: string | null;
  priority: string;
  threadCount: number;
  isCritical: boolean;
  canTerminate: boolean;
}

export interface NetworkAdapterSample {
  name: string;
  description: string;
  downloadBps: number;
  uploadBps: number;
  totalReceived: number;
  totalSent: number;
}

export interface MonitorSnapshot {
  timestamp: string;
  cpuPercent: number;
  perCorePercent: number[];
  memory: MemoryInfo;
  gpus: GpuInfo[];
  disks: DiskInfo[];
  diskReadBps: number;
  diskWriteBps: number;
  networkAdapters: NetworkAdapterSample[];
  networkDownloadBps: number;
  networkUploadBps: number;
  topProcesses: ProcessSample[];
  processCount: number;
}

export interface CleanupItem {
  path: string;
  sizeBytes: number;
  lastModified: string | null;
  isDirectory: boolean;
  note: string | null;
}

export interface CleanupCategory {
  id: string;
  name: string;
  description: string;
  safetyNote: string;
  totalBytes: number;
  itemCount: number;
  requiresAdmin: boolean;
  selectedByDefault: boolean;
  canDelete: boolean;
  unavailableReason: string | null;
  items: CleanupItem[];
}

export interface CleanerScanResult {
  scannedAt: string;
  totalReclaimableBytes: number;
  categories: CleanupCategory[];
}

export interface CleanCategoryResult {
  categoryId: string;
  name: string;
  bytesFreed: number;
  filesDeleted: number;
  skipped: number;
  errors: string[];
}

export interface CleanRequest {
  categoryIds: string[];
  confirmed: boolean;
}

export interface CleanResult {
  success: boolean;
  totalBytesFreed: number;
  totalFilesDeleted: number;
  categories: CleanCategoryResult[];
  message: string;
}

export interface DiskUsageEntry {
  name: string;
  path: string;
  sizeBytes: number;
  isDirectory: boolean;
}

export interface DiskUsageResult {
  root: string;
  totalBytes: number;
  freeBytes: number;
  usedBytes: number;
  topLevelEntries: DiskUsageEntry[];
  error: string | null;
}

export interface StartupItem {
  id: string;
  name: string;
  command: string;
  executablePath: string | null;
  publisher: string | null;
  location: string;
  source: string;
  scope: string;
  enabled: boolean;
  canToggle: boolean;
  requiresAdmin: boolean;
  disableReason: string | null;
  fileMissing: string | null;
  hasBackup: boolean;
}

export interface ApiMessage {
  success: boolean;
  message: string;
}

export interface ProcessActionResult {
  success: boolean;
  message: string;
  pid: number | null;
}

export interface StartupToggleResult extends ApiMessage {
  item: StartupItem | null;
}

export interface Recommendation {
  id: string;
  title: string;
  description: string;
  severity: 'low' | 'medium' | 'high' | string;
  category: string;
  actionType: string | null;
  target: string | null;
  impact: string;
}

export interface PerformanceAnalysis {
  analyzedAt: string;
  cpuPercent: number;
  memoryUsedPercent: number;
  commitUsedBytes: number;
  commitLimitBytes: number;
  processCount: number;
  startupEnabledCount: number;
  topCpuProcesses: ProcessSample[];
  topMemoryProcesses: ProcessSample[];
  recommendations: Recommendation[];
  summary: string;
}

export interface TweakDefinition {
  id: string;
  name: string;
  description: string;
  category: string;
  riskLevel: string;
  whatItDoes: string;
  requiresAdmin: boolean;
  canApply: boolean;
  canRevert: boolean;
  state: 'applied' | 'not-applied' | string;
  stateDetail: string;
}

export interface TweakApplyResult extends ApiMessage {
  tweak: TweakDefinition | null;
}

export interface DiagnosticCatalogEntry {
  id: string;
  name: string;
  description: string;
  isLong: boolean;
  requiresAdmin: boolean;
}

export interface DiagnosticCheck {
  id: string;
  name: string;
  description: string;
  status: 'ok' | 'info' | 'warning' | 'error' | 'unavailable' | string;
  summary: string;
  details: string[];
  recommendations: string[];
  completedAt: string;
  requiresAdmin: boolean;
}

export interface DiagnosticJob {
  id: string;
  checkId: string;
  status: 'running' | 'completed' | 'failed' | string;
  progressPercent: number;
  message: string | null;
  result: DiagnosticCheck | null;
  startedAt: string;
  completedAt: string | null;
  error: string | null;
}

export interface DiagnosticReport {
  id: number;
  createdAt: string;
  healthScore: number;
  summary: string;
  checks: DiagnosticCheck[];
}

export interface DiagnosticCatalog {
  catalog: DiagnosticCatalogEntry[];
  recentJobs: DiagnosticJob[];
  hasResults: boolean;
}

export interface HistoryEntry {
  id: number;
  timestamp: string;
  category: string;
  action: string;
  target: string;
  details: string;
  status: string;
  undoable: boolean;
  undone: boolean;
}

export interface LogEntry {
  id: number;
  timestamp: string;
  level: string;
  source: string;
  message: string;
}

export interface AppSettings {
  theme: string;
  minimizeToTray: boolean;
  confirmDestructiveActions: boolean;
  monitorRefreshIntervalMs: number;
  includeWindowsTempInCleanup: boolean;
  cleanupMinAgeHours: number;
  updateFeedUrl: string;
  telemetryEnabled: boolean;
  startMinimized: boolean;
  lastCleanupAt: string | null;
  lastUpdateCheckAt: string | null;
  latestKnownVersion: string | null;
}

export interface UpdateInfo {
  currentVersion: string;
  latestVersion: string | null;
  updateAvailable: boolean;
  message: string;
  downloadUrl: string | null;
  releaseNotes: string | null;
  checkedAt: string;
}

export interface SettingsBackupInfo {
  fileName: string;
  fullPath: string;
  sizeBytes: number;
  createdAt: string;
}
