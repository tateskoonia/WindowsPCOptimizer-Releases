import { useCallback, useEffect, useState } from 'react';
import { Activity, AlertTriangle, ArrowRight, CheckCircle2, Cpu, Gauge, Info, MemoryStick, RefreshCw, Rocket, Skull, Sparkles } from 'lucide-react';
import { api } from '../api';
import type { PerformanceAnalysis, ProcessSample, Recommendation } from '../types';
import type { PageId } from '../Sidebar';
import { Badge, Card, ConfirmDialog, LoadingBlock, ProgressBar, SectionTitle, Spinner, StatCard, toneForPercent, useToast, type Tone } from '../ui';
import { formatBytes, formatDateTime, formatNumber, severityTone, truncateMiddle } from '../format';

function toneFor(sev: string): Tone {
  if (sev === 'high') return 'bad';
  if (sev === 'medium') return 'warn';
  if (sev === 'low') return 'good';
  return 'info';
}

export default function Performance({ onNavigate }: { onNavigate: (p: PageId) => void }) {
  const [data, setData] = useState<PerformanceAnalysis | null>(null);
  const [loading, setLoading] = useState(true);
  const [refreshing, setRefreshing] = useState(false);
  const [killTarget, setKillTarget] = useState<ProcessSample | null>(null);
  const [killing, setKilling] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const toast = useToast();

  const load = useCallback(async (manual = false) => {
    if (manual) setRefreshing(true);
    try {
      setData(await api.performanceAnalysis());
      setError(null);
    } catch (err) {
      const message = err instanceof Error ? err.message : 'Nie udało się przeanalizować wydajności';
      setError(message);
      if (manual) toast.push('error', 'Błąd analizy', message);
    } finally {
      setLoading(false);
      setRefreshing(false);
    }
  }, [toast]);

  useEffect(() => { void load(); }, [load]);

  const runRecommendation = (rec: Recommendation) => {
    if (rec.actionType === 'end-process' && rec.target) {
      const pid = Number(rec.target);
      const proc = [...(data?.topCpuProcesses ?? []), ...(data?.topMemoryProcesses ?? [])].find((p) => p.id === pid);
      if (proc) { setKillTarget(proc); return; }
      if (Number.isFinite(pid)) { setKillTarget({ id: pid, name: `PID ${pid}` } as ProcessSample); return; }
    }
    if (rec.actionType === 'navigate' && rec.target) onNavigate(rec.target as PageId);
  };

  const confirmKill = async () => {
    if (!killTarget) return;
    setKilling(true);
    try {
      const res = await api.performanceKill(killTarget.id, killTarget.name.startsWith('PID ') ? null : killTarget.name, true);
      toast.push(res.success ? 'success' : 'error', res.success ? 'Proces zakończony' : 'Nie udało się zakończyć procesu', res.message);
      setKillTarget(null);
      await load();
    } catch (err) {
      toast.push('error', 'Błąd', err instanceof Error ? err.message : undefined);
    } finally {
      setKilling(false);
    }
  };

  const askKill = (p: ProcessSample) => setKillTarget(p);

  if (loading) return <LoadingBlock label="Analizowanie wydajności systemu..." />;
  if (error && !data) {
    return (
      <Card className="p-8 text-center">
        <AlertTriangle className="mx-auto text-rose-300 mb-3" size={28} />
        <p className="text-slate-200">Nie udało się przeprowadzić analizy.</p>
        <p className="text-sm text-muted mt-1">{error}</p>
        <button className="btn-primary mt-4" onClick={() => void load(true)}>Spróbuj ponownie</button>
      </Card>
    );
  }
  if (!data) return null;

  const commitPercent = data.commitLimitBytes > 0 ? (data.commitUsedBytes / data.commitLimitBytes) * 100 : 0;

  return (
    <div className="space-y-5">
      <Card className="p-5">
        <div className="flex flex-col md:flex-row md:items-center justify-between gap-4">
          <div className="flex items-start gap-3">
            <div className="rounded-xl bg-cyan-400/10 border border-cyan-400/20 p-3 text-cyan-300 shrink-0"><Gauge size={22} /></div>
            <div>
              <h2 className="text-lg font-semibold text-slate-50">Analiza wydajności</h2>
              <p className="text-sm text-muted mt-1">{data.summary}</p>
              <p className="text-[11px] text-slate-500 mt-1">Ostatnia analiza: {formatDateTime(data.analyzedAt)}</p>
            </div>
          </div>
          <button className="btn-primary shrink-0" onClick={() => void load(true)} disabled={refreshing}>{refreshing ? <Spinner size={15} /> : <RefreshCw size={15} />}Analizuj ponownie</button>
        </div>
      </Card>

      <div className="grid grid-cols-2 lg:grid-cols-4 gap-4">
        <StatCard icon={Cpu} label="Obciążenie CPU" value={`${formatNumber(data.cpuPercent, 1)}%`} sub="chwilowy pomiar" tone={toneForPercent(data.cpuPercent)} progress={data.cpuPercent} />
        <StatCard icon={MemoryStick} label="Pamięć RAM" value={`${formatNumber(data.memoryUsedPercent, 1)}%`} sub="użycie pamięci fizycznej" tone={toneForPercent(data.memoryUsedPercent)} progress={data.memoryUsedPercent} />
        <StatCard icon={Activity} label="Pamięć wirtualna" value={`${formatNumber(commitPercent, 1)}%`} sub={`${formatBytes(data.commitUsedBytes)} z ${formatBytes(data.commitLimitBytes)}`} tone={toneForPercent(commitPercent)} progress={commitPercent} />
        <StatCard icon={Rocket} label="Autostart i procesy" value={`${data.startupEnabledCount} / ${data.processCount}`} sub="programy startowe / procesy" tone={data.startupEnabledCount > 10 ? 'warn' : 'info'} />
      </div>

      <Card className="p-5">
        <SectionTitle icon={Sparkles} title="Rekomendacje optymalizacyjne" subtitle="Wyłącznie działania wynikające z rzeczywistych pomiarów. Żadna rekomendacja nie gwarantuje wzrostu FPS." />
        <div className="space-y-2.5">
          {data.recommendations.map((rec) => {
            const tone = toneFor(rec.severity);
            return (
              <div key={rec.id} className="flex flex-col lg:flex-row lg:items-center gap-4 rounded-xl border border-edge bg-white/[0.02] p-4">
                <div className={`rounded-xl p-2.5 shrink-0 ${tone === 'bad' ? 'bg-rose-400/10 text-rose-300' : tone === 'warn' ? 'bg-amber-400/10 text-amber-300' : tone === 'good' ? 'bg-emerald-400/10 text-emerald-300' : 'bg-cyan-400/10 text-cyan-300'}`}>
                  {tone === 'good' ? <CheckCircle2 size={19} /> : tone === 'bad' ? <AlertTriangle size={19} /> : <Info size={19} />}
                </div>
                <div className="flex-1 min-w-0">
                  <div className="flex items-center gap-2 flex-wrap">
                    <span className="text-sm font-medium text-slate-100">{rec.title}</span>
                    <Badge tone={tone}>{severityToneLabel(rec.severity)}</Badge>
                    <Badge tone="muted">{rec.category}</Badge>
                  </div>
                  <p className="text-xs text-muted mt-1.5 leading-relaxed">{rec.description}</p>
                  {rec.impact && rec.impact !== 'Brak' && <p className="text-[11px] text-slate-500 mt-1">Potencjalny efekt: {rec.impact}</p>}
                </div>
                {rec.actionType === 'end-process' && (
                  <button className="btn-danger btn-sm shrink-0" onClick={() => runRecommendation(rec)}><Skull size={13} />Zakończ proces</button>
                )}
                {rec.actionType === 'navigate' && rec.target && (
                  <button className="btn-secondary btn-sm shrink-0" onClick={() => runRecommendation(rec)}>Przejdź <ArrowRight size={13} /></button>
                )}
              </div>
            );
          })}
        </div>
      </Card>

      <div className="grid grid-cols-1 xl:grid-cols-2 gap-5">
        <Card className="p-5">
          <SectionTitle icon={Cpu} title="Największe obciążenie CPU" subtitle="Udział w całkowitej mocy procesora od poprzedniego pomiaru" />
          <div className="table-wrap">
            <table className="table">
              <thead><tr><th>Proces</th><th className="text-right">CPU</th><th className="text-right">RAM</th><th className="text-right">Akcja</th></tr></thead>
              <tbody>
                {data.topCpuProcesses.map((p) => (
                  <tr key={p.id}>
                    <td>
                      <div className="flex items-center gap-2 flex-wrap"><span className="text-slate-200 font-medium">{p.name}</span><span className="text-[11px] text-slate-500 mono">#{p.id}</span>{p.isCritical && <Badge tone="muted">systemowy</Badge>}</div>
                      {p.path && <div className="text-[11px] text-slate-500 mono mt-0.5" title={p.path}>{truncateMiddle(p.path, 46)}</div>}
                    </td>
                    <td className="text-right mono text-cyan-200">{formatNumber(p.cpuPercent, 1)}%</td>
                    <td className="text-right mono text-slate-300">{formatNumber(p.workingSetMb, 0)} MB</td>
                    <td className="text-right"><button className="btn-danger btn-sm" disabled={!p.canTerminate} onClick={() => askKill(p)}><Skull size={12} /></button></td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </Card>

        <Card className="p-5">
          <SectionTitle icon={MemoryStick} title="Największe zużycie pamięci" subtitle="Roboczy zestaw procesów (Working Set)" />
          <div className="table-wrap">
            <table className="table">
              <thead><tr><th>Proces</th><th className="text-right">RAM</th><th className="text-right">CPU</th><th className="text-right">Akcja</th></tr></thead>
              <tbody>
                {data.topMemoryProcesses.map((p) => (
                  <tr key={p.id}>
                    <td>
                      <div className="flex items-center gap-2 flex-wrap"><span className="text-slate-200 font-medium">{p.name}</span><span className="text-[11px] text-slate-500 mono">#{p.id}</span>{p.isCritical && <Badge tone="muted">systemowy</Badge>}</div>
                      {p.company && <div className="text-[11px] text-slate-500 mt-0.5">{p.company}</div>}
                    </td>
                    <td className="text-right mono text-slate-200">{formatNumber(p.workingSetMb, 0)} MB</td>
                    <td className="text-right mono text-cyan-200">{formatNumber(p.cpuPercent, 1)}%</td>
                    <td className="text-right"><button className="btn-danger btn-sm" disabled={!p.canTerminate} onClick={() => askKill(p)}><Skull size={12} /></button></td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </Card>
      </div>

      <div className="grid grid-cols-1 lg:grid-cols-2 gap-5">
        <Card className="p-5">
          <SectionTitle icon={MemoryStick} title="Analiza pamięci" subtitle="Pamięć fizyczna i zobowiązania" />
          <div className="space-y-4">
            <div>
              <div className="flex justify-between text-sm mb-1.5"><span className="text-slate-300">Pamięć fizyczna</span><span className="text-xs text-muted">{formatNumber(data.memoryUsedPercent, 1)}%</span></div>
              <ProgressBar value={data.memoryUsedPercent} tone={toneForPercent(data.memoryUsedPercent)} />
            </div>
            <div>
              <div className="flex justify-between text-sm mb-1.5"><span className="text-slate-300">Zobowiązania (pamięć wirtualna)</span><span className="text-xs text-muted">{formatBytes(data.commitUsedBytes)} / {formatBytes(data.commitLimitBytes)}</span></div>
              <ProgressBar value={commitPercent} tone={toneForPercent(commitPercent)} />
            </div>
            <p className="text-xs text-slate-500 leading-relaxed">Wysokie użycie pamięci samo w sobie nie jest błędem — Windows wykorzystuje wolną RAM na cache. Rekomendacje pojawiają się, gdy pamięć zaczyna ograniczać działanie aplikacji.</p>
          </div>
        </Card>
        <Card className="p-5">
          <SectionTitle icon={Info} title="Jak to działa" subtitle="Przejrzystość metodyki" />
          <ul className="space-y-2.5 text-xs text-slate-400 leading-relaxed list-disc pl-4">
            <li>Obciążenie CPU mierzone jest z liczników systemowych (<span className="mono">GetSystemTimes</span>), a zużycie procesów z różnicy czasu procesora między próbkami.</li>
            <li>„Zakończ proces” wysyła standardowe żądanie zakończenia. Procesy krytyczne systemu są zablokowane po stronie backendu.</li>
            <li>Zakończenie procesu nie jest możliwe do cofnięcia — niezapisane dane przepadają, dlatego zawsze wymagamy potwierdzenia.</li>
            <li>Program nie zmienia priorytetów procesów ani nie „optymalizuje” pamięci w sposób fikcyjny.</li>
          </ul>
        </Card>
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
        <p className="text-xs text-rose-200/80">Niezapisane dane w programie zostaną utracone. Tej operacji nie można cofnąć.</p>
      </ConfirmDialog>
    </div>
  );
}

function severityToneLabel(sev: string): string {
  const tone = severityTone(sev);
  return tone === 'bad' ? 'Wysoki priorytet' : tone === 'warn' ? 'Do rozważenia' : tone === 'good' ? 'Informacja' : 'Info';
}
