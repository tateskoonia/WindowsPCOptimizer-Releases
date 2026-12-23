import { useCallback, useEffect, useMemo, useState } from 'react';
import { AlertTriangle, Building2, FileWarning, FolderOpen, History, Info, RefreshCw, Rocket, RotateCcw, Search, ShieldAlert, ShieldCheck } from 'lucide-react';
import { api } from '../api';
import type { StartupItem, StartupToggleResult } from '../types';
import { Badge, Card, EmptyState, LoadingBlock, SectionTitle, Spinner, StatCard, Toggle, useToast } from '../ui';
import { truncateMiddle } from '../format';

type Filter = 'all' | 'enabled' | 'disabled';

export default function Startup() {
  const [items, setItems] = useState<StartupItem[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [filter, setFilter] = useState<Filter>('all');
  const [search, setSearch] = useState('');
  const [busyId, setBusyId] = useState<string | null>(null);
  const toast = useToast();

  const load = useCallback(async (showLoader = false) => {
    if (showLoader) setLoading(true);
    try {
      setItems(await api.startup());
      setError(null);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Nie udało się odczytać listy autostartu');
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => { void load(); }, [load]);

  const applyResult = (res: StartupToggleResult, fallbackId: string) => {
    if (res.item) setItems((prev) => prev.map((i) => (i.id === fallbackId ? res.item! : i)));
    toast.push(res.success ? 'success' : 'error', res.success ? 'Autostart zaktualizowany' : 'Nie udało się zmienić autostartu', res.message);
    if (res.success) void load();
  };

  const toggle = async (item: StartupItem, next: boolean) => {
    setBusyId(item.id);
    try {
      const res = await api.toggleStartup(item.id, next);
      applyResult(res, item.id);
    } catch (err) {
      toast.push('error', 'Błąd', err instanceof Error ? err.message : undefined);
    } finally {
      setBusyId(null);
    }
  };

  const restore = async (item: StartupItem) => {
    setBusyId(item.id);
    try {
      const res = await api.restoreStartup(item.id);
      applyResult(res, item.id);
    } catch (err) {
      toast.push('error', 'Błąd', err instanceof Error ? err.message : undefined);
    } finally {
      setBusyId(null);
    }
  };

  const filtered = useMemo(() => {
    const q = search.trim().toLowerCase();
    return items.filter((i) => {
      if (filter === 'enabled' && !i.enabled) return false;
      if (filter === 'disabled' && i.enabled) return false;
      if (!q) return true;
      return i.name.toLowerCase().includes(q) || i.command.toLowerCase().includes(q) || (i.publisher ?? '').toLowerCase().includes(q) || (i.executablePath ?? '').toLowerCase().includes(q);
    });
  }, [items, filter, search]);

  if (loading) return <LoadingBlock label="Odczytywanie wpisów autostartu..." />;

  const enabledCount = items.filter((i) => i.enabled).length;
  const disabledCount = items.length - enabledCount;
  const missingCount = items.filter((i) => i.fileMissing && i.enabled).length;

  return (
    <div className="space-y-5">
      <div className="grid grid-cols-2 lg:grid-cols-4 gap-4">
        <StatCard icon={Rocket} label="Wszystkie wpisy" value={items.length} sub="rejestr Run i foldery Autostart" tone="info" />
        <StatCard icon={ShieldCheck} label="Włączone" value={enabledCount} sub="uruchamiane przy starcie systemu" tone={enabledCount > 12 ? 'warn' : 'good'} />
        <StatCard icon={ShieldAlert} label="Wyłączone" value={disabledCount} sub="pomijane przy starcie" tone="muted" />
        <StatCard icon={FileWarning} label="Brakujące pliki" value={missingCount} sub="wpisy pozostałe po deinstalacji" tone={missingCount > 0 ? 'warn' : 'good'} />
      </div>

      <Card className="p-5">
        <SectionTitle icon={Rocket} title="Programy startowe" subtitle="Włączaj i wyłączaj autostart tak jak w Menedżerze zadań. Każda zmiana jest zapisywana w historii i może zostać przywrócona."
          right={<button className="btn-secondary btn-sm" onClick={() => void load(true)}><RefreshCw size={14} />Odśwież</button>} />

        <div className="flex items-start gap-2.5 rounded-xl border border-cyan-400/15 bg-cyan-400/[0.04] px-4 py-3 mb-4 text-xs text-slate-400 leading-relaxed">
          <Info size={16} className="text-cyan-300 shrink-0 mt-0.5" />
          <span>Wyłączenie wpisu nie usuwa programu — jedynie blokuje jego automatyczne uruchamianie przy starcie (wartość <span className="mono">StartupApproved</span>). Przed zmianą zapisujemy poprzedni stan, więc możesz użyć przycisku „Cofnij zmianę”. Wpisy w <span className="mono">HKLM</span> wymagają uprawnień administratora.</span>
        </div>

        <div className="flex flex-wrap items-center justify-between gap-3 mb-4">
          <div className="flex items-center gap-1 rounded-xl bg-black/25 border border-edge p-1">
            {([['all', `Wszystkie (${items.length})`], ['enabled', `Włączone (${enabledCount})`], ['disabled', `Wyłączone (${disabledCount})`]] as [Filter, string][]).map(([key, label]) => (
              <button key={key} onClick={() => setFilter(key)}
                className={`px-3 py-1.5 rounded-lg text-xs font-medium transition ${filter === key ? 'bg-cyan-400/15 text-cyan-200' : 'text-slate-400 hover:text-slate-200'}`}>{label}</button>
            ))}
          </div>
          <div className="relative">
            <Search size={14} className="absolute left-3 top-1/2 -translate-y-1/2 text-slate-500" />
            <input className="input py-1.5 pl-8 text-xs w-64" placeholder="Szukaj po nazwie, wydawcy, ścieżce..." value={search} onChange={(e) => setSearch(e.target.value)} />
          </div>
        </div>

        {error && <div className="rounded-xl border border-rose-500/30 bg-rose-500/10 px-4 py-3 text-sm text-rose-200 mb-4">{error}</div>}

        {filtered.length === 0 ? (
          <EmptyState icon={Rocket} title="Brak wpisów do wyświetlenia" description={items.length === 0 ? 'Nie znaleziono programów uruchamianych automatycznie.' : 'Zmień filtr lub wyszukiwane hasło.'} />
        ) : (
          <div className="space-y-2.5">
            {filtered.map((item) => (
              <div key={item.id} className={`rounded-xl border p-4 transition-colors ${item.enabled ? 'border-edge bg-white/[0.02]' : 'border-edge/60 bg-black/10 opacity-80'}`}>
                <div className="flex flex-col lg:flex-row lg:items-center gap-4">
                  <div className="flex items-start gap-3 flex-1 min-w-0">
                    <div className={`rounded-xl p-2.5 shrink-0 ${item.enabled ? 'bg-cyan-400/10 text-cyan-300' : 'bg-white/[0.04] text-slate-500'}`}><Rocket size={18} /></div>
                    <div className="min-w-0 flex-1">
                      <div className="flex items-center gap-2 flex-wrap">
                        <span className="text-sm font-semibold text-slate-100">{item.name}</span>
                        {item.enabled ? <Badge tone="good">Włączony</Badge> : <Badge tone="muted">Wyłączony</Badge>}
                        {item.requiresAdmin && <Badge tone="warn" icon={ShieldAlert}>HKLM</Badge>}
                        {item.hasBackup && <Badge tone="info" icon={History}>kopia zapasowa</Badge>}
                        {item.fileMissing && <Badge tone="warn" icon={FileWarning}>brak pliku</Badge>}
                      </div>
                      <div className="mt-2 space-y-1 text-xs">
                        <div className="flex items-start gap-1.5 text-slate-400">
                          <span className="shrink-0 text-slate-500 inline-flex items-center gap-1 mt-px"><FolderOpen size={12} />Plik:</span>
                          <span className="mono text-slate-400 break-all" title={item.executablePath ?? item.command}>{item.executablePath ? truncateMiddle(item.executablePath, 86) : item.command}</span>
                        </div>
                        <div className="flex flex-wrap gap-x-4 gap-y-1 text-slate-500">
                          <span className="inline-flex items-center gap-1"><Building2 size={12} />{item.publisher ?? 'Nieznany producent'}</span>
                          <span>Lokalizacja: {item.location}</span>
                          <span>Zakres: {item.scope}</span>
                        </div>
                        {item.fileMissing && <div className="text-amber-300/90 flex items-start gap-1.5"><AlertTriangle size={13} className="shrink-0 mt-px" />{item.fileMissing}</div>}
                        {item.disableReason && <div className="text-slate-500">{item.disableReason}</div>}
                      </div>
                    </div>
                  </div>
                  <div className="flex items-center gap-3 lg:shrink-0 lg:pl-4">
                    {busyId === item.id && <Spinner size={16} className="text-cyan-300" />}
                    {item.hasBackup && (
                      <button className="btn-secondary btn-sm" onClick={() => void restore(item)} disabled={busyId === item.id || (item.requiresAdmin && !!item.disableReason?.includes('administratora'))}>
                        <RotateCcw size={13} />Cofnij zmianę
                      </button>
                    )}
                    <div className="flex items-center gap-2">
                      <span className="text-xs text-muted w-16 text-right">{item.enabled ? 'Włączony' : 'Wyłączony'}</span>
                      <Toggle checked={item.enabled} disabled={!item.canToggle || busyId === item.id} onChange={(next) => void toggle(item, next)} label={`Autostart ${item.name}`} />
                    </div>
                  </div>
                </div>
              </div>
            ))}
          </div>
        )}
      </Card>
    </div>
  );
}
