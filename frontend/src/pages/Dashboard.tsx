import { useCallback, useEffect, useState } from 'react';
import {
  Activity, AlertTriangle, CheckCircle2, Clock, Cpu, Gauge, HardDrive, Info, MemoryStick, Monitor as MonitorIcon,
  RefreshCw, Thermometer, Zap, type LucideIcon,
} from 'lucide-react';
import { api } from '../api';
import type { SystemOverview } from '../types';
import type { PageId } from '../Sidebar';
import { Badge, Card, LoadingBlock, ProgressBar, SectionTitle, Spinner, StatCard, toneForPercent, useToast, type Tone } from '../ui';
import { formatBytes, formatDateTime, formatNumber, formatUptime, severityTone } from '../format';

function scoreTone(score: number): Tone {
  if (score >= 85) return 'good';
  if (score >= 70) return 'info';
  if (score >= 50) return 'warn';
  return 'bad';
}

const severityIcon: Record<string, LucideIcon> = { high: AlertTriangle, medium: Info, low: CheckCircle2 };

function HealthRing({ score, tone }: { score: number; tone: Tone }) {
  const radius = 62;
  const circumference = 2 * Math.PI * radius;
  const offset = circumference * (1 - Math.min(100, Math.max(0, score)) / 100);
  const stroke = tone === 'good' ? '#34d399' : tone === 'info' ? '#22d3ee' : tone === 'warn' ? '#fbbf24' : '#f87171';
  return (
    <div className="relative h-[164px] w-[164px] shrink-0">
      <svg viewBox="0 0 160 160" className="h-full w-full -rotate-90">
        <circle cx="80" cy="80" r={radius} fill="none" stroke="rgba(255,255,255,0.06)" strokeWidth="11" />
        <circle cx="80" cy="80" r={radius} fill="none" stroke={stroke} strokeWidth="11" strokeLinecap="round"
          strokeDasharray={circumference} strokeDashoffset={offset} style={{ transition: 'stroke-dashoffset 900ms ease', filter: `drop-shadow(0 0 8px ${stroke}66)` }} />
      </svg>
      <div className="absolute inset-0 flex flex-col items-center justify-center">
        <span className="text-[38px] font-semibold tracking-tight text-slate-50 leading-none">{Math.round(score)}</span>
        <span className="text-[10px] uppercase tracking-[0.2em] text-slate-500 mt-1.5">na 100</span>
      </div>
    </div>
  );
}

export default function Dashboard({ onNavigate }: { onNavigate: (p: PageId) => void }) {
  const [data, setData] = useState<SystemOverview | null>(null);
  const [loading, setLoading] = useState(true);
  const [refreshing, setRefreshing] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const toast = useToast();

  const load = useCallback(async (manual = false) => {
    if (manual) setRefreshing(true);
    try {
      const next = await api.overview();
      setData(next);
      setError(null);
    } catch (err) {
      const message = err instanceof Error ? err.message : 'Nieznany błąd';
      setError(message);
      if (manual) toast.push('error', 'Nie udało się odświeżyć danych', message);
    } finally {
      setLoading(false);
      setRefreshing(false);
    }
  }, [toast]);

  useEffect(() => {
    void load();
    const timer = window.setInterval(() => { if (!document.hidden) void load(); }, 6000);
    return () => window.clearInterval(timer);
  }, [load]);

  if (loading) return <LoadingBlock label="Analizowanie kondycji systemu..." />;
  if (error && !data) {
    return (
      <Card className="p-8 text-center">
        <AlertTriangle className="mx-auto text-rose-300 mb-3" size={30} />
        <h2 className="text-slate-100 font-medium">Nie udało się pobrać danych systemu</h2>
        <p className="text-sm text-muted mt-1.5">{error}</p>
        <button className="btn-primary mt-5" onClick={() => void load(true)}><RefreshCw size={15} />Spróbuj ponownie</button>
      </Card>
    );
  }
  if (!data) return null;

  const tone = scoreTone(data.healthScore);
  const totalDisk = data.disks.reduce((a, d) => a + d.totalBytes, 0);
  const freeDisk = data.disks.reduce((a, d) => a + d.freeBytes, 0);
  const usedDiskPercent = totalDisk > 0 ? ((totalDisk - freeDisk) / totalDisk) * 100 : 0;
  const gpu = data.gpus[0];
  const primaryDisk = [...data.disks].sort((a, b) => b.usedPercent - a.usedPercent)[0];

  return (
    <div className="space-y-5">
      <Card className="p-6 relative overflow-hidden">
        <div className="absolute -right-24 -top-24 h-64 w-64 rounded-full bg-cyan-400/[0.06] blur-3xl pointer-events-none" />
        <div className="flex flex-col lg:flex-row lg:items-center gap-6 relative">
          <HealthRing score={data.healthScore} tone={tone} />
          <div className="flex-1 min-w-0">
            <div className="flex items-center gap-2.5 flex-wrap">
              <h2 className="text-[22px] font-semibold tracking-tight text-slate-50">Kondycja systemu: {data.healthLabel}</h2>
              <Badge tone={tone}>{Math.round(data.healthScore)}/100</Badge>
            </div>
            <p className="text-sm text-slate-400 mt-2 leading-relaxed max-w-2xl">{data.healthSummary}</p>
            <div className="flex flex-wrap items-center gap-x-5 gap-y-2 mt-4 text-xs text-muted">
              <span className="inline-flex items-center gap-1.5"><MonitorIcon size={13} />{data.machineName}</span>
              <span>{data.osName}</span>
              <span>{data.osVersion}</span>
              <span className="inline-flex items-center gap-1.5"><Clock size={13} />Uruchomiony od {formatDateTime(data.bootTime)} ({formatUptime(data.uptimeSeconds)})</span>
            </div>
          </div>
          <div className="flex items-center gap-2 lg:flex-col lg:items-end">
            <button className="btn-secondary" onClick={() => void load(true)} disabled={refreshing}>
              {refreshing ? <Spinner size={15} /> : <RefreshCw size={15} />}Odśwież
            </button>
            <span className="text-[11px] text-slate-500">Aktualizacja: {formatDateTime(data.collectedAt)}</span>
          </div>
        </div>
      </Card>

      <div className="grid grid-cols-1 sm:grid-cols-2 xl:grid-cols-4 gap-4">
        <StatCard icon={Cpu} label="Procesor" value={`${formatNumber(data.cpu.currentLoadPercent, 1)}%`}
          sub={`${data.cpu.name} · ${data.cpu.logicalCores} wątków`} tone={toneForPercent(data.cpu.currentLoadPercent)} progress={data.cpu.currentLoadPercent} />
        <StatCard icon={MemoryStick} label="Pamięć RAM" value={`${formatNumber(data.memory.usedPercent, 1)}%`}
          sub={`${formatBytes(data.memory.usedBytes)} z ${formatBytes(data.memory.totalBytes)} · wolne ${formatBytes(data.memory.availableBytes)}`}
          tone={toneForPercent(data.memory.usedPercent)} progress={data.memory.usedPercent} />
        <StatCard icon={Gauge} label="Karta graficzna" value={gpu?.utilizationPercent != null ? `${formatNumber(gpu.utilizationPercent, 1)}%` : '—'}
          sub={gpu ? `${gpu.name}${gpu.adapterMemoryUsedBytes != null ? ` · ${formatBytes(gpu.adapterMemoryUsedBytes)} VRAM` : ''}` : 'Brak danych'}
          tone={gpu?.utilizationPercent != null ? toneForPercent(gpu.utilizationPercent) : 'info'} progress={gpu?.utilizationPercent ?? undefined} />
        <StatCard icon={HardDrive} label="Dyski" value={`${formatNumber(usedDiskPercent, 1)}%`}
          sub={`Wolne ${formatBytes(freeDisk)} z ${formatBytes(totalDisk)}`} tone={toneForPercent(usedDiskPercent)} progress={usedDiskPercent} />
      </div>

      <div className="grid grid-cols-1 xl:grid-cols-3 gap-5">
        <Card className="p-5 xl:col-span-2">
          <SectionTitle icon={Zap} title="Szybkie optymalizacje" subtitle="Działania oparte na aktualnych pomiarach systemu" />
          <div className="space-y-2.5">
            {data.recommendations.map((rec) => {
              const recTone = severityTone(rec.severity) as Tone;
              const Icon = severityIcon[rec.severity] ?? Info;
              return (
                <div key={rec.id} className="flex flex-col sm:flex-row sm:items-center gap-3 rounded-xl border border-edge bg-white/[0.02] p-4 hover:border-edge2 transition-colors">
                  <div className={`rounded-xl p-2.5 shrink-0 ${recTone === 'bad' ? 'bg-rose-400/10 text-rose-300' : recTone === 'warn' ? 'bg-amber-400/10 text-amber-300' : 'bg-emerald-400/10 text-emerald-300'}`}>
                    <Icon size={18} />
                  </div>
                  <div className="flex-1 min-w-0">
                    <div className="flex items-center gap-2 flex-wrap">
                      <span className="text-sm font-medium text-slate-100">{rec.title}</span>
                      <Badge tone={recTone}>{rec.severity === 'high' ? 'Wysoki priorytet' : rec.severity === 'medium' ? 'Sugerowane' : 'Informacja'}</Badge>
                    </div>
                    <p className="text-xs text-muted mt-1 leading-relaxed">{rec.description}</p>
                  </div>
                  {rec.navigation && rec.navigation !== 'none' && (
                    <button className="btn-secondary btn-sm shrink-0" onClick={() => onNavigate(rec.navigation as PageId)}>
                      Przejdź
                    </button>
                  )}
                </div>
              );
            })}
          </div>
        </Card>

        <div className="space-y-5">
          <Card className="p-5">
            <SectionTitle icon={HardDrive} title="Dyski" subtitle={primaryDisk ? `Najbardziej zapełniony: ${primaryDisk.mount} (${formatNumber(primaryDisk.usedPercent, 1)}%)` : undefined} />
            <div className="space-y-4">
              {data.disks.map((disk) => (
                <div key={disk.mount}>
                  <div className="flex items-center justify-between text-sm mb-1.5">
                    <span className="font-medium text-slate-200">{disk.mount} <span className="text-muted font-normal">· {disk.label} ({disk.fileSystem})</span></span>
                    <span className="text-xs text-muted">{formatBytes(disk.freeBytes)} wolne</span>
                  </div>
                  <ProgressBar value={disk.usedPercent} tone={toneForPercent(disk.usedPercent)} />
                  <div className="flex justify-between text-[11px] text-slate-500 mt-1">
                    <span>Zajęte {formatNumber(disk.usedPercent, 1)}%</span>
                    <span>{formatBytes(disk.totalBytes)} łącznie</span>
                  </div>
                </div>
              ))}
              {data.disks.length === 0 && <p className="text-sm text-muted">Nie znaleziono dysków.</p>}
            </div>
          </Card>

          <Card className="p-5">
            <SectionTitle icon={Thermometer} title="Temperatury podzespołów" />
            {data.temperatures.length > 0 ? (
              <div className="space-y-2.5">
                {data.temperatures.map((t) => {
                  const tTone = t.celsius >= 90 ? 'bad' : t.celsius >= 80 ? 'warn' : 'good';
                  return (
                    <div key={t.sensor} className="flex items-center justify-between gap-3">
                      <span className="text-sm text-slate-300 truncate" title={t.sensor}>{t.sensor}</span>
                      <Badge tone={tTone}>{formatNumber(t.celsius, 1)} °C</Badge>
                    </div>
                  );
                })}
                <p className="text-[11px] text-slate-500 leading-relaxed pt-1">{data.temperatureStatus}</p>
              </div>
            ) : (
              <div className="flex gap-2.5 text-xs text-muted leading-relaxed">
                <Info size={15} className="shrink-0 mt-0.5 text-slate-500" />
                <span>{data.temperatureStatus}</span>
              </div>
            )}
          </Card>
        </div>
      </div>

      <div className="grid grid-cols-1 lg:grid-cols-2 gap-5">
        <Card className="p-5">
          <SectionTitle icon={Gauge} title="Karta graficzna" subtitle="Dane z WMI i liczników wydajności GPU" />
          <div className="space-y-3">
            {data.gpus.map((g, idx) => (
              <div key={`${g.name}-${idx}`} className="rounded-xl border border-edge bg-white/[0.02] p-4">
                <div className="flex items-center justify-between gap-3">
                  <span className="text-sm font-medium text-slate-100">{g.name}</span>
                  {g.utilizationPercent != null && <Badge tone={toneForPercent(g.utilizationPercent)}>{formatNumber(g.utilizationPercent, 1)}% obciążenia</Badge>}
                </div>
                <div className="text-xs text-muted mt-1.5 space-y-0.5">
                  {g.driverVersion && <div>Sterownik: {g.driverVersion}</div>}
                  {g.adapterMemoryUsedBytes != null && <div>Pamięć dedykowana w użyciu: {formatBytes(g.adapterMemoryUsedBytes)}</div>}
                  {g.utilizationPercent == null && <div>Liczniki obciążenia GPU nie są dostępne dla tego sterownika — wyświetlana jest tylko nazwa karty.</div>}
                </div>
              </div>
            ))}
          </div>
        </Card>

        <Card className="p-5">
          <SectionTitle icon={Activity} title="Pamięć i procesor" subtitle="Szczegóły bieżącego obciążenia" />
          <div className="space-y-4">
            <div>
              <div className="flex justify-between text-sm mb-1.5"><span className="text-slate-300">Pamięć fizyczna</span><span className="text-muted text-xs">{formatBytes(data.memory.usedBytes)} / {formatBytes(data.memory.totalBytes)}</span></div>
              <ProgressBar value={data.memory.usedPercent} tone={toneForPercent(data.memory.usedPercent)} />
            </div>
            <div>
              <div className="flex justify-between text-sm mb-1.5"><span className="text-slate-300">Pamięć wirtualna (zobowiązania)</span><span className="text-muted text-xs">{formatBytes(data.memory.commitTotalBytes)} / {formatBytes(data.memory.commitLimitBytes)}</span></div>
              <ProgressBar value={data.memory.commitLimitBytes > 0 ? (data.memory.commitTotalBytes / data.memory.commitLimitBytes) * 100 : 0} tone="info" />
            </div>
            <div className="grid grid-cols-2 gap-3 pt-1">
              <div className="rounded-xl border border-edge bg-white/[0.02] p-3">
                <div className="text-[11px] uppercase tracking-wider text-muted">Pamięć podręczna systemu</div>
                <div className="text-lg font-semibold text-slate-100 mt-1">{formatBytes(data.memory.cachedBytes)}</div>
              </div>
              <div className="rounded-xl border border-edge bg-white/[0.02] p-3">
                <div className="text-[11px] uppercase tracking-wider text-muted">Taktowanie CPU (max)</div>
                <div className="text-lg font-semibold text-slate-100 mt-1">{data.cpu.maxClockMhz > 0 ? `${formatNumber(data.cpu.maxClockMhz)} MHz` : '—'}</div>
              </div>
            </div>
          </div>
        </Card>
      </div>
    </div>
  );
}
