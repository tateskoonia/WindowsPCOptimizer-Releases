import { useCallback, useEffect, useMemo, useState } from 'react';
import {
  AlertTriangle, CheckCircle2, Database, Eye, FileText, FolderOpen, HardDrive, Info, RefreshCw, ShieldCheck, Sparkles, Trash2,
} from 'lucide-react';
import { api } from '../api';
import type { CleanResult, CleanerScanResult, CleanupCategory, DiskInfo, DiskUsageResult } from '../types';
import { Badge, Card, ConfirmDialog, EmptyState, LoadingBlock, Modal, ProgressBar, SectionTitle, Spinner, StatCard, toneForPercent, useToast } from '../ui';
import { formatBytes, formatDateTime, formatNumber, truncateMiddle } from '../format';

function categoryIcon(id: string) {
  if (id === 'recycle-bin') return Trash2;
  if (id === 'browser-cache') return Database;
  if (id.includes('temp')) return FileText;
  return FolderOpen;
}

export default function Cleaner() {
  const [scan, setScan] = useState<CleanerScanResult | null>(null);
  const [selected, setSelected] = useState<Set<string>>(new Set());
  const [scanning, setScanning] = useState(true);
  const [cleaning, setCleaning] = useState(false);
  const [preview, setPreview] = useState<CleanupCategory | null>(null);
  const [confirmOpen, setConfirmOpen] = useState(false);
  const [result, setResult] = useState<CleanResult | null>(null);
  const [error, setError] = useState<string | null>(null);

  const [disks, setDisks] = useState<DiskInfo[]>([]);
  const [diskRoot, setDiskRoot] = useState('C:\\');
  const [diskUsage, setDiskUsage] = useState<DiskUsageResult | null>(null);
  const [diskBusy, setDiskBusy] = useState(false);
  const toast = useToast();

  const runScan = useCallback(async (force: boolean) => {
    setScanning(true);
    setError(null);
    try {
      const data = await api.cleanerScan(force);
      setScan(data);
      setSelected(new Set(data.categories.filter((c) => c.selectedByDefault && c.canDelete).map((c) => c.id)));
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Nie udało się przeskanować systemu');
    } finally {
      setScanning(false);
    }
  }, []);

  useEffect(() => {
    void runScan(true);
    api.overview().then((o) => {
      setDisks(o.disks);
      if (o.disks.length > 0) setDiskRoot(`${o.disks[0].mount}\\`);
    }).catch(() => undefined);
  }, [runScan]);

  const toggle = (id: string) => {
    setSelected((prev) => {
      const next = new Set(prev);
      if (next.has(id)) next.delete(id); else next.add(id);
      return next;
    });
  };

  const selectedCategories = useMemo(() => (scan?.categories ?? []).filter((c) => selected.has(c.id) && c.canDelete), [scan, selected]);
  const selectedBytes = selectedCategories.reduce((a, c) => a + c.totalBytes, 0);
  const selectedItems = selectedCategories.reduce((a, c) => a + c.itemCount, 0);

  const runClean = async () => {
    setCleaning(true);
    try {
      const res = await api.cleanerClean({ categoryIds: selectedCategories.map((c) => c.id), confirmed: true });
      setConfirmOpen(false);
      setResult(res);
      toast.push(res.totalFilesDeleted > 0 ? 'success' : 'info', res.totalFilesDeleted > 0 ? 'Czyszczenie zakończone' : 'Nic nie usunięto', res.message);
      await runScan(true);
    } catch (err) {
      toast.push('error', 'Błąd czyszczenia', err instanceof Error ? err.message : undefined);
    } finally {
      setCleaning(false);
    }
  };

  const analyzeDisk = async () => {
    setDiskBusy(true);
    setDiskUsage(null);
    try {
      const data = await api.diskUsage(diskRoot);
      setDiskUsage(data);
      if (data.error) toast.push('error', 'Nie udało się przeanalizować dysku', data.error);
    } catch (err) {
      toast.push('error', 'Błąd analizy dysku', err instanceof Error ? err.message : undefined);
    } finally {
      setDiskBusy(false);
    }
  };

  if (scanning && !scan) return <LoadingBlock label="Skanowanie plików tymczasowych, cache i Kosza..." />;

  const total = scan?.totalReclaimableBytes ?? 0;

  return (
    <div className="space-y-5">
      <div className="grid grid-cols-1 md:grid-cols-3 gap-4">
        <StatCard icon={Sparkles} label="Do odzyskania łącznie" value={formatBytes(total)} sub={`${scan?.categories.reduce((a, c) => a + c.itemCount, 0) ?? 0} elementów w ${scan?.categories.filter((c) => c.itemCount > 0).length ?? 0} kategoriach`} tone="info" />
        <StatCard icon={Trash2} label="Zaznaczono do usunięcia" value={formatBytes(selectedBytes)} sub={`${selectedItems} elementów · ${selectedCategories.length} kategorii`} tone={selectedBytes > 0 ? 'warn' : 'muted'} />
        <StatCard icon={ShieldCheck} label="Ostatnie skanowanie" value={scan ? formatDateTime(scan.scannedAt).split(', ')[1] ?? formatDateTime(scan.scannedAt) : '—'} sub="Pliki w użyciu są automatycznie pomijane" tone="good" />
      </div>

      {error && (
        <div className="rounded-xl border border-rose-500/30 bg-rose-500/10 px-4 py-3 text-sm text-rose-200 flex items-center justify-between gap-3">
          <span>{error}</span>
          <button className="btn-secondary btn-sm" onClick={() => void runScan(true)}>Ponów</button>
        </div>
      )}

      <Card className="p-5">
        <SectionTitle icon={Trash2} title="Czyszczenie plików" subtitle="Zaznacz kategorie do usunięcia. Każdą pozycję możesz wcześniej przejrzeć."
          right={
            <div className="flex items-center gap-2">
              <button className="btn-secondary btn-sm" onClick={() => void runScan(true)} disabled={scanning}>
                {scanning ? <Spinner size={14} /> : <RefreshCw size={14} />}Skanuj ponownie
              </button>
              <button className="btn-primary btn-sm" disabled={selectedCategories.length === 0 || cleaning} onClick={() => setConfirmOpen(true)}>
                <Trash2 size={14} />Oczyść zaznaczone
              </button>
            </div>
          } />

        <div className="flex items-start gap-2.5 rounded-xl border border-cyan-400/15 bg-cyan-400/[0.04] px-4 py-3 mb-4 text-xs text-slate-400 leading-relaxed">
          <ShieldCheck size={16} className="text-cyan-300 shrink-0 mt-0.5" />
          <span>Usuwane są wyłącznie pliki z listy bezpiecznych lokalizacji (foldery tymczasowe, cache przeglądarek, cache shaderów, zrzuty awarii, Kosz, pobrane aktualizacje). Pliki systemowe i otwarte w użyciu są pomijane. Czyszczenie jest nieodwracalne — przed potwierdzeniem sprawdź podgląd.</span>
        </div>

        {scan && scan.categories.length === 0 ? (
          <EmptyState icon={CheckCircle2} title="Brak kategorii do czyszczenia" description="Nie znaleziono bezpiecznych lokalizacji z danymi do usunięcia." />
        ) : (
          <div className="grid grid-cols-1 lg:grid-cols-2 gap-3">
            {scan?.categories.map((cat) => {
              const Icon = categoryIcon(cat.id);
              const checked = selected.has(cat.id);
              const disabled = !cat.canDelete;
              return (
                <div key={cat.id} className={`rounded-xl border p-4 transition-all ${checked ? 'border-cyan-400/40 bg-cyan-400/[0.04]' : 'border-edge bg-white/[0.015]'} ${disabled ? 'opacity-70' : 'hover:border-edge2'}`}>
                  <div className="flex items-start gap-3">
                    <button
                      type="button"
                      disabled={disabled}
                      aria-label={`Zaznacz ${cat.name}`}
                      onClick={() => toggle(cat.id)}
                      className={`mt-0.5 h-5 w-5 shrink-0 rounded-md border flex items-center justify-center transition ${checked ? 'bg-cyan-400 border-cyan-300 text-slate-950' : 'border-edge2 bg-black/20'} ${disabled ? 'cursor-not-allowed' : 'cursor-pointer'}`}
                    >
                      {checked && <CheckCircle2 size={14} strokeWidth={3} />}
                    </button>
                    <div className="flex-1 min-w-0">
                      <div className="flex items-center justify-between gap-2">
                        <div className="flex items-center gap-2 min-w-0">
                          <Icon size={15} className="text-slate-400 shrink-0" />
                          <span className="text-sm font-medium text-slate-100 truncate">{cat.name}</span>
                        </div>
                        <span className="text-sm font-semibold text-slate-100 shrink-0">{formatBytes(cat.totalBytes)}</span>
                      </div>
                      <p className="text-xs text-muted mt-1 leading-relaxed">{cat.description}</p>
                      <div className="flex items-center gap-2 mt-2 flex-wrap">
                        <Badge tone="muted">{cat.itemCount} elementów</Badge>
                        {cat.requiresAdmin && <Badge tone="warn">wymaga administratora</Badge>}
                        {cat.unavailableReason && <span className="text-[11px] text-amber-300/90">{cat.unavailableReason}</span>}
                      </div>
                      <div className="mt-3 flex items-center justify-between gap-2">
                        <p className="text-[11px] text-slate-500 leading-relaxed flex-1">{cat.safetyNote}</p>
                        <button className="btn-secondary btn-sm shrink-0" onClick={() => setPreview(cat)} disabled={cat.itemCount === 0}>
                          <Eye size={13} />Podgląd
                        </button>
                      </div>
                    </div>
                  </div>
                </div>
              );
            })}
          </div>
        )}
      </Card>

      <Card className="p-5">
        <SectionTitle icon={HardDrive} title="Analiza zajętości dysku" subtitle="Sprawdź, które foldery na dysku zajmują najwięcej miejsca"
          right={
            <div className="flex items-center gap-2">
              <select className="select py-1.5 text-xs w-auto" value={diskRoot} onChange={(e) => setDiskRoot(e.target.value)}>
                {disks.length === 0 && <option value="C:\\">C:\</option>}
                {disks.map((d) => <option key={d.mount} value={`${d.mount}\\`}>{d.mount} — {d.label}</option>)}
              </select>
              <button className="btn-primary btn-sm" onClick={() => void analyzeDisk()} disabled={diskBusy}>
                {diskBusy ? <Spinner size={14} /> : <HardDrive size={14} />}Analizuj
              </button>
            </div>
          } />
        {!diskUsage && !diskBusy && (
          <p className="text-sm text-muted py-6 text-center">Wybierz dysk i kliknij „Analizuj”, aby zobaczyć największe foldery i pliki w katalogu głównym. Analiza może potrwać od kilku do kilkudziesięciu sekund.</p>
        )}
        {diskBusy && <LoadingBlock label="Obliczanie rozmiarów folderów..." />}
        {diskUsage && !diskBusy && !diskUsage.error && (
          <div className="space-y-4">
            <div>
              <div className="flex justify-between text-sm mb-1.5">
                <span className="text-slate-300">Dysk {diskUsage.root}</span>
                <span className="text-xs text-muted">{formatBytes(diskUsage.freeBytes)} wolne z {formatBytes(diskUsage.totalBytes)}</span>
              </div>
              <ProgressBar value={diskUsage.totalBytes > 0 ? (diskUsage.usedBytes / diskUsage.totalBytes) * 100 : 0} tone={toneForPercent(diskUsage.totalBytes > 0 ? (diskUsage.usedBytes / diskUsage.totalBytes) * 100 : 0)} />
            </div>
            <div className="table-wrap max-h-[360px]">
              <table className="table">
                <thead><tr><th>Nazwa</th><th>Ścieżka</th><th className="text-right">Rozmiar</th><th className="w-40">Udział</th></tr></thead>
                <tbody>
                  {diskUsage.topLevelEntries.map((e) => (
                    <tr key={e.path}>
                      <td><div className="flex items-center gap-2"><FolderOpen size={14} className="text-slate-500" /><span className="text-slate-200">{e.name}</span></div></td>
                      <td className="mono text-slate-500" title={e.path}>{truncateMiddle(e.path, 40)}</td>
                      <td className="text-right mono text-slate-200">{formatBytes(e.sizeBytes)}</td>
                      <td><ProgressBar value={diskUsage.usedBytes > 0 ? (e.sizeBytes / diskUsage.usedBytes) * 100 : 0} tone="info" /></td>
                    </tr>
                  ))}
                  {diskUsage.topLevelEntries.length === 0 && <tr><td colSpan={4} className="text-center text-muted py-6">Brak danych.</td></tr>}
                </tbody>
              </table>
            </div>
          </div>
        )}
        {diskUsage?.error && !diskBusy && <div className="rounded-xl border border-amber-400/25 bg-amber-400/[0.06] px-4 py-3 text-sm text-amber-200">{diskUsage.error}</div>}
      </Card>

      <Modal open={preview !== null} title={preview ? `Podgląd: ${preview.name}` : ''} subtitle={preview ? `${preview.itemCount} elementów · łącznie ${formatBytes(preview.totalBytes)}` : undefined}
        onClose={() => setPreview(null)} width="max-w-3xl"
        footer={<button className="btn-secondary" onClick={() => setPreview(null)}>Zamknij</button>}>
        {preview && (
          <div className="space-y-4">
            <div className="flex gap-2.5 rounded-xl border border-cyan-400/15 bg-cyan-400/[0.04] px-3.5 py-3 text-xs text-slate-400 leading-relaxed">
              <Info size={15} className="text-cyan-300 shrink-0 mt-0.5" /><span>{preview.safetyNote}</span>
            </div>
            {preview.items.some((i) => i.note) && (
              <div className="space-y-1.5">
                {preview.items.filter((i) => i.note).map((i) => (
                  <div key={i.path} className="rounded-xl border border-edge bg-white/[0.02] px-4 py-3 flex justify-between gap-3 items-center">
                    <span className="text-sm text-slate-200">{i.path}</span><Badge tone="warn">{i.note}</Badge>
                  </div>
                ))}
              </div>
            )}
            <div className="table-wrap max-h-[420px]">
              <table className="table">
                <thead><tr><th>Plik</th><th className="text-right">Rozmiar</th><th className="text-right">Modyfikacja</th></tr></thead>
                <tbody>
                  {preview.items.map((item) => (
                    <tr key={item.path}>
                      <td className="mono text-slate-300 break-all" title={item.path}>{truncateMiddle(item.path, 90)}</td>
                      <td className="text-right mono text-slate-200 whitespace-nowrap">{formatBytes(item.sizeBytes)}</td>
                      <td className="text-right text-xs text-muted whitespace-nowrap">{item.lastModified ? formatDateTime(item.lastModified) : '—'}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            {preview.itemCount > preview.items.length && (
              <p className="text-xs text-muted">Pokazano {preview.items.length} największych z {preview.itemCount} elementów. Czyszczenie usunie wszystkie elementy należące do tej kategorii.</p>
            )}
          </div>
        )}
      </Modal>

      <ConfirmDialog
        open={confirmOpen}
        title="Potwierdź czyszczenie"
        tone="danger"
        confirmLabel={cleaning ? 'Czyszczenie...' : `Usuń ${formatBytes(selectedBytes)}`}
        busy={cleaning}
        onCancel={() => setConfirmOpen(false)}
        onConfirm={() => void runClean()}
      >
        <p>Zostaną trwale usunięte pliki z następujących kategorii ({selectedItems} elementów, {formatBytes(selectedBytes)}):</p>
        <ul className="space-y-1 my-2">
          {selectedCategories.map((c) => (
            <li key={c.id} className="flex justify-between gap-3 rounded-lg bg-white/[0.03] px-3 py-1.5 text-xs">
              <span className="text-slate-200">{c.name}</span><span className="text-slate-400 mono">{formatBytes(c.totalBytes)}</span>
            </li>
          ))}
        </ul>
        <div className="flex gap-2 rounded-xl border border-rose-400/25 bg-rose-400/[0.06] px-3 py-2.5 text-xs text-rose-200">
          <AlertTriangle size={15} className="shrink-0 mt-0.5" /><span>Tej operacji nie można cofnąć. Pliki będące w użyciu oraz wymagające uprawnień administratora zostaną pominięte.</span>
        </div>
      </ConfirmDialog>

      <Modal open={result !== null} title="Wynik czyszczenia" onClose={() => setResult(null)} width="max-w-xl"
        footer={<button className="btn-primary" onClick={() => setResult(null)}>Gotowe</button>}>
        {result && (
          <div className="space-y-4">
            <div className={`flex items-center gap-3 rounded-xl px-4 py-3 ${result.totalFilesDeleted > 0 ? 'bg-emerald-400/[0.07] border border-emerald-400/20' : 'bg-amber-400/[0.07] border border-amber-400/20'}`}>
              {result.totalFilesDeleted > 0 ? <CheckCircle2 size={22} className="text-emerald-300" /> : <Info size={22} className="text-amber-300" />}
              <div>
                <div className="text-sm font-medium text-slate-100">{result.totalFilesDeleted > 0 ? `Zwolniono ${formatBytes(result.totalBytesFreed)}` : 'Brak usuniętych plików'}</div>
                <div className="text-xs text-muted mt-0.5">{result.message}</div>
              </div>
            </div>
            <div className="table-wrap">
              <table className="table">
                <thead><tr><th>Kategoria</th><th className="text-right">Zwolniono</th><th className="text-right">Usunięto</th><th className="text-right">Pominięto</th></tr></thead>
                <tbody>
                  {result.categories.map((c) => (
                    <tr key={c.categoryId}>
                      <td className="text-slate-200">{c.name}{c.errors.length > 0 && <div className="text-[11px] text-amber-300/80 mt-1">{c.errors[0]}</div>}</td>
                      <td className="text-right mono">{formatBytes(c.bytesFreed)}</td>
                      <td className="text-right mono">{c.filesDeleted}</td>
                      <td className="text-right mono text-muted">{c.skipped}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </div>
        )}
      </Modal>
    </div>
  );
}
