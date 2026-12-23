import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import {
  Activity, ArrowDown, ArrowUp, Cpu, Gauge, HardDrive, MemoryStick, Network, Pause, Play, RefreshCw, Search, Skull, Wifi,
} from 'lucide-react';
import { Area, AreaChart, CartesianGrid, Line, LineChart, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts';
import { api } from '../api';
import type { MonitorSnapshot, ProcessSample } from '../types';
import { Badge, Card, ConfirmDialog, LoadingBlock, SectionTitle, Spinner, StatCard, toneForPercent, useToast } from '../ui';
import { formatBytes, formatNumber, formatSpeed, formatTime, truncateMiddle } from '../format';

interface Point { t: string; ts: number; cpu: number; ram: number; gpu: number | null; down: number; up: number; read: number; write: number }
const MAX_POINTS = 90;

const tooltipStyle = { backgroundColor: '#0d121b', border: '1px solid #273449', borderRadius: 12, fontSize: 12, color: '#e2e8f0' };

function ChartCard({ title, subtitle, icon: Icon, right, children, height = 200 }: {
  title: string; subtitle?: string; icon: typeof Activity; right?: React.ReactNode; children: React.ReactNode; height?: number;
}) {
  return (
    <Card className="p-5">
      <SectionTitle icon={Icon} title={title} subtitle={subtitle} right={right} />
      <div style={{ height }} className="w-full">{children}</div>
    </Card>
  );
}

export default function Monitor() {
  const [snapshot, setSnapshot] = useState<MonitorSnapshot | null>(null);
  const [history, setHistory] = useState<Point[]>([]);
  const [processes, setProcesses] = useState<ProcessSample[]>([]);
  const [paused, setPaused] = useState(false);
  const [loading, setLoading] = useState(true);
  const [search, setSearch] = useState('');
  const [sortKey, setSortKey] = useState<'cpu' | 'memory'>('cpu');
  const [killTarget, setKillTarget] = useState<ProcessSample | null>(null);
  const [killing, setKilling] = useState(false);
  const [intervalMs, setIntervalMs] = useState(1500);
  const [error, setError] = useState<string | null>(null);
  const tickRef = useRef(0);
  const toast = useToast();

  useEffect(() => {
    api.settings().then((s) => setIntervalMs(Math.min(5000, Math.max(750, s.monitorRefreshIntervalMs)))).catch(() => undefined);
  }, []);

  const poll = useCallback(async () => {
    try {
      const snap = await api.snapshot();
      setSnapshot(snap);
      setError(null);
      const gpu = snap.gpus.find((g) => g.utilizationPercent != null)?.utilizationPercent ?? null;
      setHistory((prev) => [...prev.slice(-(MAX_POINTS - 1)), {
        t: formatTime(snap.timestamp), ts: Date.now(), cpu: snap.cpuPercent, ram: snap.memory.usedPercent, gpu,
        down: snap.networkDownloadBps, up: snap.networkUploadBps, read: snap.diskReadBps, write: snap.diskWriteBps,
      }]);
      tickRef.current += 1;
      if (tickRef.current % 3 === 1) {
        const list = await api.processes();
        setProcesses(list);
      }
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Błąd pobierania danych');
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    if (paused) return;
    let cancelled = false;
    let timer: number | undefined;
    const loop = async () => {
      if (cancelled) return;
      await poll();
      if (!cancelled) timer = window.setTimeout(loop, intervalMs);
    };
    void loop();
    return () => { cancelled = true; if (timer) window.clearTimeout(timer); };
  }, [paused, poll, intervalMs]);

  const refreshProcesses = async () => {
    try { setProcesses(await api.processes()); }
    catch (err) { toast.push('error', 'Nie udało się odświeżyć listy procesów', err instanceof Error ? err.message : undefined); }
  };

  const confirmKill = async () => {
    if (!killTarget) return;
    setKilling(true);
    try {
      const res = await api.performanceKill(killTarget.id, killTarget.name, true);
      toast.push(res.success ? 'success' : 'error', res.success ? 'Proces zakończony' : 'Nie udało się zakończyć procesu', res.message);
      setKillTarget(null);
      await refreshProcesses();
    } catch (err) {
      toast.push('error', 'Błąd', err instanceof Error ? err.message : undefined);
    } finally {
      setKilling(false);
    }
  };

  const filtered = useMemo(() => {
    const q = search.trim().toLowerCase();
    const list = processes.filter((p) => !q || p.name.toLowerCase().includes(q) || (p.path ?? '').toLowerCase().includes(q) || String(p.id) === q);
    return list.sort((a, b) => sortKey === 'cpu' ? b.cpuPercent - a.cpuPercent : b.workingSetMb - a.workingSetMb).slice(0, 80);
  }, [processes, search, sortKey]);

  const chartMargin = { top: 5, right: 8, left: -18, bottom: 0 };
  const axisProps = { stroke: '#334155', tick: { fill: '#7c8aa3', fontSize: 10 }, tickLine: false, axisLine: false };
  const gpuAvailable = history.some((p) => p.gpu !== null);

  if (loading && !snapshot) return <LoadingBlock label="Uruchamianie monitora systemu..." />;
  if (!snapshot) {
    return (
      <Card className="p-8 text-center">
        <p className="text-slate-200">Nie udało się pobrać danych monitora.</p>
        <p className="text-sm text-muted mt-1">{error}</p>
        <button className="btn-primary mt-4" onClick={() => void poll()}>Spróbuj ponownie</button>
      </Card>
    );
  }

  const topGpu = snapshot.gpus[0];
  const gpuValue = topGpu?.utilizationPercent;

  return (
    <div className="space-y-5">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div className="flex items-center gap-2 text-xs text-muted">
          <span className={`h-2 w-2 rounded-full ${paused ? 'bg-amber-400' : 'bg-emerald-400 animate-pulseSoft'}`} />
          {paused ? 'Podgląd wstrzymany' : `Odświeżanie co ${(intervalMs / 1000).toFixed(1)} s`} · ostatnia próbka {formatTime(snapshot.timestamp)} · {snapshot.processCount} procesów
        </div>
        <div className="flex items-center gap-2">
          <button className="btn-secondary btn-sm" onClick={() => setPaused((p) => !p)}>
            {paused ? <Play size={14} /> : <Pause size={14} />}{paused ? 'Wznów' : 'Wstrzymaj'}
          </button>
          <button className="btn-secondary btn-sm" onClick={() => void poll()}><RefreshCw size={14} />Odśwież</button>
        </div>
      </div>

      {error && <div className="rounded-xl border border-rose-500/30 bg-rose-500/10 px-4 py-3 text-xs text-rose-200">{error}</div>}

      <div className="grid grid-cols-2 lg:grid-cols-3 xl:grid-cols-6 gap-4">
        <StatCard icon={Cpu} label="CPU" value={`${formatNumber(snapshot.cpuPercent, 1)}%`} tone={toneForPercent(snapshot.cpuPercent)} progress={snapshot.cpuPercent} />
        <StatCard icon={MemoryStick} label="RAM" value={`${formatNumber(snapshot.memory.usedPercent, 1)}%`} sub={`${formatBytes(snapshot.memory.usedBytes)} / ${formatBytes(snapshot.memory.totalBytes)}`} tone={toneForPercent(snapshot.memory.usedPercent)} progress={snapshot.memory.usedPercent} />
        <StatCard icon={Gauge} label="GPU" value={gpuValue != null ? `${formatNumber(gpuValue, 1)}%` : '—'} sub={topGpu?.name ?? 'Brak danych'} tone={gpuValue != null ? toneForPercent(gpuValue) : 'info'} progress={gpuValue ?? undefined} />
        <StatCard icon={ArrowDown} label="Pobieranie" value={formatSpeed(snapshot.networkDownloadBps)} sub={`Wysyłanie ${formatSpeed(snapshot.networkUploadBps)}`} tone="info" />
        <StatCard icon={HardDrive} label="Dysk (R / Z)" value={formatSpeed(snapshot.diskReadBps)} sub={`Zapis ${formatSpeed(snapshot.diskWriteBps)}`} tone="violet" />
        <StatCard icon={Activity} label="Procesy" value={formatNumber(snapshot.processCount)} sub="aktywnych procesów" tone="info" />
      </div>

      <div className="grid grid-cols-1 xl:grid-cols-2 gap-5">
        <ChartCard title="Procesor i pamięć" subtitle="Obciążenie CPU oraz użycie RAM w %" icon={Cpu}>
          <ResponsiveContainer width="100%" height="100%">
            <AreaChart data={history} margin={chartMargin}>
              <defs>
                <linearGradient id="gCpu" x1="0" y1="0" x2="0" y2="1"><stop offset="0%" stopColor="#22d3ee" stopOpacity={0.35} /><stop offset="100%" stopColor="#22d3ee" stopOpacity={0} /></linearGradient>
                <linearGradient id="gRam" x1="0" y1="0" x2="0" y2="1"><stop offset="0%" stopColor="#818cf8" stopOpacity={0.3} /><stop offset="100%" stopColor="#818cf8" stopOpacity={0} /></linearGradient>
              </defs>
              <CartesianGrid stroke="#1a2332" strokeDasharray="3 3" vertical={false} />
              <XAxis dataKey="t" {...axisProps} minTickGap={36} />
              <YAxis domain={[0, 100]} {...axisProps} width={44} tickFormatter={(v: number) => `${v}%`} />
              <Tooltip contentStyle={tooltipStyle} formatter={(value: number, name: string) => [`${formatNumber(Number(value), 1)}%`, name === 'cpu' ? 'CPU' : 'RAM']} />
              <Area type="monotone" dataKey="ram" stroke="#818cf8" strokeWidth={2} fill="url(#gRam)" isAnimationActive={false} name="ram" />
              <Area type="monotone" dataKey="cpu" stroke="#22d3ee" strokeWidth={2} fill="url(#gCpu)" isAnimationActive={false} name="cpu" />
            </AreaChart>
          </ResponsiveContainer>
        </ChartCard>

        <ChartCard title="Karta graficzna" subtitle={gpuAvailable ? 'Wykorzystanie GPU (3D) w %' : 'Liczniki GPU niedostępne — wykres pojawi się, gdy sterownik udostępni dane'} icon={Gauge}>
          {gpuAvailable ? (
            <ResponsiveContainer width="100%" height="100%">
              <AreaChart data={history} margin={chartMargin}>
                <defs><linearGradient id="gGpu" x1="0" y1="0" x2="0" y2="1"><stop offset="0%" stopColor="#34d399" stopOpacity={0.35} /><stop offset="100%" stopColor="#34d399" stopOpacity={0} /></linearGradient></defs>
                <CartesianGrid stroke="#1a2332" strokeDasharray="3 3" vertical={false} />
                <XAxis dataKey="t" {...axisProps} minTickGap={36} />
                <YAxis domain={[0, 100]} {...axisProps} width={44} tickFormatter={(v: number) => `${v}%`} />
                <Tooltip contentStyle={tooltipStyle} formatter={(value: number) => [`${formatNumber(Number(value), 1)}%`, 'GPU']} />
                <Area type="monotone" dataKey="gpu" stroke="#34d399" strokeWidth={2} fill="url(#gGpu)" isAnimationActive={false} connectNulls name="gpu" />
              </AreaChart>
            </ResponsiveContainer>
          ) : <div className="h-full flex items-center justify-center text-sm text-muted text-center px-6">Brak danych z liczników wydajności GPU dla tego sterownika.</div>}
        </ChartCard>

        <ChartCard title="Sieć" subtitle="Ruch sieciowy (pobieranie i wysyłanie)" icon={Network}>
          <ResponsiveContainer width="100%" height="100%">
            <LineChart data={history} margin={chartMargin}>
              <CartesianGrid stroke="#1a2332" strokeDasharray="3 3" vertical={false} />
              <XAxis dataKey="t" {...axisProps} minTickGap={36} />
              <YAxis {...axisProps} width={64} tickFormatter={(v: number) => formatSpeed(v).replace('/s', '')} />
              <Tooltip contentStyle={tooltipStyle} formatter={(value: number, name: string) => [formatSpeed(Number(value)), name === 'down' ? 'Pobieranie' : 'Wysyłanie']} />
              <Line type="monotone" dataKey="down" stroke="#22d3ee" strokeWidth={2} dot={false} isAnimationActive={false} name="down" />
              <Line type="monotone" dataKey="up" stroke="#f472b6" strokeWidth={2} dot={false} isAnimationActive={false} name="up" />
            </LineChart>
          </ResponsiveContainer>
        </ChartCard>

        <ChartCard title="Dyski" subtitle="Odczyt i zapis na dyskach fizycznych" icon={HardDrive}>
          <ResponsiveContainer width="100%" height="100%">
            <LineChart data={history} margin={chartMargin}>
              <CartesianGrid stroke="#1a2332" strokeDasharray="3 3" vertical={false} />
              <XAxis dataKey="t" {...axisProps} minTickGap={36} />
              <YAxis {...axisProps} width={64} tickFormatter={(v: number) => formatSpeed(v).replace('/s', '')} />
              <Tooltip contentStyle={tooltipStyle} formatter={(value: number, name: string) => [formatSpeed(Number(value)), name === 'read' ? 'Odczyt' : 'Zapis']} />
              <Line type="monotone" dataKey="read" stroke="#fbbf24" strokeWidth={2} dot={false} isAnimationActive={false} name="read" />
              <Line type="monotone" dataKey="write" stroke="#a78bfa" strokeWidth={2} dot={false} isAnimationActive={false} name="write" />
            </LineChart>
          </ResponsiveContainer>
        </ChartCard>
      </div>

      <div className="grid grid-cols-1 xl:grid-cols-3 gap-5">
        <Card className="p-5 xl:col-span-2">
          <SectionTitle icon={Activity} title="Procesy" subtitle={`Wyświetlono ${filtered.length} z ${processes.length} procesów`}
            right={
              <div className="flex items-center gap-2">
                <div className="relative">
                  <Search size={14} className="absolute left-3 top-1/2 -translate-y-1/2 text-slate-500" />
                  <input className="input py-1.5 pl-8 text-xs w-44" placeholder="Szukaj procesu..." value={search} onChange={(e) => setSearch(e.target.value)} />
                </div>
                <select className="select py-1.5 text-xs w-auto" value={sortKey} onChange={(e) => setSortKey(e.target.value as 'cpu' | 'memory')}>
                  <option value="cpu">Sortuj: CPU</option>
                  <option value="memory">Sortuj: pamięć</option>
                </select>
                <button className="btn-secondary btn-sm btn-icon" onClick={() => void refreshProcesses()} title="Odśwież listę procesów"><RefreshCw size={14} /></button>
              </div>
            } />
          <div className="table-wrap max-h-[430px]">
            <table className="table">
              <thead><tr><th>Proces</th><th>PID</th><th className="text-right">CPU</th><th className="text-right">Pamięć</th><th>Priorytet</th><th className="text-right">Akcja</th></tr></thead>
              <tbody>
                {filtered.map((p) => (
                  <tr key={p.id}>
                    <td>
                      <div className="flex items-center gap-2">
                        <span className="font-medium text-slate-200">{p.name}</span>
                        {p.isCritical && <Badge tone="muted">systemowy</Badge>}
                      </div>
                      {p.path && <div className="text-[11px] text-slate-500 mono mt-0.5" title={p.path}>{truncateMiddle(p.path, 52)}</div>}
                    </td>
                    <td className="mono text-slate-400">{p.id}</td>
                    <td className="text-right mono text-cyan-200">{formatNumber(p.cpuPercent, 1)}%</td>
                    <td className="text-right mono text-slate-300">{formatNumber(p.workingSetMb, 0)} MB</td>
                    <td className="text-xs text-muted">{p.priority}</td>
                    <td className="text-right">
                      <button className="btn-danger btn-sm" disabled={!p.canTerminate} title={p.isCritical ? 'Proces krytyczny systemu' : 'Zakończ proces'}
                        onClick={() => setKillTarget(p)}><Skull size={13} />Zakończ</button>
                    </td>
                  </tr>
                ))}
                {filtered.length === 0 && <tr><td colSpan={6} className="text-center text-muted py-8">Brak procesów spełniających kryteria.</td></tr>}
              </tbody>
            </table>
          </div>
        </Card>

        <div className="space-y-5">
          <Card className="p-5">
            <SectionTitle icon={Cpu} title="Najaktywniejsi — CPU" subtitle="Z bieżącej próbki" />
            <div className="space-y-2.5">
              {snapshot.topProcesses.slice(0, 6).map((p) => (
                <div key={`cpu-${p.id}`} className="flex items-center justify-between gap-3 text-sm">
                  <span className="text-slate-300 truncate">{p.name} <span className="text-slate-500 text-xs">#{p.id}</span></span>
                  <span className="mono text-cyan-200 shrink-0">{formatNumber(p.cpuPercent, 1)}%</span>
                </div>
              ))}
            </div>
          </Card>
          <Card className="p-5">
            <SectionTitle icon={MemoryStick} title="Najwięcej pamięci" subtitle="Z bieżącej próbki" />
            <div className="space-y-2.5">
              {[...snapshot.topProcesses].sort((a, b) => b.workingSetMb - a.workingSetMb).slice(0, 6).map((p) => (
                <div key={`mem-${p.id}`} className="flex items-center justify-between gap-3 text-sm">
                  <span className="text-slate-300 truncate">{p.name} <span className="text-slate-500 text-xs">#{p.id}</span></span>
                  <span className="mono text-slate-200 shrink-0">{formatNumber(p.workingSetMb, 0)} MB</span>
                </div>
              ))}
            </div>
          </Card>
          <Card className="p-5">
            <SectionTitle icon={Wifi} title="Interfejsy sieciowe" subtitle="Aktywne karty" />
            <div className="space-y-3">
              {snapshot.networkAdapters.map((a) => (
                <div key={a.name} className="rounded-xl border border-edge bg-white/[0.02] p-3">
                  <div className="text-sm text-slate-200 font-medium truncate">{a.name}</div>
                  <div className="text-[11px] text-slate-500 truncate mb-2">{a.description}</div>
                  <div className="flex items-center gap-4 text-xs">
                    <span className="inline-flex items-center gap-1 text-cyan-300"><ArrowDown size={12} />{formatSpeed(a.downloadBps)}</span>
                    <span className="inline-flex items-center gap-1 text-pink-300"><ArrowUp size={12} />{formatSpeed(a.uploadBps)}</span>
                  </div>
                  <div className="text-[11px] text-slate-500 mt-1.5">Odebrano {formatBytes(a.totalReceived)} · wysłano {formatBytes(a.totalSent)}</div>
                </div>
              ))}
              {snapshot.networkAdapters.length === 0 && <p className="text-sm text-muted">Brak aktywnych interfejsów sieciowych.</p>}
            </div>
          </Card>
        </div>
      </div>

      <div className="grid grid-cols-1 lg:grid-cols-2 gap-5">
        {snapshot.disks.map((d) => (
          <Card key={d.mount} className="p-5 flex items-center gap-4">
            <div className="rounded-xl bg-indigo-400/10 text-indigo-300 p-3"><HardDrive size={20} /></div>
            <div className="flex-1 min-w-0">
              <div className="flex justify-between items-baseline"><span className="text-sm font-medium text-slate-100">{d.mount} · {d.label}</span><span className="text-xs text-muted">{d.fileSystem}</span></div>
              <div className="text-xs text-muted mt-1">{formatBytes(d.freeBytes)} wolne z {formatBytes(d.totalBytes)} · zajęte {formatNumber(d.usedPercent, 1)}%</div>
            </div>
          </Card>
        ))}
      </div>

      <ConfirmDialog
        open={killTarget !== null}
        title="Zakończyć proces?"
        tone="danger"
        confirmLabel={killing ? 'Kończenie...' : 'Zakończ proces'}
        busy={killing}
        onCancel={() => setKillTarget(null)}
        onConfirm={() => void confirmKill()}
        message={killTarget ? `Czy na pewno chcesz zakończyć proces „${killTarget.name}” (PID ${killTarget.id})?` : undefined}
      >
        <p className="text-xs text-rose-200/80">Niezapisane dane w programie zostaną utracone. Procesy krytyczne systemu są zablokowane i nie mogą zostać zakończone.</p>
      </ConfirmDialog>
    </div>
  );
}
