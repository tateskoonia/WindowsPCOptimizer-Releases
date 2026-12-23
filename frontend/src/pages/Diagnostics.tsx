import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import {
  AlertTriangle, ChevronDown, ChevronUp, Circle, CircleSlash, Clock, FileCheck2, Info, Play, Save, ShieldAlert,
  ShieldCheck, Sparkles, Stethoscope, XCircle, CheckCircle2, RefreshCw,
} from 'lucide-react';
import { api } from '../api';
import type { DiagnosticCatalogEntry, DiagnosticCheck, DiagnosticJob, DiagnosticReport } from '../types';
import { Badge, Card, LoadingBlock, ProgressBar, SectionTitle, Spinner, StatCard, useToast, type Tone } from '../ui';
import { formatDateTime, formatNumber, severityLabel, severityTone } from '../format';

function resultTone(status: string): Tone {
  switch (status) {
    case 'ok': return 'good';
    case 'info': return 'info';
    case 'warning': return 'warn';
    case 'error': return 'bad';
    case 'unavailable': return 'muted';
    default: return 'muted';
  }
}

function ResultIcon({ status, size = 18 }: { status: string; size?: number }) {
  switch (status) {
    case 'ok': return <CheckCircle2 size={size} className="text-emerald-300" />;
    case 'info': return <Info size={size} className="text-cyan-300" />;
    case 'warning': return <AlertTriangle size={size} className="text-amber-300" />;
    case 'error': return <XCircle size={size} className="text-rose-300" />;
    case 'unavailable': return <CircleSlash size={size} className="text-slate-400" />;
    default: return <Circle size={size} className="text-slate-500" />;
  }
}

export default function Diagnostics() {
  const [catalog, setCatalog] = useState<DiagnosticCatalogEntry[]>([]);
  const [jobs, setJobs] = useState<Record<string, DiagnosticJob>>({});
  const [running, setRunning] = useState<Record<string, string>>({});
  const [reports, setReports] = useState<DiagnosticReport[]>([]);
  const [expanded, setExpanded] = useState<Set<string>>(new Set());
  const [expandedReports, setExpandedReports] = useState<Set<number>>(new Set());
  const [loading, setLoading] = useState(true);
  const [startingAll, setStartingAll] = useState(false);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const runningRef = useRef(running);
  runningRef.current = running;
  const toast = useToast();

  const loadAll = useCallback(async () => {
    try {
      const [cat, reps] = await Promise.all([api.diagnosticsCatalog(), api.diagnosticReports()]);
      setCatalog(cat.catalog);
      setReports(reps);
      const restored: Record<string, DiagnosticJob> = {};
      const runningRestored: Record<string, string> = {};
      for (const job of cat.recentJobs) {
        if (!restored[job.checkId] || new Date(job.startedAt) > new Date(restored[job.checkId].startedAt)) restored[job.checkId] = job;
      }
      for (const job of Object.values(restored)) if (job.status === 'running') runningRestored[job.id] = job.checkId;
      setJobs(restored);
      setRunning(runningRestored);
      setError(null);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Nie udało się wczytać diagnostyki');
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => { void loadAll(); }, [loadAll]);

  const runningKey = useMemo(() => Object.keys(running).sort().join(','), [running]);

  useEffect(() => {
    if (!runningKey) return;
    let cancelled = false;
    const poll = async () => {
      const entries = Object.entries(runningRef.current);
      for (const [jobId, checkId] of entries) {
        try {
          const job = await api.diagnosticJob(jobId);
          if (cancelled) return;
          if (job.status === 'running') {
            setJobs((prev) => ({ ...prev, [checkId]: job }));
          } else {
            setJobs((prev) => ({ ...prev, [checkId]: job }));
            setRunning((prev) => { const next = { ...prev }; delete next[jobId]; return next; });
            const entry = catalog.find((c) => c.id === checkId);
            if (job.status === 'completed' && job.result) {
              const tone = resultTone(job.result.status);
              toast.push(tone === 'bad' ? 'error' : tone === 'warn' ? 'info' : 'success', `${entry?.name ?? checkId}: ${severityLabel[job.result.status] ?? job.result.status}`, job.result.summary);
            } else {
              toast.push('error', `${entry?.name ?? checkId}: błąd`, job.error ?? 'Nieznany błąd');
            }
          }
        } catch (err) {
          if (cancelled) return;
          setRunning((prev) => { const next = { ...prev }; delete next[jobId]; return next; });
          toast.push('error', 'Błąd pobierania wyniku', err instanceof Error ? err.message : undefined);
        }
      }
    };
    void poll();
    const timer = window.setInterval(() => void poll(), 800);
    return () => { cancelled = true; window.clearInterval(timer); };
  }, [runningKey, catalog, toast]);

  const startCheck = async (checkId: string) => {
    try {
      const job = await api.runDiagnostic(checkId);
      setJobs((prev) => ({ ...prev, [checkId]: job }));
      setRunning((prev) => ({ ...prev, [job.id]: checkId }));
    } catch (err) {
      toast.push('error', 'Nie udało się uruchomić diagnostyki', err instanceof Error ? err.message : undefined);
    }
  };

  const startAll = async () => {
    setStartingAll(true);
    try {
      const started = await api.runAllDiagnostics();
      setJobs((prev) => {
        const next = { ...prev };
        for (const job of started) next[job.checkId] = job;
        return next;
      });
      setRunning((prev) => {
        const next = { ...prev };
        for (const job of started) next[job.id] = job.checkId;
        return next;
      });
      toast.push('info', 'Uruchomiono wszystkie kontrole', 'Długie testy (SFC, DISM, CHKDSK) mogą potrwać kilka–kilkanaście minut.');
    } catch (err) {
      toast.push('error', 'Nie udało się uruchomić kontroli', err instanceof Error ? err.message : undefined);
    } finally {
      setStartingAll(false);
    }
  };

  const saveReport = async () => {
    setSaving(true);
    try {
      const report = await api.saveDiagnosticReport();
      toast.push('success', `Zapisano raport #${report.id}`, report.summary);
      setReports(await api.diagnosticReports());
      setExpandedReports((prev) => new Set(prev).add(report.id));
    } catch (err) {
      toast.push('error', 'Nie udało się zapisać raportu', err instanceof Error ? err.message : undefined);
    } finally {
      setSaving(false);
    }
  };

  const toggleExpanded = (checkId: string) => setExpanded((prev) => {
    const next = new Set(prev); if (next.has(checkId)) next.delete(checkId); else next.add(checkId); return next;
  });

  const toggleReport = (id: number) => setExpandedReports((prev) => {
    const next = new Set(prev); if (next.has(id)) next.delete(id); else next.add(id); return next;
  });

  const refresh = async () => {
    const reps = await api.diagnosticReports().catch(() => reports);
    setReports(reps);
  };

  const completed = catalog.filter((c) => jobs[c.id]?.status === 'completed' && jobs[c.id].result).map((c) => jobs[c.id].result as DiagnosticCheck);
  const warnCount = completed.filter((c) => c.status === 'warning').length;
  const errCount = completed.filter((c) => c.status === 'error').length;
  const runningCount = Object.keys(running).length;

  if (loading) return <LoadingBlock label="Przygotowywanie narzędzi diagnostycznych..." />;

  return (
    <div className="space-y-5">
      <div className="grid grid-cols-2 xl:grid-cols-5 gap-4">
        <StatCard icon={Stethoscope} label="Dostępne kontrole" value={catalog.length} sub="realne narzędzia i zapytania Windows" tone="info" />
        <StatCard icon={CheckCircle2} label="Zakończone (sesja)" value={completed.length} sub={`${runningCount} w trakcie`} tone={completed.length > 0 ? 'good' : 'muted'} />
        <StatCard icon={AlertTriangle} label="Ostrzeżenia" value={warnCount} sub="wymagają uwagi" tone={warnCount > 0 ? 'warn' : 'muted'} />
        <StatCard icon={XCircle} label="Błędy" value={errCount} sub="pilne problemy" tone={errCount > 0 ? 'bad' : 'muted'} />
        <div className="card p-4 flex flex-col justify-between gap-3">
          <div className="flex items-center gap-2">
            <button className="btn-primary btn-sm flex-1" onClick={() => void startAll()} disabled={startingAll || runningCount > 0}>
              {startingAll ? <Spinner size={14} /> : <Play size={14} />}Uruchom wszystkie
            </button>
          </div>
          <button className="btn-secondary btn-sm w-full" onClick={() => void saveReport()} disabled={saving || completed.length === 0}>
            {saving ? <Spinner size={14} /> : <Save size={14} />}Zapisz raport
          </button>
        </div>
      </div>

      {error && (
        <div className="rounded-xl border border-rose-500/30 bg-rose-500/10 px-4 py-3 text-sm text-rose-200 flex items-center justify-between gap-3">
          <span>{error}</span><button className="btn-secondary btn-sm" onClick={() => void loadAll()}>Ponów</button>
        </div>
      )}

      <div className="flex items-start gap-2.5 rounded-xl border border-cyan-400/15 bg-cyan-400/[0.04] px-4 py-3 text-xs text-slate-400 leading-relaxed">
        <ShieldCheck size={16} className="text-cyan-300 shrink-0 mt-0.5" />
        <span>Diagnostyka jest <b className="text-slate-300">tylko do odczytu</b> — żadna kontrola nie naprawia ani nie modyfikuje systemu. SFC, DISM i CHKDSK wymagają uprawnień administratora i działają w tle; możesz swobodnie przechodzić do innych modułów. Wyniki zapisujesz w raportach z rekomendacjami.</span>
      </div>

      <div className="space-y-3">
        {catalog.map((entry) => {
          const job = jobs[entry.id];
          const isRunning = job?.status === 'running';
          const result = job?.status === 'completed' ? job.result : null;
          const isOpen = expanded.has(entry.id);
          return (
            <Card key={entry.id} className={`p-5 ${isRunning ? 'border-cyan-400/30' : ''}`}>
              <div className="flex flex-col md:flex-row md:items-start gap-4">
                <div className={`rounded-xl p-2.5 shrink-0 ${isRunning ? 'bg-cyan-400/10 text-cyan-300' : result ? 'bg-white/[0.04]' : 'bg-white/[0.03]'}`}>
                  {isRunning ? <Spinner size={20} className="text-cyan-300" /> : result ? <ResultIcon status={result.status} size={20} /> : <Circle size={20} className="text-slate-500" />}
                </div>
                <div className="flex-1 min-w-0">
                  <div className="flex items-center gap-2 flex-wrap">
                    <h3 className="text-sm font-semibold text-slate-100">{entry.name}</h3>
                    {entry.isLong && <Badge tone="violet" icon={Clock}>długi test</Badge>}
                    {entry.requiresAdmin && <Badge tone="warn" icon={ShieldAlert}>wymaga administratora</Badge>}
                    {result && <Badge tone={resultTone(result.status)}>{severityLabel[result.status] ?? result.status}</Badge>}
                    {job?.status === 'failed' && <Badge tone="bad" icon={XCircle}>Błąd</Badge>}
                  </div>
                  <p className="text-xs text-muted mt-1 leading-relaxed">{entry.description}</p>

                  {isRunning && (
                    <div className="mt-3">
                      <ProgressBar value={job?.progressPercent ?? 0} tone="info" />
                      <div className="flex justify-between text-[11px] text-slate-500 mt-1.5">
                        <span>{job?.message ?? 'W trakcie...'}</span><span>{job?.progressPercent ?? 0}%</span>
                      </div>
                    </div>
                  )}

                  {job?.status === 'failed' && <div className="mt-3 text-xs text-rose-300">{job.error}</div>}

                  {result && (
                    <div className="mt-3">
                      <div className="text-sm text-slate-300">{result.summary}</div>
                      <button className="btn-ghost btn-sm mt-2 -ml-2 text-cyan-300" onClick={() => toggleExpanded(entry.id)}>
                        {isOpen ? <ChevronUp size={14} /> : <ChevronDown size={14} />}{isOpen ? 'Ukryj szczegóły' : 'Pokaż szczegóły i zalecenia'}
                      </button>
                      {isOpen && (
                        <div className="mt-2 space-y-3 rounded-xl border border-edge bg-black/20 p-4">
                          {result.details.length > 0 && (
                            <div>
                              <div className="text-[10px] uppercase tracking-wider text-slate-500 mb-1.5">Szczegóły</div>
                              <ul className="space-y-1.5 text-xs text-slate-300 leading-relaxed">
                                {result.details.map((d, i) => <li key={i} className="flex gap-2"><span className="text-slate-600">•</span><span className="break-words">{d}</span></li>)}
                              </ul>
                            </div>
                          )}
                          {result.recommendations.length > 0 && (
                            <div>
                              <div className="text-[10px] uppercase tracking-wider text-amber-400/80 mb-1.5">Rekomendacje</div>
                              <ul className="space-y-1.5 text-xs text-amber-100/90 leading-relaxed">
                                {result.recommendations.map((r, i) => <li key={i} className="flex gap-2"><Sparkles size={12} className="shrink-0 mt-0.5 text-amber-300" /><span>{r}</span></li>)}
                              </ul>
                            </div>
                          )}
                          <div className="text-[11px] text-slate-500">Zakończono: {formatDateTime(result.completedAt)}</div>
                        </div>
                      )}
                    </div>
                  )}
                </div>
                <div className="shrink-0">
                  <button className="btn-secondary btn-sm" onClick={() => void startCheck(entry.id)} disabled={isRunning || runningCount > 0 && isRunning}>
                    {isRunning ? <Spinner size={13} /> : <Play size={13} />}{isRunning ? 'W trakcie...' : result || job ? 'Uruchom ponownie' : 'Uruchom'}
                  </button>
                </div>
              </div>
            </Card>
          );
        })}
      </div>

      <Card className="p-5">
        <SectionTitle icon={FileCheck2} title="Raporty diagnostyczne" subtitle="Zapisane wyniki kontroli wraz z oceną i rekomendacjami"
          right={<button className="btn-secondary btn-sm" onClick={() => void refresh()}><RefreshCw size={13} />Odśwież</button>} />
        {reports.length === 0 ? (
          <p className="text-sm text-muted py-6 text-center">Nie zapisano jeszcze żadnego raportu. Uruchom kontrole i kliknij „Zapisz raport”.</p>
        ) : (
          <div className="space-y-2.5">
            {reports.map((r) => {
              const open = expandedReports.has(r.id);
              const tone = r.healthScore >= 85 ? 'good' : r.healthScore >= 70 ? 'info' : r.healthScore >= 50 ? 'warn' : 'bad';
              return (
                <div key={r.id} className="rounded-xl border border-edge bg-white/[0.02]">
                  <button className="w-full flex items-center gap-4 px-4 py-3.5 text-left" onClick={() => toggleReport(r.id)}>
                    <span className="rounded-lg bg-white/[0.04] p-2 text-slate-300"><FileCheck2 size={16} /></span>
                    <div className="flex-1 min-w-0">
                      <div className="flex items-center gap-2 flex-wrap">
                        <span className="text-sm font-medium text-slate-100">Raport #{r.id}</span>
                        <Badge tone={tone}>Ocena {formatNumber(r.healthScore, 0)}/100</Badge>
                        <span className="text-[11px] text-slate-500">{formatDateTime(r.createdAt)}</span>
                      </div>
                      <p className="text-xs text-muted mt-1 truncate">{r.summary}</p>
                    </div>
                    {open ? <ChevronUp size={16} className="text-slate-400 shrink-0" /> : <ChevronDown size={16} className="text-slate-400 shrink-0" />}
                  </button>
                  {open && (
                    <div className="px-4 pb-4 space-y-2.5 border-t border-edge pt-4">
                      {r.checks.map((c) => (
                        <div key={c.id} className="rounded-xl border border-edge bg-black/20 p-3.5">
                          <div className="flex items-center gap-2 flex-wrap">
                            <ResultIcon status={c.status} size={16} />
                            <span className="text-sm font-medium text-slate-100">{c.name}</span>
                            <Badge tone={resultTone(c.status)}>{severityLabel[c.status] ?? c.status}</Badge>
                            <span className="text-[11px] text-slate-500 ml-auto">{formatDateTime(c.completedAt)}</span>
                          </div>
                          <p className="text-xs text-slate-300 mt-2">{c.summary}</p>
                          {c.details.length > 0 && <ul className="mt-2 space-y-1 text-[11px] text-slate-400 leading-relaxed">{c.details.map((d, i) => <li key={i}>• {d}</li>)}</ul>}
                          {c.recommendations.length > 0 && (
                            <ul className="mt-2 space-y-1 text-[11px] text-amber-100/80 leading-relaxed">{c.recommendations.map((rec, i) => <li key={i}>→ {rec}</li>)}</ul>
                          )}
                        </div>
                      ))}
                    </div>
                  )}
                </div>
              );
            })}
          </div>
        )}
      </Card>
    </div>
  );
}
