import { useCallback, useEffect, useState } from 'react';
import { ShieldAlert, ShieldCheck } from 'lucide-react';
import { api } from './api';
import type { AppInfo } from './types';
import { Badge, ToastProvider, useToast } from './ui';
import { pageMeta, Sidebar, type PageId } from './Sidebar';
import Dashboard from './pages/Dashboard';
import Cleaner from './pages/Cleaner';
import Monitor from './pages/Monitor';
import Startup from './pages/Startup';
import Performance from './pages/Performance';
import Tweaks from './pages/Tweaks';
import Diagnostics from './pages/Diagnostics';
import Settings from './pages/Settings';

function Shell() {
  const [page, setPage] = useState<PageId>('dashboard');
  const [info, setInfo] = useState<AppInfo | null>(null);
  const [elevating, setElevating] = useState(false);
  const toast = useToast();

  const loadInfo = useCallback(async () => {
    try { setInfo(await api.info()); } catch { /* the server may still be starting; pages show their own errors */ }
  }, []);

  useEffect(() => { void loadInfo(); }, [loadInfo]);

  const handleElevate = async () => {
    setElevating(true);
    try {
      const res = await api.elevate();
      toast.push(res.success ? 'info' : 'error', res.success ? 'Uruchamianie jako administrator' : 'Nie udało się', res.message);
    } catch (err) {
      toast.push('error', 'Nie udało się', err instanceof Error ? err.message : 'Nieznany błąd');
    } finally {
      setElevating(false);
    }
  };

  const navigate = useCallback((next: PageId) => setPage(next), []);

  return (
    <div className="flex h-screen w-screen overflow-hidden">
      <Sidebar page={page} onNavigate={navigate} info={info} elevating={elevating} onElevate={handleElevate} />
      <div className="flex-1 min-w-0 flex flex-col">
        <header className="h-[72px] shrink-0 flex items-center justify-between gap-4 px-6 lg:px-8 border-b border-edge/70 bg-[#080c12]/80 backdrop-blur">
          <div className="min-w-0">
            <h1 className="text-[19px] font-semibold tracking-tight text-slate-50 truncate">{pageMeta[page].title}</h1>
            <p className="text-xs text-muted truncate">{pageMeta[page].hint}</p>
          </div>
          <div className="flex items-center gap-2 shrink-0">
            {info && (
              <span className="hidden lg:block text-xs text-slate-500 mr-1 truncate max-w-[260px]" title={`${info.osName} ${info.osVersion}`}>
                {info.osName} · {info.osVersion}
              </span>
            )}
            {info && (info.isElevated
              ? <Badge tone="good" icon={ShieldCheck}>Administrator</Badge>
              : <Badge tone="warn" icon={ShieldAlert}>Tryb standardowy</Badge>)}
          </div>
        </header>
        <main className="flex-1 overflow-y-auto px-6 lg:px-8 py-6">
          <div key={page} className="page-enter max-w-[1500px] mx-auto">
            {page === 'dashboard' && <Dashboard onNavigate={navigate} />}
            {page === 'cleaner' && <Cleaner />}
            {page === 'monitor' && <Monitor />}
            {page === 'startup' && <Startup />}
            {page === 'performance' && <Performance onNavigate={navigate} />}
            {page === 'tweaks' && <Tweaks />}
            {page === 'diagnostics' && <Diagnostics />}
            {page === 'settings' && <Settings />}
          </div>
        </main>
      </div>
    </div>
  );
}

export default function App() {
  return (
    <ToastProvider>
      <Shell />
    </ToastProvider>
  );
}
