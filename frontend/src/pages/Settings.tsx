import { useCallback, useEffect, useState } from 'react';
import {
  Archive, CheckCircle2, Clock, Download, FileClock, FileText, History, Info, RefreshCw, RotateCcw, Save, Settings as SettingsIcon,
  ShieldCheck, Undo2, UploadCloud, XCircle,
} from 'lucide-react';
import { api } from '../api';
import type { AppInfo, AppSettings, HistoryEntry, LogEntry, SettingsBackupInfo, UpdateInfo } from '../types';
import { Badge, Card, ConfirmDialog, LoadingBlock, SectionTitle, Spinner, Toggle, useToast, type Tone } from '../ui';
import { formatBytes, formatDateTime, truncateMiddle } from '../format';

type Tab = 'general' | 'history' | 'logs' | 'backups' | 'updates';

const tabs: { id: Tab; label: string; icon: typeof SettingsIcon }[] = [
  { id: 'general', label: 'Ogólne', icon: SettingsIcon },
  { id: 'history', label: 'Historia operacji', icon: History },
  { id: 'logs', label: 'Logi', icon: FileText },
  { id: 'backups', label: 'Kopie ustawień', icon: Archive },
  { id: 'updates', label: 'Aktualizacje', icon: Download },
];

const categoryLabel: Record<string, string> = {
  cleaner: 'Czyszczenie', startup: 'Autostart', tweaks: 'Ustawienia Windows', performance: 'Wydajność', diagnostics: 'Diagnostyka', settings: 'Ustawienia aplikacji',
};

function statusTone(status: string): Tone {
  if (status === 'success') return 'good';
  if (status === 'warning') return 'warn';
  if (status === 'error') return 'bad';
  return 'info';
}

function levelTone(level: string): Tone {
  if (level === 'Error') return 'bad';
  if (level === 'Warning') return 'warn';
  return 'info';
}

export default function Settings() {
  const [tab, setTab] = useState<Tab>('general');
  return (
    <div className="space-y-5">
      <div className="flex items-center gap-1 rounded-2xl bg-panel/90 border border-edge p-1.5 w-fit max-w-full overflow-x-auto">
        {tabs.map((t) => {
          const Icon = t.icon;
          return (
            <button key={t.id} onClick={() => setTab(t.id)}
              className={`inline-flex items-center gap-2 px-4 py-2 rounded-xl text-sm font-medium whitespace-nowrap transition-all ${tab === t.id ? 'bg-cyan-400/15 text-cyan-200 shadow-[inset_0_0_0_1px_rgba(34,211,238,0.2)]' : 'text-slate-400 hover:text-slate-100 hover:bg-white/[0.04]'}`}>
              <Icon size={15} />{t.label}
            </button>
          );
        })}
      </div>
      {tab === 'general' && <GeneralTab />}
      {tab === 'history' && <HistoryTab />}
      {tab === 'logs' && <LogsTab />}
      {tab === 'backups' && <BackupsTab />}
      {tab === 'updates' && <UpdatesTab />}
    </div>
  );
}

// ------------------------- General -------------------------

function GeneralTab() {
  const [settings, setSettings] = useState<AppSettings | null>(null);
  const [info, setInfo] = useState<AppInfo | null>(null);
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [dirty, setDirty] = useState(false);
  const toast = useToast();

  useEffect(() => {
    Promise.all([api.settings(), api.info()]).then(([s, i]) => { setSettings(s); setInfo(i); })
      .catch((err) => toast.push('error', 'Nie udało się wczytać ustawień', err instanceof Error ? err.message : undefined))
      .finally(() => setLoading(false));
  }, [toast]);

  const update = <K extends keyof AppSettings>(key: K, value: AppSettings[K]) => {
    setSettings((prev) => (prev ? { ...prev, [key]: value } : prev));
    setDirty(true);
  };

  const save = async () => {
    if (!settings) return;
    setSaving(true);
    try {
      const saved = await api.updateSettings(settings);
      setSettings(saved);
      setDirty(false);
      toast.push('success', 'Ustawienia zapisane', 'Zmiany zostały zastosowane.');
    } catch (err) {
      toast.push('error', 'Nie udało się zapisać ustawień', err instanceof Error ? err.message : undefined);
    } finally {
      setSaving(false);
    }
  };

  if (loading || !settings) return <LoadingBlock label="Wczytywanie ustawień..." />;

  return (
    <div className="grid grid-cols-1 xl:grid-cols-3 gap-5">
      <div className="xl:col-span-2 space-y-5">
        <Card className="p-5">
          <SectionTitle icon={SettingsIcon} title="Konfiguracja programu" subtitle="Preferencje zapisywane w lokalnej bazie danych SQLite" />
          <div className="space-y-5">
            <div className="flex items-start justify-between gap-4">
              <div><div className="text-sm font-medium text-slate-100">Potwierdzaj operacje destrukcyjne</div><p className="text-xs text-muted mt-1 leading-relaxed">Wyświetlaj okno potwierdzenia przed czyszczeniem plików, zakończeniem procesu i zmianą ustawień. Ze względów bezpieczeństwa backend zawsze wymaga potwierdzenia — ta opcja steruje dodatkowym przypomnieniem w interfejsie.</p></div>
              <Toggle checked={settings.confirmDestructiveActions} onChange={(v) => update('confirmDestructiveActions', v)} label="Potwierdzaj operacje destrukcyjne" />
            </div>
            <div className="divider !my-1" />
            <div>
              <label className="label">Częstotliwość odświeżania monitora</label>
              <select className="select max-w-xs" value={settings.monitorRefreshIntervalMs} onChange={(e) => update('monitorRefreshIntervalMs', Number(e.target.value))}>
                {[[750, '0,75 s (bardzo często)'], [1000, '1 s'], [1500, '1,5 s (domyślnie)'], [2000, '2 s'], [3000, '3 s'], [5000, '5 s (oszczędnie)']].map(([v, l]) => <option key={v} value={v}>{l}</option>)}
              </select>
              <p className="text-[11px] text-slate-500 mt-2">Krótszy interwał daje płynniejsze wykresy, ale częściej odpytuje liczniki systemowe.</p>
            </div>
            <div className="divider !my-1" />
            <div className="flex items-start justify-between gap-4">
              <div><div className="text-sm font-medium text-slate-100">Uwzględniaj C:\Windows\Temp w czyszczeniu</div><p className="text-xs text-muted mt-1 leading-relaxed">Dodatkowa kategoria plików tymczasowych systemu. Część plików może wymagać uprawnień administratora.</p></div>
              <Toggle checked={settings.includeWindowsTempInCleanup} onChange={(v) => update('includeWindowsTempInCleanup', v)} label="Uwzględniaj C:\Windows\Temp" />
            </div>
            <div className="divider !my-1" />
            <div>
              <label className="label">Minimalny wiek plików tymczasowych przeznaczonych do usunięcia</label>
              <select className="select max-w-xs" value={settings.cleanupMinAgeHours} onChange={(e) => update('cleanupMinAgeHours', Number(e.target.value))}>
                {[[0, 'Wszystkie pliki (bez filtra wieku)'], [1, 'Starsze niż 1 godzina'], [24, 'Starsze niż 24 godziny'], [72, 'Starsze niż 3 dni'], [168, 'Starsze niż 7 dni']].map(([v, l]) => <option key={v} value={v}>{l}</option>)}
              </select>
              <p className="text-[11px] text-slate-500 mt-2">Filtr wieku dotyczy kategorii folderów tymczasowych, cache przeglądarek, cache shaderów i zrzutów awarii. Kosz i pobrane aktualizacje nie są filtrowane.</p>
            </div>
            <div className="divider !my-1" />
            <div className="flex items-start justify-between gap-4">
              <div><div className="text-sm font-medium text-slate-100">Minimalizuj do zasobnika systemowego</div><p className="text-xs text-muted mt-1 leading-relaxed">Po zwinięciu okna program pozostanie w zasobniku przy zegarze. Kliknij dwukrotnie ikonę, aby przywrócić okno.</p></div>
              <Toggle checked={settings.minimizeToTray} onChange={(v) => update('minimizeToTray', v)} label="Minimalizuj do zasobnika" />
            </div>
            <div className="divider !my-1" />
            <div className="flex items-start justify-between gap-4">
              <div><div className="text-sm font-medium text-slate-100">Uruchamiaj zminimalizowany</div><p className="text-xs text-muted mt-1 leading-relaxed">Okno startowe będzie zminimalizowane. Odbierz je z paska zadań.</p></div>
              <Toggle checked={settings.startMinimized} onChange={(v) => update('startMinimized', v)} label="Uruchamiaj zminimalizowany" />
            </div>
            <div className="divider !my-1" />
            <div className="flex items-start justify-between gap-4">
              <div><div className="text-sm font-medium text-slate-100">Telemetria</div><p className="text-xs text-muted mt-1 leading-relaxed">Program nie zbiera ani nie wysyła żadnych danych telemetrycznych. Opcja jest trwale wyłączona.</p></div>
              <Toggle checked={false} onChange={() => undefined} disabled label="Telemetria (wyłączona na stałe)" />
            </div>
            <div className="divider !my-1" />
            <div>
              <label className="label">Źródło aktualizacji (manifest JSON)</label>
              <input className="input" placeholder="https://example.com/pc-optimizer/latest.json" value={settings.updateFeedUrl} onChange={(e) => update('updateFeedUrl', e.target.value)} spellCheck={false} />
              <p className="text-[11px] text-slate-500 mt-2 leading-relaxed">Adres manifestu z polami <span className="mono">{'{ "version": "1.1.0", "url": "https://...", "notes": "..." }'}</span>. Program łączy się wyłącznie z tym adresem i tylko po kliknięciu „Sprawdź aktualizacje”.</p>
            </div>
          </div>
          <div className="flex items-center justify-between gap-3 mt-6 pt-5 border-t border-edge">
            <span className="text-xs text-muted">{dirty ? 'Masz niezapisane zmiany.' : 'Wszystkie zmiany zapisane.'}</span>
            <button className="btn-primary" onClick={() => void save()} disabled={saving || !dirty}>{saving ? <Spinner size={15} /> : <Save size={15} />}Zapisz ustawienia</button>
          </div>
        </Card>
      </div>

      <div className="space-y-5">
        <Card className="p-5">
          <SectionTitle icon={ShieldCheck} title="Informacje o programie" />
          <div className="space-y-3 text-sm">
            <Row label="Wersja" value={info?.version ?? '—'} />
            <Row label="System" value={info ? `${info.osName}` : '—'} />
            <Row label="Komenda systemu" value={info?.osVersion ?? '—'} />
            <Row label="Komputer" value={info?.machineName ?? '—'} />
            <Row label="Środowisko" value={info?.framework ?? '—'} />
            <Row label="Architektura" value={info?.processArchitecture ?? '—'} />
            <Row label="Uprawnienia" value={info?.isElevated ? 'Administrator' : 'Użytkownik standardowy'} />
          </div>
        </Card>
        <Card className="p-5">
          <SectionTitle icon={Info} title="Dane aplikacji" />
          <div className="space-y-3 text-xs">
            <div><div className="text-muted mb-1">Folder danych</div><div className="mono text-slate-300 break-all">{info?.dataDir ?? '—'}</div></div>
            <div><div className="text-muted mb-1">Baza danych (SQLite)</div><div className="mono text-slate-300 break-all">{info?.databasePath ?? '—'}</div></div>
            <div><div className="text-muted mb-1">Ostatnie czyszczenie</div><div className="text-slate-300">{formatDateTime(settings.lastCleanupAt)}</div></div>
            <div><div className="text-muted mb-1">Ostatnie sprawdzenie aktualizacji</div><div className="text-slate-300">{formatDateTime(settings.lastUpdateCheckAt)}</div></div>
          </div>
        </Card>
        <Card className="p-5">
          <SectionTitle icon={ShieldCheck} title="Zasady bezpieczeństwa" />
          <ul className="space-y-2 text-xs text-slate-400 leading-relaxed list-disc pl-4">
            <li>Program nie wyłącza Windows Defender, zapory ani Windows Update.</li>
            <li>Nie modyfikuje krytycznych usług systemowych.</li>
            <li>Nie usuwa plików systemowych — czyszczenie obejmuje tylko listę bezpiecznych lokalizacji.</li>
            <li>Każda zmiana ustawień i autostartu jest zapisywana wraz z możliwością cofnięcia.</li>
            <li>Operacje administracyjne wymagają uruchomienia jako administrator.</li>
          </ul>
        </Card>
      </div>
    </div>
  );
}

function Row({ label, value }: { label: string; value: string }) {
  return (
    <div className="flex items-start justify-between gap-4">
      <span className="text-xs text-muted shrink-0">{label}</span>
      <span className="text-xs text-slate-200 text-right break-words">{value}</span>
    </div>
  );
}

// ------------------------- History -------------------------

function HistoryTab() {
  const [entries, setEntries] = useState<HistoryEntry[]>([]);
  const [loading, setLoading] = useState(true);
  const [filter, setFilter] = useState('all');
  const [undoTarget, setUndoTarget] = useState<HistoryEntry | null>(null);
  const [undoing, setUndoing] = useState(false);
  const toast = useToast();

  const load = useCallback(async () => {
    setLoading(true);
    try { setEntries(await api.history(400)); }
    catch (err) { toast.push('error', 'Nie udało się wczytać historii', err instanceof Error ? err.message : undefined); }
    finally { setLoading(false); }
  }, [toast]);

  useEffect(() => { void load(); }, [load]);

  const confirmUndo = async () => {
    if (!undoTarget) return;
    setUndoing(true);
    try {
      const res = await api.undoHistory(undoTarget.id);
      toast.push(res.success ? 'success' : 'error', res.success ? 'Operacja cofnięta' : 'Nie udało się cofnąć operacji', res.message);
      setUndoTarget(null);
      await load();
    } catch (err) {
      toast.push('error', 'Błąd', err instanceof Error ? err.message : undefined);
    } finally {
      setUndoing(false);
    }
  };

  const filtered = entries.filter((e) => filter === 'all' || e.category === filter);
  const categories = Array.from(new Set(entries.map((e) => e.category)));

  if (loading && entries.length === 0) return <LoadingBlock label="Wczytywanie historii operacji..." />;

  return (
    <Card className="p-5">
      <SectionTitle icon={History} title="Historia operacji" subtitle="Wszystkie działania wykonane przez program — z możliwością cofnięcia zmian w ustawieniach i autostarcie"
        right={
          <div className="flex items-center gap-2">
            <select className="select py-1.5 text-xs w-auto" value={filter} onChange={(e) => setFilter(e.target.value)}>
              <option value="all">Wszystkie kategorie</option>
              {categories.map((c) => <option key={c} value={c}>{categoryLabel[c] ?? c}</option>)}
            </select>
            <button className="btn-secondary btn-sm btn-icon" onClick={() => void load()} title="Odśwież"><RefreshCw size={14} /></button>
          </div>
        } />
      {filtered.length === 0 ? (
        <p className="text-sm text-muted py-10 text-center">Brak zapisanych operacji.</p>
      ) : (
        <div className="table-wrap max-h-[560px]">
          <table className="table">
            <thead><tr><th>Data</th><th>Kategoria</th><th>Akcja</th><th>Obiekt</th><th>Szczegóły</th><th>Status</th><th className="text-right">Cofnięcie</th></tr></thead>
            <tbody>
              {filtered.map((e) => (
                <tr key={e.id}>
                  <td className="text-xs text-muted whitespace-nowrap">{formatDateTime(e.timestamp)}</td>
                  <td><Badge tone="muted">{categoryLabel[e.category] ?? e.category}</Badge></td>
                  <td className="text-slate-200 whitespace-nowrap">{e.action}</td>
                  <td className="text-slate-300 max-w-[200px] truncate" title={e.target}>{e.target}</td>
                  <td className="text-xs text-muted max-w-[340px]" title={e.details}><span className="line-clamp-2">{e.details}</span></td>
                  <td><Badge tone={statusTone(e.status)}>{e.status === 'success' ? 'Sukces' : e.status === 'warning' ? 'Uwaga' : e.status === 'error' ? 'Błąd' : e.status}</Badge></td>
                  <td className="text-right">
                    {e.undoable && !e.undone ? (
                      <button className="btn-secondary btn-sm" onClick={() => setUndoTarget(e)}><Undo2 size={13} />Cofnij</button>
                    ) : e.undone ? <Badge tone="muted">Cofnięto</Badge> : <span className="text-[11px] text-slate-600">—</span>}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      <ConfirmDialog
        open={undoTarget !== null}
        tone="primary"
        title="Cofnąć operację?"
        confirmLabel={undoing ? 'Cofanie...' : 'Cofnij operację'}
        busy={undoing}
        onCancel={() => setUndoTarget(null)}
        onConfirm={() => void confirmUndo()}
      >
        {undoTarget && (
          <>
            <p><span className="text-slate-100 font-medium">{undoTarget.action}: {undoTarget.target}</span></p>
            <p className="text-xs text-slate-400">Zostanie przywrócona poprzednia wartość z kopii zapasowej zapisanej przed zmianą. Operacja zostanie oznaczona jako cofnięta.</p>
          </>
        )}
      </ConfirmDialog>
    </Card>
  );
}

// ------------------------- Logs -------------------------

function LogsTab() {
  const [logs, setLogs] = useState<LogEntry[]>([]);
  const [loading, setLoading] = useState(true);
  const [level, setLevel] = useState('');
  const [source, setSource] = useState('');
  const toast = useToast();

  const load = useCallback(async () => {
    setLoading(true);
    try { setLogs(await api.logs(500, level, source)); }
    catch (err) { toast.push('error', 'Nie udało się wczytać logów', err instanceof Error ? err.message : undefined); }
    finally { setLoading(false); }
  }, [level, source, toast]);

  useEffect(() => { void load(); }, [load]);

  const sources = ['Cleaner', 'Startup', 'Performance', 'Tweaks', 'Diagnostics', 'Settings', 'Updates', 'App'];

  return (
    <Card className="p-5">
      <SectionTitle icon={FileText} title="Logi aplikacji" subtitle="Zdarzenia techniczne zapisywane lokalnie (maks. 5000 najnowszych wpisów w bazie)"
        right={
          <div className="flex items-center gap-2">
            <select className="select py-1.5 text-xs w-auto" value={level} onChange={(e) => setLevel(e.target.value)}>
              <option value="">Wszystkie poziomy</option><option value="Info">Info</option><option value="Warning">Warning</option><option value="Error">Error</option>
            </select>
            <select className="select py-1.5 text-xs w-auto" value={source} onChange={(e) => setSource(e.target.value)}>
              <option value="">Wszystkie źródła</option>
              {sources.map((s) => <option key={s} value={s}>{s}</option>)}
            </select>
            <button className="btn-secondary btn-sm btn-icon" onClick={() => void load()} title="Odśwież"><RefreshCw size={14} /></button>
          </div>
        } />
      {loading && logs.length === 0 ? <LoadingBlock label="Wczytywanie logów..." /> : logs.length === 0 ? (
        <p className="text-sm text-muted py-10 text-center">Brak logów dla wybranych filtrów.</p>
      ) : (
        <div className="table-wrap max-h-[560px]">
          <table className="table">
            <thead><tr><th>Data</th><th>Poziom</th><th>Źródło</th><th>Komunikat</th></tr></thead>
            <tbody>
              {logs.map((l) => (
                <tr key={l.id}>
                  <td className="text-xs text-muted whitespace-nowrap">{formatDateTime(l.timestamp)}</td>
                  <td><Badge tone={levelTone(l.level)}>{l.level}</Badge></td>
                  <td className="text-xs text-slate-300 whitespace-nowrap">{l.source}</td>
                  <td className="text-xs text-slate-300 break-words">{l.message}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </Card>
  );
}

// ------------------------- Backups -------------------------

function BackupsTab() {
  const [backups, setBackups] = useState<SettingsBackupInfo[]>([]);
  const [loading, setLoading] = useState(true);
  const [creating, setCreating] = useState(false);
  const [restoreTarget, setRestoreTarget] = useState<SettingsBackupInfo | null>(null);
  const [restoring, setRestoring] = useState(false);
  const toast = useToast();

  const load = useCallback(async () => {
    setLoading(true);
    try { setBackups(await api.settingsBackups()); }
    catch (err) { toast.push('error', 'Nie udało się wczytać kopii', err instanceof Error ? err.message : undefined); }
    finally { setLoading(false); }
  }, [toast]);

  useEffect(() => { void load(); }, [load]);

  const createBackup = async () => {
    setCreating(true);
    try {
      const b = await api.backupSettings();
      toast.push('success', 'Kopia zapasowa utworzona', b.fileName);
      await load();
    } catch (err) {
      toast.push('error', 'Nie udało się utworzyć kopii', err instanceof Error ? err.message : undefined);
    } finally {
      setCreating(false);
    }
  };

  const confirmRestore = async () => {
    if (!restoreTarget) return;
    setRestoring(true);
    try {
      const res = await api.restoreSettingsBackup(restoreTarget.fileName, true);
      toast.push(res.success ? 'success' : 'error', res.success ? 'Ustawienia przywrócone' : 'Nie udało się przywrócić', res.message);
      setRestoreTarget(null);
    } catch (err) {
      toast.push('error', 'Błąd', err instanceof Error ? err.message : undefined);
    } finally {
      setRestoring(false);
    }
  };

  return (
    <Card className="p-5">
      <SectionTitle icon={Archive} title="Kopie zapasowe ustawień" subtitle="Konfiguracja programu zapisywana do plików JSON w folderze danych"
        right={<button className="btn-primary btn-sm" onClick={() => void createBackup()} disabled={creating}>{creating ? <Spinner size={14} /> : <UploadCloud size={14} />}Utwórz kopię</button>} />
      <div className="flex items-start gap-2.5 rounded-xl border border-cyan-400/15 bg-cyan-400/[0.04] px-4 py-3 mb-4 text-xs text-slate-400 leading-relaxed">
        <Info size={16} className="text-cyan-300 shrink-0 mt-0.5" />
        <span>Kopia zawiera wyłącznie ustawienia aplikacji (motyw, interwał monitora, filtry czyszczenia, adres aktualizacji itp.) — nie zawiera historii operacji ani logów. Przywrócenie nadpisuje bieżące ustawienia.</span>
      </div>
      {loading && backups.length === 0 ? <LoadingBlock label="Wczytywanie kopii..." /> : backups.length === 0 ? (
        <p className="text-sm text-muted py-10 text-center">Nie utworzono jeszcze żadnej kopii zapasowej.</p>
      ) : (
        <div className="table-wrap">
          <table className="table">
            <thead><tr><th>Plik</th><th>Data utworzenia</th><th className="text-right">Rozmiar</th><th className="text-right">Akcja</th></tr></thead>
            <tbody>
              {backups.map((b) => (
                <tr key={b.fileName}>
                  <td className="mono text-slate-200">{b.fileName}</td>
                  <td className="text-xs text-muted">{formatDateTime(b.createdAt)}</td>
                  <td className="text-right mono text-slate-300">{formatBytes(b.sizeBytes)}</td>
                  <td className="text-right"><button className="btn-secondary btn-sm" onClick={() => setRestoreTarget(b)}><RotateCcw size={13} />Przywróć</button></td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      <ConfirmDialog
        open={restoreTarget !== null}
        tone="primary"
        title="Przywrócić ustawienia z kopii?"
        confirmLabel={restoring ? 'Przywracanie...' : 'Przywróć ustawienia'}
        busy={restoring}
        onCancel={() => setRestoreTarget(null)}
        onConfirm={() => void confirmRestore()}
      >
        {restoreTarget && <p className="text-xs text-slate-400">Bieżące ustawienia aplikacji zostaną nadpisane wartościami z pliku <span className="mono text-slate-200">{restoreTarget.fileName}</span>.</p>}
      </ConfirmDialog>
    </Card>
  );
}

// ------------------------- Updates -------------------------

function UpdatesTab() {
  const [info, setInfo] = useState<AppInfo | null>(null);
  const [settings, setSettings] = useState<AppSettings | null>(null);
  const [result, setResult] = useState<UpdateInfo | null>(null);
  const [checking, setChecking] = useState(false);
  const [feedUrl, setFeedUrl] = useState('');
  const [savingUrl, setSavingUrl] = useState(false);
  const toast = useToast();

  useEffect(() => {
    Promise.all([api.info(), api.settings()]).then(([i, s]) => { setInfo(i); setSettings(s); setFeedUrl(s.updateFeedUrl); })
      .catch(() => undefined);
  }, []);

  const saveUrl = async () => {
    if (!settings) return;
    setSavingUrl(true);
    try {
      const saved = await api.updateSettings({ ...settings, updateFeedUrl: feedUrl.trim() });
      setSettings(saved);
      setFeedUrl(saved.updateFeedUrl);
      toast.push('success', 'Zapisano adres źródła aktualizacji');
    } catch (err) {
      toast.push('error', 'Nie udało się zapisać adresu', err instanceof Error ? err.message : undefined);
    } finally {
      setSavingUrl(false);
    }
  };

  const check = async () => {
    setChecking(true);
    try {
      const res = await api.checkUpdates();
      setResult(res);
      toast.push(res.updateAvailable ? 'info' : res.latestVersion ? 'success' : 'info', 'Sprawdzanie aktualizacji', res.message);
    } catch (err) {
      toast.push('error', 'Nie udało się sprawdzić aktualizacji', err instanceof Error ? err.message : undefined);
    } finally {
      setChecking(false);
    }
  };

  return (
    <div className="grid grid-cols-1 xl:grid-cols-2 gap-5">
      <Card className="p-5">
        <SectionTitle icon={Download} title="Aktualizacje programu" subtitle="Sprawdzanie nowej wersji na podstawie manifestu JSON" />
        <div className="space-y-4">
          <div className="rounded-xl border border-edge bg-white/[0.02] p-4 flex items-center justify-between gap-4">
            <div>
              <div className="text-[11px] uppercase tracking-wider text-muted">Zainstalowana wersja</div>
              <div className="text-2xl font-semibold text-slate-50 mt-1">{info?.version ?? '—'}</div>
            </div>
            <Badge tone="info" icon={ShieldCheck}>Windows PC Optimizer</Badge>
          </div>

          <div>
            <label className="label">Adres manifestu aktualizacji</label>
            <div className="flex gap-2">
              <input className="input" placeholder="https://example.com/pc-optimizer/latest.json" value={feedUrl} onChange={(e) => setFeedUrl(e.target.value)} spellCheck={false} />
              <button className="btn-secondary shrink-0" onClick={() => void saveUrl()} disabled={savingUrl || feedUrl === (settings?.updateFeedUrl ?? '')}>{savingUrl ? <Spinner size={14} /> : <Save size={14} />}Zapisz</button>
            </div>
            <p className="text-[11px] text-slate-500 mt-2 leading-relaxed">Program nie ma wbudowanego serwera aktualizacji. Podaj własny adres manifestu — zostanie on pobrany dopiero po kliknięciu „Sprawdź aktualizacje”.</p>
          </div>

          <button className="btn-primary w-full" onClick={() => void check()} disabled={checking}>{checking ? <Spinner size={15} /> : <RefreshCw size={15} />}Sprawdź aktualizacje</button>

          {result && (
            <div className={`rounded-xl border p-4 ${result.updateAvailable ? 'border-cyan-400/30 bg-cyan-400/[0.05]' : 'border-edge bg-white/[0.02]'}`}>
              <div className="flex items-center gap-2">
                {result.updateAvailable ? <Download size={17} className="text-cyan-300" /> : result.latestVersion ? <CheckCircle2 size={17} className="text-emerald-300" /> : <Info size={17} className="text-slate-300" />}
                <span className="text-sm font-medium text-slate-100">{result.updateAvailable ? `Dostępna wersja ${result.latestVersion}` : 'Status aktualizacji'}</span>
              </div>
              <p className="text-xs text-slate-400 mt-2 leading-relaxed">{result.message}</p>
              {result.releaseNotes && <p className="text-xs text-slate-300 mt-2 leading-relaxed whitespace-pre-line rounded-lg bg-black/20 p-3">{result.releaseNotes}</p>}
              {result.updateAvailable && result.downloadUrl && (
                <a href={result.downloadUrl} target="_blank" rel="noreferrer" className="btn-primary btn-sm mt-3"><Download size={13} />Pobierz nową wersję</a>
              )}
              <div className="text-[11px] text-slate-500 mt-3">Sprawdzono: {formatDateTime(result.checkedAt)}</div>
            </div>
          )}
        </div>
      </Card>

      <div className="space-y-5">
        <Card className="p-5">
          <SectionTitle icon={FileClock} title="Format manifestu" subtitle="Przykład pliku JSON, który może hostować Twój serwer" />
          <pre className="rounded-xl border border-edge bg-black/30 p-4 text-[11px] leading-relaxed text-slate-300 overflow-auto">{`{
  "version": "1.1.0",
  "url": "https://example.com/pc-optimizer/setup-1.1.0.exe",
  "notes": "Lista zmian w nowej wersji..."
}`}</pre>
          <p className="text-[11px] text-slate-500 mt-3 leading-relaxed">Program porównuje pole <span className="mono">version</span> z zainstalowaną wersją (format X.Y.Z). Aktualizacja nie jest pobierana ani instalowana automatycznie — otwierasz link do pobrania w przeglądarce.</p>
        </Card>
        <Card className="p-5">
          <SectionTitle icon={Clock} title="Historia sprawdzeń" />
          <div className="space-y-3 text-sm">
            <Row label="Ostatnie sprawdzenie" value={formatDateTime(settings?.lastUpdateCheckAt)} />
            <Row label="Ostatnio znana wersja" value={settings?.latestKnownVersion ?? '—'} />
            <Row label="Źródło" value={settings?.updateFeedUrl ? 'skonfigurowane' : 'brak (nie łączy się z siecią)'} />
          </div>
        </Card>
      </div>
    </div>
  );
}
