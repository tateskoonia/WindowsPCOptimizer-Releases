import { Activity, Gauge, HardDrive, LayoutDashboard, Rocket, Settings, ShieldCheck, SlidersHorizontal, Sparkles, Trash2, type LucideIcon } from 'lucide-react';
import type { AppInfo } from './types';
import { cx, Spinner } from './ui';

export type PageId = 'dashboard' | 'cleaner' | 'monitor' | 'startup' | 'performance' | 'tweaks' | 'diagnostics' | 'settings';

interface NavItem { id: PageId; label: string; icon: LucideIcon; hint: string }

const groups: { title: string; items: NavItem[] }[] = [
  {
    title: 'Przegląd',
    items: [
      { id: 'dashboard', label: 'Dashboard', icon: LayoutDashboard, hint: 'Kondycja systemu i szybkie optymalizacje' },
      { id: 'monitor', label: 'Monitor systemu', icon: Activity, hint: 'CPU, RAM, GPU, dyski, sieć i procesy' },
    ],
  },
  {
    title: 'Optymalizacja',
    items: [
      { id: 'cleaner', label: 'PC Cleaner', icon: Trash2, hint: 'Pliki tymczasowe, cache, Kosz i analiza dysków' },
      { id: 'startup', label: 'Menedżer autostartu', icon: Rocket, hint: 'Programy startowe i przywracanie zmian' },
      { id: 'performance', label: 'Optymalizacja wydajności', icon: Gauge, hint: 'Analiza obciążenia i rekomendacje' },
      { id: 'tweaks', label: 'Ustawienia Windows', icon: SlidersHorizontal, hint: 'Bezpieczne zmiany z możliwością cofnięcia' },
    ],
  },
  {
    title: 'Narzędzia',
    items: [
      { id: 'diagnostics', label: 'Diagnostyka', icon: ShieldCheck, hint: 'SFC, DISM, CHKDSK, dzienniki i raporty' },
      { id: 'settings', label: 'Ustawienia', icon: Settings, hint: 'Konfiguracja, historia, logi, kopie zapasowe' },
    ],
  },
];

export const pageMeta: Record<PageId, { title: string; hint: string }> = {
  dashboard: { title: 'Dashboard', hint: 'Kondycja systemu i szybkie optymalizacje' },
  cleaner: { title: 'PC Cleaner', hint: 'Bezpieczne czyszczenie plików tymczasowych i analiza dysków' },
  monitor: { title: 'Monitor systemu', hint: 'Dane w czasie rzeczywistym z Twojego komputera' },
  startup: { title: 'Menedżer autostartu', hint: 'Zarządzaj programami uruchamianymi z systemem' },
  performance: { title: 'Optymalizacja wydajności', hint: 'Analiza obciążenia i praktyczne rekomendacje' },
  tweaks: { title: 'Ustawienia Windows', hint: 'Sprawdzone zmiany, każdą możesz cofnąć' },
  diagnostics: { title: 'Diagnostyka', hint: 'Kontrola integralności, dysków, dzienników i sieci' },
  settings: { title: 'Ustawienia', hint: 'Konfiguracja programu, historia operacji i logi' },
};

export function Sidebar({ page, onNavigate, info, elevating, onElevate }: {
  page: PageId; onNavigate: (p: PageId) => void; info: AppInfo | null; elevating: boolean; onElevate: () => void;
}) {
  return (
    <aside className="w-[68px] xl:w-[248px] shrink-0 h-full flex flex-col border-r border-edge bg-[#090d14]/90 backdrop-blur">
      <div className="flex items-center gap-3 px-4 xl:px-5 h-[72px] border-b border-edge/70">
        <div className="h-9 w-9 rounded-xl bg-gradient-to-br from-cyan-300 to-indigo-500 flex items-center justify-center text-slate-950 shadow-[0_8px_24px_-8px_rgba(34,211,238,0.9)] shrink-0">
          <Sparkles size={19} strokeWidth={2.4} />
        </div>
        <div className="hidden xl:block leading-tight">
          <div className="text-[13px] font-semibold text-slate-100 tracking-tight">PC Optimizer</div>
          <div className="text-[10px] uppercase tracking-[0.18em] text-slate-500">Windows Suite</div>
        </div>
      </div>

      <nav className="flex-1 overflow-y-auto py-4 px-3 space-y-5">
        {groups.map((group) => (
          <div key={group.title}>
            <div className="hidden xl:block px-3 mb-2 text-[10px] font-semibold uppercase tracking-[0.16em] text-slate-500">{group.title}</div>
            <div className="space-y-1">
              {group.items.map((item) => {
                const active = page === item.id;
                const Icon = item.icon;
                return (
                  <button
                    key={item.id}
                    onClick={() => onNavigate(item.id)}
                    title={item.label}
                    className={cx(
                      'relative w-full flex items-center gap-3 rounded-xl px-3 py-2.5 text-sm transition-all duration-150 group',
                      active ? 'bg-cyan-400/[0.09] text-cyan-200 font-medium' : 'text-slate-400 hover:text-slate-100 hover:bg-white/[0.04]',
                    )}
                  >
                    {active && <span className="absolute left-0 top-1/2 -translate-y-1/2 h-5 w-[3px] rounded-r-full bg-cyan-300 shadow-[0_0_12px_rgba(34,211,238,0.9)]" />}
                    <Icon size={18} className={cx('shrink-0 transition-colors', active ? 'text-cyan-300' : 'text-slate-500 group-hover:text-slate-300')} />
                    <span className="hidden xl:block truncate">{item.label}</span>
                  </button>
                );
              })}
            </div>
          </div>
        ))}
      </nav>

      <div className="p-3 border-t border-edge/70 space-y-2">
        {info && !info.isElevated && (
          <button onClick={onElevate} disabled={elevating} title="Uruchom jako administrator"
            className="w-full flex items-center justify-center gap-2 rounded-xl border border-amber-400/20 bg-amber-400/[0.07] hover:bg-amber-400/[0.12] text-amber-200 text-xs font-medium px-3 py-2.5 transition disabled:opacity-50">
            {elevating ? <Spinner size={13} /> : <ShieldCheck size={15} />}
            <span className="hidden xl:inline">Uruchom jako administrator</span>
          </button>
        )}
        <div className="flex items-center gap-2.5 px-2 py-1.5">
          <HardDrive size={15} className="text-slate-500 shrink-0" />
          <div className="hidden xl:block min-w-0 leading-tight">
            <div className="text-[11px] text-slate-400 truncate">{info?.machineName ?? '—'}</div>
            <div className="text-[10px] text-slate-500">wersja {info?.version ?? '—'}</div>
          </div>
        </div>
      </div>
    </aside>
  );
}
