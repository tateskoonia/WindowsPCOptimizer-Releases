# Architektura — Windows PC Optimizer

## Przegląd

Aplikacja jest **jednym procesem** (`.exe`), który łączy serwer lokalny, host interfejsu i warstwę usług:

```
┌────────────────────────────────────────────────────────────────────────┐
│  WindowsPCOptimizer.exe (WinExe, net8.0-windows, x64)                  │
│                                                                        │
│  ┌──────────────────────────┐      ┌─────────────────────────────────┐ │
│  │ Host (LaunchOptions)     │      │ Kestrel (in-process)            │ │
│  │  • domyślnie: przeglądarka│      │  http://localhost:5099          │ │
│  │    + TrayHost (NotifyIcon)│─────▶│  /api/*  → ApiEndpoints         │ │
│  │  • --desktop: MainForm    │      │  /       → wwwroot (SPA)        │ │
│  │    (WinForms + WebView2)  │      │  /api/health (status + app)     │ │
│  │  • --headless: tylko API  │      └───────────────┬─────────────────┘ │
│  └──────────────────────────┘                      │ DI (singleton)    │
│                                                    ▼                   │
│  ┌──────────────────────────────────────────────────────────────────┐  │
│  │ WindowsPCOptimizer.Core                                          │  │
│  │  Services: Metrics, Cleaner, Startup, Performance, SystemInfo,   │  │
│  │            Tweak, Diagnostics, Settings, Undo                    │  │
│  │  Infrastructure: NativeMethods (P/Invoke), WmiHelper,            │  │
│  │                  RegistryHelper, ProcessRunner, AppPaths,        │  │
│  │                  LaunchOptions                                   │  │
│  │  Data: AppDatabase (SQLite)                                      │  │
│  └──────────────────────────────────────────────────────────────────┘  │
└────────────────────────────────────────────────────────────────────────┘
```

- **Brak osobnego procesu serwera** — Kestrel działa w tym samym procesie co host interfejsu i nasłuchuje wyłącznie na interfejsie lokalnym. Domyślny tryb przeglądarki używa stałego adresu `http://localhost:5099` (`localhost` = 127.0.0.1 + ::1); jeśli port jest zajęty, `Program.RunBrowserMode` próbuje kolejnych 20 portów. Tryb `--desktop` i `--headless` używają `127.0.0.1` (desktop: losowy port, headless: `--port`).
- **Frontend** (React + TypeScript + Tailwind + Recharts) jest budowany przez Vite do `src/WindowsPCOptimizer.App/wwwroot` i serwowany jako pliki statyczne. Nie używa żadnego API specyficznego dla WebView2 — ten sam interfejs działa w zwykłej przeglądarce i w oknie WebView2.
- **Tryby uruchomienia** (`LaunchOptions.Parse`): brak przełącznika → przeglądarka + tray; `--desktop` → `MainForm` (WinForms + WebView2); `--headless --port N` → tylko Kestrel + API (bez interfejsu i tray); `--no-open` → bez otwierania przeglądarki; `--port N` → inny port.
- **Pojedyncza instancja** — muteks `Global\WindowsPCOptimizer_SingleInstance`. W trybie przeglądarki drugie uruchomienie sprawdza `/api/health` na portach 5099–5118 (`"app":"WindowsPCOptimizer"`) i otwiera działający interfejs w przeglądarce; gdy żaden port nie odpowiada, pokazuje komunikat. W trybie `--desktop` pokazuje komunikat i kończy się.
- **Restart z UAC** — `/api/app/elevate` uruchamia `WindowsPCOptimizer.exe` z `Verb="runas"` i argumentami z `LaunchOptions.BuildElevatedArguments` (`--elevated`, zachowany tryb i port; w trybie przeglądarki dodatkowo `--no-open`, bo karta już wskazuje ten adres). Nowa instancja czeka do 6 s na zwolnienie muteksu przez starą (która kończy się po ~600 ms).
- **Tray (tryb przeglądarki)** — `TrayHost` (ApplicationContext + NotifyIcon) utrzymuje proces przy życiu po zamknięciu karty; menu: Otwórz w przeglądarce / Kopiuj adres / Zakończ. Zamknięcie karty nie zatrzymuje serwera.

## Przepływ żądania

1. Użytkownik klika akcję w interfejsie (np. „Oczyść zaznaczone”).
2. `frontend/src/api.ts` wysyła `fetch('/api/cleaner/clean', { method: 'POST', body: { categoryIds, confirmed: true } })`.
3. Kestrel trafia do `Api/ApiEndpoints.cs` → wywołanie metody odpowiedniej usługi (`CleanerService.Clean`).
4. Usługa wykonuje operację na systemie, zapisuje wpis w `history`/`logs` (SQLite) i zwraca DTO (rekordy z `Models/Models.cs`, serializowane camelCase).
5. Frontend aktualizuje stan, pokazuje toast i odświeża dane.

Błędy w endpointach są łapane przez helper `Safe(...)` i zwracane jako `{ error: "..." }` z kodem 500 lub czytelnym komunikatem domenowym (np. wynik `{ success: false, message: "..." }`), co pozwala UI pokazać przyjazny komunikat zamiast pustego ekranu.

## Warstwa Core

### `Data/AppDatabase.cs` (SQLite, `Microsoft.Data.Sqlite`)

Plik bazy: `%LOCALAPPDATA%\WindowsPCOptimizer\optimizer.db` (WAL, tworzona automatycznie). Tabele:

| Tabela | Zawartość |
| --- | --- |
| `settings` | Pojedynczy wiersz JSON z `AppSettings`. Wartości są normalizowane przy zapisie (interwał monitora 500–5000 ms, wiek plików 0–720 h, `telemetryEnabled` zawsze `false`, motyw tylko `dark`/`light`). |
| `history` | Historia operacji: `category`, `action`, `target`, `details`, `status`, `timestamp`, `undoable`, `undone`, `undo_payload` (JSON). |
| `logs` | Logi techniczne: `level`, `source`, `message`, `timestamp` (przycinane do 5000 najnowszych). |
| `tweak_backups` | Migawki wartości rejestru / poprzedniego planu zasilania dla każdej zmiany (`backup_json`, `reverted`). |
| `startup_backups` | Migawki wartości `StartupApproved` przed zmianą (`item_id`, `backup_json`, `reverted`). |
| `diagnostic_reports` | Zapisane raporty diagnostyczne (JSON z listą kontroli, ocena, podsumowanie). |

Wszystkie zapytania używają parametrów; połączenie jest otwierane per operacja z krótkim timeoutem, co upraszcza współbieżność (diagnostyka działa w tle).

### `Infrastructure/`

- **`NativeMethods.cs`** — P/Invoke: `GetSystemTimes` (CPU), `GlobalMemoryStatusEx` (RAM), `GetDiskFreeSpaceEx`, `GetIfTable2`/`FreeMibTable` (ruch sieciowy), `DeviceIoControl` (SMART), `WTSQuerySessionInformation` (sesja), pomocnicze.
- **`WmiHelper.cs`** — zapytania WMI (`Win32_OperatingSystem`, `Win32_ComputerSystem`, `Win32_Processor`, `Win32_VideoController`, `Win32_LogicalDisk`, `Win32_PhysicalDisk` itd.) z cache statycznych informacji i bezpiecznym fallbackiem, gdy WMI nie odpowiada.
- **`RegistryHelper.cs`** — `Read` tworzy `RegistryValueSnapshot` (pełna ścieżka `HKEY_CURRENT_USER\...`/`HKEY_LOCAL_MACHINE\...`, nazwa, typ, wartość, `Existed`), `Write`, `Restore` (przywraca wartość lub usuwa, jeśli wcześniej nie istniała), `OpenSubKey`. Obsługa widoku 32/64-bit (`RegistryView`).
- **`ProcessRunner.cs`** — uruchamianie procesów (`sfc`, `DISM`, `chkdsk`, `powercfg`) bez okna, z timeoutem, przechwytywaniem stdout/stderr i kodowaniem OEM/UTF-8.
- **`AppPaths.cs`** — katalog danych `%LOCALAPPDATA%\WindowsPCOptimizer`, ścieżka bazy, katalog kopii, katalog logów; możliwość wstrzyknięcia katalogu w testach.

### `Services/`

- **`MetricsService`** — próbkowanie CPU (`GetSystemTimes`), pamięci, dysków, sieci, GPU (liczniki wydajności `GPU Engine`/`GPU Adapter Memory`, jeśli dostępne), lista procesów z czasem CPU per proces (różnica między próbkami), listę procesów krytycznych (`CriticalProcessNames`, `IsCriticalProcess`). `SampleCpuPercent()` inicjalizuje liczniki.
- **`CleanerService`** — definicje kategorii (biała lista), skanowanie z filtrem wieku i pomijaniem plików w użyciu, `Clean` z potwierdzeniem, cache skanu (60 s, `GetCachedScan`, `ScanInBackground`), analiza zajętości dysku (`GetDiskUsage` — tylko katalogi główne dysków literowych, równoległe liczenie z `FileSystemEnumerable`). Lokalizacje są wstrzykiwalne (`CleanerLocations`) na potrzeby testów.
- **`StartupService`** — enumeracja `HKCU/HKLM\...\Run`, `Run (32-bit)`, folderów `Startup` użytkownika i wspólnego; identyfikator wpisu jest deterministyczny (hash źródła+nazwy); stan `StartupApproved` (0x02 włączony, 0x03 wyłączony); `SetEnabled` zapisuje kopię i weryfikuje efekt; `Restore`.
- **`PerformanceService`** — analiza (CPU, RAM, zobowiązania, procesy, autostart), rekomendacje z typem akcji (`end-process`, `navigate`, `none`), `TerminateProcess` z weryfikacją PID + nazwy + potwierdzenia i blokadą procesów krytycznych.
- **`TweakService`** — 7 zmian: `visual-effects`, `transparency`, `animations`, `power-plan`, `background-apps`, `game-dvr`, `menu-delay`. Każda ma `Apply`/`Revert` z migawką w `tweak_backups`; odczyt stanu jest zawsze aktualny.
- **`SystemInfoService`** — składa `SystemOverview` dla pulpitu: ocena zdrowia (start 100, kary za RAM/CPU/dysk/temperaturę/autostart/odzyskiwalne pliki), etykieta i podsumowanie, rekomendacje z nawigacją. Skan czyszczenia jest pobierany tylko z cache (nie blokuje pulpitu) i uruchamiany w tle.
- **`DiagnosticsService`** — katalog 9 kontroli, menedżer zadań w tle (`DiagnosticJob` z postępem), raporty. Kontrole `sfc`/`DISM`/`chkdsk` uruchamiają odpowiednie narzędzia w trybie tylko do odczytu i wymagają administratora. Wyniki mają statusy `ok`, `info`, `warning`, `error`, `unavailable`.
- **`SettingsService`** — CRUD ustawień, kopie zapasowe JSON (`settings-yyyyMMdd-HHmmss.json`), przywracanie z walidacją nazwy pliku, sprawdzanie aktualizacji (opcjonalny manifest JSON `{version,url,notes}`), wersja aplikacji.
- **`UndoService`** — cofa wpisy historii z `undo_payload` (`{tweakId}` → `TweakService.Revert`, `{itemId, previousEnabled}` → `StartupService.SetEnabled`/restore), oznacza wpis jako cofnięty i dopisuje nowy wpis historii.

## API HTTP

Wszystkie endpointy pod `/api`, JSON camelCase. Krótka lista:

| Metoda | Ścieżka | Opis |
| --- | --- | --- |
| GET | `/api/health` | `{ status: "ok", time }` |
| GET | `/api/app/info` | wersja, ścieżki danych, system, uprawnienia |
| POST | `/api/app/elevate` | restart procesu z podniesieniem uprawnień |
| GET | `/api/overview` | `SystemOverview` dla pulpitu |
| GET | `/api/monitor/snapshot` | bieżąca próbka monitora |
| GET | `/api/processes` | lista procesów |
| POST | `/api/processes/kill` | `{ pid, expectedName, confirmed }` |
| POST | `/api/cleaner/scan` | skan kategorii (`?force=true` pomija cache) |
| POST | `/api/cleaner/clean` | `{ categoryIds, confirmed }` |
| GET | `/api/cleaner/disk-usage?root=C:\` | zajętość katalogów głównych dysku |
| GET | `/api/startup` | lista wpisów autostartu |
| POST | `/api/startup/{id}/toggle` | `{ enabled }` |
| POST | `/api/startup/{id}/restore` | przywrócenie kopii |
| GET | `/api/performance/analysis` | analiza wydajności + rekomendacje |
| POST | `/api/performance/kill` | `{ pid, expectedName, confirmed }` |
| GET | `/api/tweaks` | lista ustawień z bieżącym stanem |
| POST | `/api/tweaks/{id}/apply` | zastosuj (z kopią) |
| POST | `/api/tweaks/{id}/revert` | cofnij |
| GET | `/api/diagnostics/catalog` | katalog + ostatnie zadania |
| POST | `/api/diagnostics/run/{checkId}` | uruchom kontrolę |
| POST | `/api/diagnostics/run-all` | uruchom wszystkie |
| GET | `/api/diagnostics/jobs/{jobId}` | status zadania |
| GET | `/api/diagnostics/jobs` | ostatnie zadania |
| POST | `/api/diagnostics/reports` | zapisz raport z bieżących wyników |
| GET | `/api/diagnostics/reports` | lista raportów |
| GET | `/api/settings` / PUT `/api/settings` | odczyt / zapis konfiguracji |
| GET | `/api/history?limit=` | historia operacji |
| POST | `/api/history/{id}/undo` | cofnij wpis |
| GET | `/api/logs?limit=&level=&source=` | logi |
| POST | `/api/settings/backup` | utwórz kopię ustawień |
| GET | `/api/settings/backups` | lista kopii |
| POST | `/api/settings/restore` | `{ fileName, confirmed }` |
| POST | `/api/updates/check` | sprawdź manifest aktualizacji |

Dodatkowo `MapFallbackToFile("index.html")` obsługuje routing SPA, a `UseStaticFiles` serwuje `wwwroot` (z `Cache-Control: no-cache` dla `index.html`).

## Frontend

- **`src/App.tsx`** — powłoka: sidebar, nagłówek z tytułem strony, routing stanowy (`useState<PageId>`), `ToastProvider`.
- **`src/Sidebar.tsx`** — nawigacja z ikonami, `pageMeta` (tytuł/opis każdej strony), wskaźnik uprawnień.
- **`src/api.ts`** — typowany klient `fetch` (rzuca `Error` z komunikatem z API).
- **`src/types.ts`** — interfejsy 1:1 z DTO backendu.
- **`src/ui.tsx`** — wspólne komponenty: `Card`, `SectionTitle`, `ProgressBar`, `StatCard`, `Badge`, `Spinner`, `LoadingBlock`, `EmptyState`, `Toggle`, `Modal`, `ConfirmDialog`, `ToastProvider`/`useToast`, `toneForPercent`.
- **`src/pages/*`** — 8 modułów: `Dashboard`, `Cleaner`, `Monitor`, `Startup`, `Performance`, `Tweaks`, `Diagnostics`, `Settings`.
- **`src/format.ts`** — formatowanie bajtów, prędkości, czasu, dat, etykiety statusów.
- Style: Tailwind z paletą ciemną (`slate`/`cyan`/`indigo`), klasy komponentów w `src/index.css` (`btn-primary`, `btn-secondary`, `btn-danger`, `card`, `input`, `select`, `table`, `badge`, `mono` itd.), animacje `fadeIn`, `pulseSoft`.
- CSP w `index.html`: `default-src 'self'` (dozwolone style inline dla Tailwind/Recharts; brak skryptów inline — Vite generuje zewnętrzne pliki).

## Bezpieczeństwo

1. **Biała lista czyszczenia** — kategorie definiują konkretne katalogi; `PathSafety.IsSafeToDelete(root, path)` sprawdza, że ścieżka (po normalizacji) leży wewnątrz dozwolonego katalogu, nie jest samym katalogiem, nie zawiera traversal i nie wskazuje krytycznych podkatalogów systemowych (`System32`, `SysWOW64`, `WinSxS`, `Boot`, `Program Files` itd.), nawet gdyby rootem był cały `C:\Windows`.
2. **Rejestr** — przed każdą zmianą `RegistryHelper.Read` zapisuje pełną migawkę; `Restore` przywraca wartość lub usuwa klucz wartość, jeśli wcześniej nie istniała. Wszystko w `tweak_backups`/`startup_backups`, więc cofnięcie działa nawet po restarcie aplikacji.
3. **Procesy** — `MetricsService.CriticalProcessNames` + `IsCriticalProcess`; `PerformanceService.TerminateProcess` wymaga `confirmed == true`, zgodności nazwy procesu (jeśli podana) i nie dotyczy procesu bieżącego ani krytycznych.
4. **Potwierdzenia** — `CleanRequest.Confirmed`, `KillProcessRequest.Confirmed`, `SettingsRestoreRequest.Confirmed` są wymagane po stronie serwera.
5. **Telemetria** — `AppSettings.TelemetryEnabled` jest zawsze `false` po normalizacji.
6. **Sieć** — jedyne połączenie wychodzące to `CheckForUpdatesAsync`, i tylko gdy `UpdateFeedUrl` jest ustawione i poprawne (http/https), wywołane jawnie przez użytkownika. Brak innych żądań sieciowych.
7. **Administrator** — operacje wymagające podniesienia zwracają `unavailable`/`success:false` z komunikatem; UI pokazuje powód zamiast udawać sukces.

## Diagnostyka i wątki

- Długie kontrole (`sfc`, `DISM`, `chkdsk`) działają w `Task.Run` w `DiagnosticsService` z `ConcurrentDictionary<string, DiagnosticJob>`; frontend odpytuje `/api/diagnostics/jobs/{id}` co ~0,8 s i pokazuje postęp.
- Skan czyszczenia w tle ma flagę `Interlocked` (maks. jedno skanowanie równolegle).
- `AppDatabase` otwiera połączenie per operacja, więc wywołania z różnych wątków nie współdzielą `SqliteConnection`.

## Testy

`tests/WindowsPCOptimizer.Tests` (xUnit, net8.0-windows):

- `PathSafetyTests` — `IsWithin`, `IsSafeToDelete`, ochrona `System32`, multimedia.
- `AppDatabaseTests` — domyślne i normalizowane ustawienia, historia (dodawanie, payload, oznaczanie cofnięcia), logi z filtrami, kopie zmian, raporty.
- `CleanerServiceTests` — piaskownica katalogów (`CleanerLocations`): filtr wieku, białe listy, cache miniatur, ukrywanie `windows-temp`, potwierdzenia, usuwanie tylko wybranych kategorii, nieznane kategorie, cache skanu, walidacja `GetDiskUsage`, formatowanie bajtów.
- `InfrastructureTests` - migawki rejestru na kluczu testowym HKCU (sprzątany), `MetricsService` (realne próbki), `WmiHelper`.
- `LaunchOptionsTests` - parsowanie przełączników (`--desktop`, `--headless`, `--port`, `--no-open`, `--elevated`), domyślny tryb przeglądarki i port 5099, walidacja portu, argumenty restartu z UAC (`LaunchOptions.BuildElevatedArguments`).
- `CoreServicesTests` — katalog zmian, odrzucanie nieznanych ID, brak kopii, autostart (odczyt), kopie ustawień (round-trip, walidacja ścieżek), aktualizacje bez źródła, `SystemInfoService`, `PerformanceService` (odrzucenia i zakończenie realnego procesu pomocniczego).

Testy nie modyfikują trwałych ustawień systemowych: rejestr wyłącznie w `HKCU\Software\WindowsPCOptimizerTests\<guid>` (usuwany), czyszczenie w katalogach tymczasowych, procesy kończone to tylko proces pomocniczy `cmd.exe`/`ping` uruchomiony przez test.
