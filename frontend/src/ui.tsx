import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { AlertTriangle, CheckCircle2, Info, Loader2, X, XCircle, type LucideIcon } from 'lucide-react';

export function cx(...parts: Array<string | false | null | undefined>) {
  return parts.filter(Boolean).join(' ');
}

export function Card({ className, children }: { className?: string; children: ReactNode }) {
  return <div className={cx('card', className)}>{children}</div>;
}

export function SectionTitle({ title, subtitle, icon: Icon, right }: { title: string; subtitle?: string; icon?: LucideIcon; right?: ReactNode }) {
  return (
    <div className="flex items-start justify-between gap-4 mb-4">
      <div className="flex items-start gap-3 min-w-0">
        {Icon && (
          <div className="mt-0.5 rounded-xl bg-cyan-400/10 border border-cyan-400/20 p-2 text-cyan-300 shrink-0">
            <Icon size={18} />
          </div>
        )}
        <div className="min-w-0">
          <h2 className="text-[15px] font-semibold text-slate-100 tracking-tight">{title}</h2>
          {subtitle && <p className="text-[13px] text-muted mt-0.5 leading-relaxed">{subtitle}</p>}
        </div>
      </div>
      {right && <div className="shrink-0 flex items-center gap-2">{right}</div>}
    </div>
  );
}

const toneMap: Record<string, { text: string; bg: string; bar: string; ring: string }> = {
  good: { text: 'text-emerald-300', bg: 'bg-emerald-400/10', bar: 'bg-emerald-400', ring: 'ring-emerald-400/30' },
  warn: { text: 'text-amber-300', bg: 'bg-amber-400/10', bar: 'bg-amber-400', ring: 'ring-amber-400/30' },
  bad: { text: 'text-rose-300', bg: 'bg-rose-400/10', bar: 'bg-rose-400', ring: 'ring-rose-400/30' },
  info: { text: 'text-cyan-300', bg: 'bg-cyan-400/10', bar: 'bg-cyan-400', ring: 'ring-cyan-400/30' },
  violet: { text: 'text-indigo-300', bg: 'bg-indigo-400/10', bar: 'bg-indigo-400', ring: 'ring-indigo-400/30' },
  muted: { text: 'text-slate-400', bg: 'bg-white/[0.05]', bar: 'bg-slate-500', ring: 'ring-slate-500/30' },
};

export type Tone = keyof typeof toneMap;

export function toneForPercent(value: number): Tone {
  if (value >= 90) return 'bad';
  if (value >= 75) return 'warn';
  return 'good';
}

export function ProgressBar({ value, tone = 'info', className }: { value: number; tone?: Tone; className?: string }) {
  const t = toneMap[tone] ?? toneMap.info;
  return (
    <div className={cx('h-1.5 w-full rounded-full bg-white/[0.06] overflow-hidden', className)}>
      <div className={cx('h-full rounded-full transition-all duration-700 ease-out', t.bar)} style={{ width: `${Math.min(100, Math.max(0, value))}%` }} />
    </div>
  );
}

export function StatCard({ icon: Icon, label, value, sub, tone = 'info', progress }: {
  icon: LucideIcon; label: string; value: ReactNode; sub?: ReactNode; tone?: Tone; progress?: number;
}) {
  const t = toneMap[tone] ?? toneMap.info;
  return (
    <Card className="p-4 card-hover">
      <div className="flex items-center justify-between mb-3">
        <span className="text-[11px] font-semibold uppercase tracking-wider text-muted">{label}</span>
        <span className={cx('rounded-lg p-1.5', t.bg, t.text)}><Icon size={16} /></span>
      </div>
      <div className="text-2xl font-semibold tracking-tight text-slate-50 leading-none">{value}</div>
      {sub && <div className="text-xs text-muted mt-2 truncate">{sub}</div>}
      {progress !== undefined && <ProgressBar value={progress} tone={tone} className="mt-3" />}
    </Card>
  );
}

export function Badge({ tone = 'muted', children, icon: Icon, className }: { tone?: Tone; children: ReactNode; icon?: LucideIcon; className?: string }) {
  const cls = tone === 'good' ? 'pill-good' : tone === 'warn' ? 'pill-warn' : tone === 'bad' ? 'pill-bad' : tone === 'info' ? 'pill-info' : tone === 'violet' ? 'pill-violet' : 'pill-muted';
  return <span className={cx(cls, className)}>{Icon && <Icon size={12} />}{children}</span>;
}

export function Spinner({ size = 16, className }: { size?: number; className?: string }) {
  return <Loader2 size={size} className={cx('animate-spin', className)} />;
}

export function LoadingBlock({ label = 'Ładowanie danych...' }: { label?: string }) {
  return (
    <div className="flex flex-col items-center justify-center gap-3 py-20 text-muted">
      <Spinner size={26} className="text-cyan-300" />
      <span className="text-sm">{label}</span>
    </div>
  );
}

export function EmptyState({ icon: Icon, title, description, action }: { icon: LucideIcon; title: string; description?: string; action?: ReactNode }) {
  return (
    <div className="flex flex-col items-center justify-center text-center py-14 px-6">
      <div className="rounded-2xl bg-white/[0.04] border border-edge p-4 text-slate-400 mb-4"><Icon size={28} /></div>
      <h3 className="text-slate-200 font-medium">{title}</h3>
      {description && <p className="text-sm text-muted max-w-md mt-1.5 leading-relaxed">{description}</p>}
      {action && <div className="mt-5">{action}</div>}
    </div>
  );
}

export function Toggle({ checked, onChange, disabled, label }: { checked: boolean; onChange: (next: boolean) => void; disabled?: boolean; label?: string }) {
  return (
    <button
      type="button"
      role="switch"
      aria-checked={checked}
      aria-label={label}
      disabled={disabled}
      onClick={() => onChange(!checked)}
      className={cx(
        'relative inline-flex h-6 w-11 shrink-0 items-center rounded-full border transition-all duration-200 focus:outline-none focus-visible:ring-2 focus-visible:ring-accent/60',
        checked ? 'bg-cyan-400/90 border-cyan-300' : 'bg-white/[0.06] border-edge2',
        disabled && 'opacity-40 cursor-not-allowed',
      )}
    >
      <span className={cx('inline-block h-4 w-4 rounded-full bg-white shadow transition-transform duration-200', checked ? 'translate-x-[22px]' : 'translate-x-[3px]')} />
    </button>
  );
}

export function Modal({ open, title, subtitle, onClose, children, footer, width = 'max-w-lg' }: {
  open: boolean; title: string; subtitle?: string; onClose: () => void; children: ReactNode; footer?: ReactNode; width?: string;
}) {
  useEffect(() => {
    if (!open) return;
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') onClose(); };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [open, onClose]);
  if (!open) return null;
  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center p-4">
      <div className="absolute inset-0 bg-black/70 backdrop-blur-sm" onClick={onClose} />
      <div className={cx('relative w-full card bg-[#0e141e] border-edge2 shadow-2xl page-enter flex flex-col max-h-[86vh]', width)}>
        <div className="flex items-start justify-between gap-4 px-5 pt-5 pb-4 border-b border-edge">
          <div>
            <h3 className="text-base font-semibold text-slate-100">{title}</h3>
            {subtitle && <p className="text-xs text-muted mt-1">{subtitle}</p>}
          </div>
          <button className="btn-icon text-slate-400 hover:text-white hover:bg-white/[0.06]" onClick={onClose} aria-label="Zamknij"><X size={18} /></button>
        </div>
        <div className="px-5 py-4 overflow-auto">{children}</div>
        {footer && <div className="px-5 py-4 border-t border-edge flex items-center justify-end gap-2">{footer}</div>}
      </div>
    </div>
  );
}

export function ConfirmDialog({ open, title, message, confirmLabel = 'Potwierdź', cancelLabel = 'Anuluj', tone = 'danger', busy, onConfirm, onCancel, children }: {
  open: boolean; title: string; message?: string; confirmLabel?: string; cancelLabel?: string; tone?: 'danger' | 'primary'; busy?: boolean;
  onConfirm: () => void; onCancel: () => void; children?: ReactNode;
}) {
  const Icon = tone === 'danger' ? AlertTriangle : Info;
  return (
    <Modal open={open} title={title} onClose={busy ? () => undefined : onCancel} width="max-w-md"
      footer={
        <>
          <button className="btn-secondary" onClick={onCancel} disabled={busy}>{cancelLabel}</button>
          <button className={tone === 'danger' ? 'btn-danger' : 'btn-primary'} onClick={onConfirm} disabled={busy}>
            {busy && <Spinner size={14} />}{confirmLabel}
          </button>
        </>
      }>
      <div className="flex gap-3">
        <div className={cx('rounded-xl p-2.5 h-fit shrink-0', tone === 'danger' ? 'bg-rose-500/10 text-rose-300' : 'bg-cyan-400/10 text-cyan-300')}><Icon size={20} /></div>
        <div className="text-sm text-slate-300 leading-relaxed space-y-2">
          {message && <p>{message}</p>}
          {children}
        </div>
      </div>
    </Modal>
  );
}

// ------------------------- Toasts -------------------------

type ToastKind = 'success' | 'error' | 'info';
interface ToastItem { id: number; kind: ToastKind; title: string; message?: string }
interface ToastContextValue { push: (kind: ToastKind, title: string, message?: string) => void }
const ToastContext = createContext<ToastContextValue>({ push: () => undefined });

export function ToastProvider({ children }: { children: ReactNode }) {
  const [toasts, setToasts] = useState<ToastItem[]>([]);
  const counter = useRef(0);
  const push = useCallback((kind: ToastKind, title: string, message?: string) => {
    const id = ++counter.current;
    setToasts((prev) => [...prev.slice(-3), { id, kind, title, message }]);
    window.setTimeout(() => setToasts((prev) => prev.filter((t) => t.id !== id)), kind === 'error' ? 8000 : 4500);
  }, []);
  const value = useMemo(() => ({ push }), [push]);
  return (
    <ToastContext.Provider value={value}>
      {children}
      <div className="fixed bottom-5 right-5 z-[70] flex flex-col gap-2 w-[360px] max-w-[calc(100vw-2.5rem)] pointer-events-none">
        {toasts.map((t) => {
          const Icon = t.kind === 'success' ? CheckCircle2 : t.kind === 'error' ? XCircle : Info;
          const color = t.kind === 'success' ? 'text-emerald-300' : t.kind === 'error' ? 'text-rose-300' : 'text-cyan-300';
          return (
            <div key={t.id} className="pointer-events-auto card bg-[#0f1622] border-edge2 px-4 py-3 flex gap-3 shadow-2xl page-enter">
              <Icon size={18} className={cx('shrink-0 mt-0.5', color)} />
              <div className="min-w-0 flex-1">
                <div className="text-sm font-medium text-slate-100">{t.title}</div>
                {t.message && <div className="text-xs text-muted mt-1 break-words leading-relaxed">{t.message}</div>}
              </div>
              <button className="text-slate-500 hover:text-white shrink-0" onClick={() => setToasts((prev) => prev.filter((x) => x.id !== t.id))}><X size={14} /></button>
            </div>
          );
        })}
      </div>
    </ToastContext.Provider>
  );
}

export function useToast() {
  return useContext(ToastContext);
}
