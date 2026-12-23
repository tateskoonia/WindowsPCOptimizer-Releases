export function formatBytes(bytes: number | null | undefined, digits = 1): string {
  if (bytes === null || bytes === undefined || Number.isNaN(bytes)) return '—';
  const value = Math.max(0, bytes);
  if (value < 1024) return `${value} B`;
  const units = ['KB', 'MB', 'GB', 'TB'];
  let v = value / 1024;
  let i = 0;
  while (v >= 1024 && i < units.length - 1) { v /= 1024; i++; }
  return `${v.toFixed(v >= 100 ? 0 : digits)} ${units[i]}`;
}

export function formatSpeed(bytesPerSecond: number): string {
  const v = Math.max(0, bytesPerSecond);
  if (v < 1024) return `${v.toFixed(0)} B/s`;
  if (v < 1024 * 1024) return `${(v / 1024).toFixed(1)} KB/s`;
  return `${(v / 1048576).toFixed(2)} MB/s`;
}

export function formatUptime(seconds: number): string {
  const s = Math.max(0, Math.floor(seconds));
  const d = Math.floor(s / 86400);
  const h = Math.floor((s % 86400) / 3600);
  const m = Math.floor((s % 3600) / 60);
  if (d > 0) return `${d} d ${h} godz. ${m} min`;
  if (h > 0) return `${h} godz. ${m} min`;
  return `${m} min`;
}

export function formatDateTime(value: string | null | undefined): string {
  if (!value) return '—';
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return '—';
  return date.toLocaleString('pl-PL', { year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', second: '2-digit' });
}

export function formatTime(value: string | Date): string {
  const date = typeof value === 'string' ? new Date(value) : value;
  return date.toLocaleTimeString('pl-PL', { hour: '2-digit', minute: '2-digit', second: '2-digit' });
}

export function formatNumber(value: number, digits = 0): string {
  return value.toLocaleString('pl-PL', { minimumFractionDigits: digits, maximumFractionDigits: digits });
}

export function truncateMiddle(text: string, max = 56): string {
  if (text.length <= max) return text;
  const half = Math.floor((max - 1) / 2);
  return `${text.slice(0, half)}…${text.slice(-half)}`;
}

export function severityTone(severity: string): 'good' | 'warn' | 'bad' | 'info' | 'muted' {
  switch (severity) {
    case 'high': case 'error': return 'bad';
    case 'medium': case 'warning': return 'warn';
    case 'low': case 'ok': return 'good';
    case 'info': return 'info';
    default: return 'muted';
  }
}

export const severityLabel: Record<string, string> = {
  high: 'Wysoki priorytet', medium: 'Średni priorytet', low: 'Niski priorytet', info: 'Informacja',
  ok: 'OK', warning: 'Ostrzeżenie', error: 'Błąd', unavailable: 'Niedostępne', running: 'W trakcie', completed: 'Zakończono', failed: 'Błąd',
};
