import { useCallback, useEffect, useMemo, useState } from 'react';
import { AlertTriangle, CheckCircle2, CircleSlash, Info, RefreshCw, RotateCcw, ShieldCheck, SlidersHorizontal, Undo2 } from 'lucide-react';
import { api } from '../api';
import type { TweakDefinition } from '../types';
import { Badge, Card, ConfirmDialog, LoadingBlock, SectionTitle, Spinner, StatCard, useToast } from '../ui';

interface PendingAction { tweak: TweakDefinition; kind: 'apply' | 'revert' }

export default function Tweaks() {
  const [tweaks, setTweaks] = useState<TweakDefinition[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [busyId, setBusyId] = useState<string | null>(null);
  const [pending, setPending] = useState<PendingAction | null>(null);
  const [running, setRunning] = useState(false);
  const toast = useToast();

  const load = useCallback(async (showLoader = false) => {
    if (showLoader) setLoading(true);
    try {
      setTweaks(await api.tweaks());
      setError(null);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Nie udało się odczytać ustawień');
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => { void load(); }, [load]);

  const confirmPending = async () => {
    if (!pending) return;
    setRunning(true);
    setBusyId(pending.tweak.id);
    try {
      const res = pending.kind === 'apply' ? await api.applyTweak(pending.tweak.id) : await api.revertTweak(pending.tweak.id);
      toast.push(res.success ? 'success' : 'error', res.success ? (pending.kind === 'apply' ? 'Ustawienie zastosowane' : 'Ustawienie przywrócone') : 'Nie udało się wykonać operacji', res.message);
      setPending(null);
      await load();
    } catch (err) {
      toast.push('error', 'Błąd', err instanceof Error ? err.message : undefined);
    } finally {
      setRunning(false);
      setBusyId(null);
    }
  };

  const grouped = useMemo(() => {
    const map = new Map<string, TweakDefinition[]>();
    for (const t of tweaks) {
      const list = map.get(t.category) ?? [];
      list.push(t);
      map.set(t.category, list);
    }
    return Array.from(map.entries());
  }, [tweaks]);

  if (loading) return <LoadingBlock label="Sprawdzanie stanu ustawień Windows..." />;

  const appliedCount = tweaks.filter((t) => t.state === 'applied').length;
  const revertibleCount = tweaks.filter((t) => t.canRevert).length;

  return (
    <div className="space-y-5">
      <div className="grid grid-cols-1 md:grid-cols-3 gap-4">
        <StatCard icon={SlidersHorizontal} label="Dostępne ustawienia" value={tweaks.length} sub="sprawdzone, odwracalne zmiany" tone="info" />
        <StatCard icon={CheckCircle2} label="Zastosowane" value={appliedCount} sub="aktualnie aktywne optymalizacje" tone={appliedCount > 0 ? 'good' : 'muted'} />
        <StatCard icon={Undo2} label="Możliwe do cofnięcia" value={revertibleCount} sub="zapisane kopie poprzednich wartości" tone={revertibleCount > 0 ? 'violet' : 'muted'} />
      </div>

      <div className="flex items-start gap-2.5 rounded-xl border border-cyan-400/15 bg-cyan-400/[0.04] px-4 py-3 text-xs text-slate-400 leading-relaxed">
        <ShieldCheck size={16} className="text-cyan-300 shrink-0 mt-0.5" />
        <span>Każda opcja używa prawdziwej zmiany w rejestrze użytkownika lub polecenia <span className="mono">powercfg</span>. Przed zastosowaniem zapisujemy poprzednią wartość, a przycisk „Cofnij” przywraca ją dokładnie. Nie wyłączamy Windows Defender, zapory ani Windows Update i nie modyfikujemy usług systemowych. Zmiany dotyczące wyglądu mogą wymagać ponownego zalogowania.</span>
      </div>

      {error && (
        <div className="rounded-xl border border-rose-500/30 bg-rose-500/10 px-4 py-3 text-sm text-rose-200 flex items-center justify-between gap-3">
          <span>{error}</span><button className="btn-secondary btn-sm" onClick={() => void load(true)}>Ponów</button>
        </div>
      )}

      {grouped.map(([category, list]) => (
        <div key={category}>
          <h2 className="text-[11px] font-semibold uppercase tracking-[0.16em] text-slate-500 px-1 mb-3">{category}</h2>
          <div className="grid grid-cols-1 xl:grid-cols-2 gap-4">
            {list.map((t) => {
              const applied = t.state === 'applied';
              return (
                <Card key={t.id} className={`p-5 flex flex-col transition-colors ${applied ? 'border-emerald-400/25' : ''}`}>
                  <div className="flex items-start justify-between gap-3">
                    <div className="min-w-0">
                      <div className="flex items-center gap-2 flex-wrap">
                        <h3 className="text-sm font-semibold text-slate-100">{t.name}</h3>
                        {applied ? <Badge tone="good" icon={CheckCircle2}>Zastosowano</Badge> : <Badge tone="muted" icon={CircleSlash}>Nie zastosowano</Badge>}
                      </div>
                      <p className="text-xs text-muted mt-1.5 leading-relaxed">{t.description}</p>
                    </div>
                  </div>

                  <div className="mt-3 rounded-xl border border-edge bg-black/20 px-3.5 py-2.5">
                    <div className="text-[10px] uppercase tracking-wider text-slate-500 mb-1">Aktualny stan</div>
                    <div className="text-xs text-slate-300 mono break-words">{t.stateDetail}</div>
                  </div>

                  <div className="flex items-start gap-2 mt-3 text-[11px] text-slate-500 leading-relaxed flex-1">
                    <Info size={13} className="shrink-0 mt-0.5" /><span>{t.whatItDoes}</span>
                  </div>

                  <div className="flex items-center justify-between gap-3 mt-4 pt-4 border-t border-edge/70">
                    <div className="flex items-center gap-2 flex-wrap">
                      <Badge tone={t.riskLevel.includes('Niskie') ? 'good' : 'warn'}>{t.riskLevel}</Badge>
                      {t.requiresAdmin && <Badge tone="warn" icon={AlertTriangle}>wymaga administratora</Badge>}
                      {t.canRevert && <Badge tone="violet" icon={Undo2}>kopia zapasowa</Badge>}
                    </div>
                    <div className="flex items-center gap-2 shrink-0">
                      {busyId === t.id && <Spinner size={15} className="text-cyan-300" />}
                      {t.canRevert && (
                        <button className="btn-secondary btn-sm" disabled={busyId !== null} onClick={() => setPending({ tweak: t, kind: 'revert' })}>
                          <RotateCcw size={13} />Cofnij
                        </button>
                      )}
                      {!applied && (
                        <button className="btn-primary btn-sm" disabled={!t.canApply || busyId !== null} title={!t.canApply && t.requiresAdmin ? 'Wymaga uprawnień administratora' : undefined}
                          onClick={() => setPending({ tweak: t, kind: 'apply' })}>
                          <CheckCircle2 size={13} />Zastosuj
                        </button>
                      )}
                    </div>
                  </div>
                </Card>
              );
            })}
          </div>
        </div>
      ))}

      <Card className="p-4 flex items-center justify-between gap-3">
        <span className="text-xs text-muted">Stan ustawień może zmienić się poza programem (np. w Panelu sterowania). Odśwież, aby odczytać aktualne wartości.</span>
        <button className="btn-secondary btn-sm shrink-0" onClick={() => void load(true)}><RefreshCw size={13} />Odśwież stan</button>
      </Card>

      <ConfirmDialog
        open={pending !== null}
        tone={pending?.kind === 'revert' ? 'primary' : 'primary'}
        title={pending?.kind === 'apply' ? 'Zastosować ustawienie?' : 'Cofnąć ustawienie?'}
        confirmLabel={running ? 'Wykonywanie...' : pending?.kind === 'apply' ? 'Zastosuj' : 'Przywróć poprzednią wartość'}
        busy={running}
        onCancel={() => setPending(null)}
        onConfirm={() => void confirmPending()}
      >
        {pending && (
          <>
            <p className="text-slate-100 font-medium">{pending.tweak.name}</p>
            <p className="text-xs text-slate-400">{pending.kind === 'apply' ? pending.tweak.whatItDoes : 'Zostanie przywrócona dokładna wartość sprzed zmiany, zapisana w kopii zapasowej.'}</p>
            {pending.kind === 'apply' && pending.tweak.requiresAdmin && (
              <div className="flex gap-2 rounded-lg border border-amber-400/25 bg-amber-400/[0.06] px-3 py-2 text-xs text-amber-200"><AlertTriangle size={14} className="shrink-0 mt-0.5" />Ta zmiana wymaga uprawnień administratora.</div>
            )}
          </>
        )}
      </ConfirmDialog>
    </div>
  );
}
