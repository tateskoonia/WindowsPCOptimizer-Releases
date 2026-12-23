# Changelog

Wszystkie istotne zmiany w projekcie Windows PC Optimizer.

## [1.0.0] — 2026-12-23

Pierwsze kompletne wydanie.

### Dodane

- **Backend (.NET 8, `WindowsPCOptimizer.Core` + `WindowsPCOptimizer.App`)**
  - `MetricsService`: CPU (`GetSystemTimes`, per-proces), RAM (`GlobalMemoryStatusEx`), dyski, sieć (`GetIfTable2`), GPU (liczniki wydajności), lista procesów z ochroną procesów krytycznych.
  - `CleanerService`: 8 kategorii z białej listy (temp użytkownika, `Windows\Temp`, cache przeglądarek, cache shaderów, CrashDumps, cache miniatur, pobrane aktualizacje Windows, Kosz), filtr wieku plików, podgląd, potwierdzenia, cache skanu + skan w tle, analiza zajętości dysku (równoległe liczenie z `FileSystemEnumerable`), wstrzykiwalne lokalizacje (`CleanerLocations`) dla testów.
  - `StartupService`: wpisy `Run` (HKCU/HKLM, WOW6432Node) i foldery Autostart, przełączanie przez `StartupApproved` z kopią i weryfikacją efektu, przywracanie.
  - `TweakService`: 7 odwracalnych zmian (efekty wizualne, przezroczystość, animacje, plan zasilania, aplikacje w tle, Game DVR, opóźnienie menu) z migawkami w SQLite.
  - `PerformanceService`: analiza obciążenia i rekomendacje (`end-process` / `navigate`), bezpieczne kończenie procesów (potwierdzenie + zgodność nazwy + blokada procesów krytycznych).
  - `SystemInfoService`: ocena kondycji systemu 0–100 z realnych pomiarów, rekomendacje, odczyt cache skanu bez blokowania pulpitu.
  - `DiagnosticsService`: 9 kontroli (system, bezpieczeństwo, oczekujący restart, SMART, sieć, dziennik zdarzeń, SFC, DISM, CHKDSK), zadania w tle z postępem, raporty z oceną.
  - `SettingsService`: ustawienia z normalizacją (telemetria zawsze wyłączona), kopie zapasowe JSON, przywracanie, sprawdzanie aktualizacji z opcjonalnego manifestu.
  - `UndoService`: cofanie zmian w ustawieniach Windows i autostarcie z historii operacji.
  - `AppDatabase` (SQLite): tabele `settings`, `history`, `logs`, `tweak_backups`, `startup_backups`, `diagnostic_reports`.
  - `ApiEndpoints`: pełne API REST pod `/api` (34 trasy) z walidacją i czytelnymi błędami.
  - Host z trzema trybami (`LaunchOptions`): **domyślny tryb przeglądarki** — Kestrel na `http://localhost:5099` (automatyczne szukanie wolnego portu w zakresie 5099–5118, gdy zajęty), interfejs w domyślnej przeglądarce, `TrayHost` z ikoną w zasobniku (Otwórz w przeglądarce / Kopiuj adres / Zakończ), ponowne uruchomienie exe otwiera działający interfejs zamiast błędu; `--desktop` — natywne okno WinForms + WebView2 z minimalizacją do tray; `--headless` — tylko API pod `127.0.0.1:<port>`; `--port N`, `--no-open`. Pojedyncza instancja (muteks), restart z UAC przez `--elevated` z zachowaniem trybu i portu. `/api/health` zwraca także `app: "WindowsPCOptimizer"`, co pozwala drugiej instancji rozpoznać własny serwer na localhost.

- **Frontend (React 18 + TypeScript + Tailwind + Recharts + lucide-react)**
  - Ciemny, responsywny interfejs z sidebarem, kartami, wykresami, toastami, modalem podglądu i oknami potwierdzenia.
  - Strony: Dashboard, PC Cleaner, Monitor systemu, Menedżer autostartu, Optymalizacja wydajności, Ustawienia Windows, Diagnostyka, Ustawienia (zakładki: Ogólne, Historia operacji, Logi, Kopie ustawień, Aktualizacje).
  - Budowa Vite do `src/WindowsPCOptimizer.App/wwwroot`, CSP `default-src 'self'`.

- **Testy**
  - Projekt xUnit z 58 testami: `PathSafety`, `AppDatabase`, `CleanerService` (piaskownica), `RegistryHelper` (klucz testowy HKCU), `LaunchOptions`, `MetricsService`, `WmiHelper`, `TweakService`, `StartupService`, `SettingsService`, `SystemInfoService`, `PerformanceService`, `UndoService`.

- **Dokumentacja i narzędzia**
  - `README.md`, `ARCHITECTURE.md`, `PROJECT_STATUS.md`, `TODO.md`, `CHANGELOG.md`, `.gitignore`.
  - `scripts/build-installer.ps1` (frontend → testy → publikacja self-contained → Inno Setup, jeśli dostępny) i `installer/WindowsPCOptimizer.iss`.

### Poprawione w trakcie prac (przed wydaniem)

- Liczba rdzeni/wątków CPU na pulpicie pokazywała 0 rdzeni fizycznych i `Environment.ProcessorCount` jako wątki — teraz odczyt z WMI (`NumberOfCores`/`NumberOfLogicalProcessors`).
- Nazwa systemu z WMI zwracała „Windows” — teraz pełna nazwa (`Microsoft Windows 11 Pro`) z `Win32_OperatingSystem.Caption`, a model komputera z `Win32_ComputerSystem`.
- `GET /api/overview` blokowało się ~14 s przy pierwszym skanie czyszczenia — teraz korzysta z cache i uruchamia skan w tle (start aplikacji rozgrzewa cache).
- Analiza zajętości dysku przekraczała 180 s — zastąpiono ręczne skanowanie równoległym `FileSystemEnumerable` (ok. 35 s dla dysku C:).
- Ocena raportu diagnostycznego wynosiła 0 przy niedostępnych kontrola administracyjnych — poprawiono wzór (kontrole `unavailable` nie są punktowane; ostrzeżenie −30, błąd −70 na kontrolę).
- Rekomendacja „pamięć wirtualna” miała akcję `navigate` bez celu — prowadzi teraz do Monitora systemu.
- Restart z UAC mógł zderzyć się z muteksem pojedynczej instancji — nowa instancja z `--elevated` czeka na zwolnienie muteksu.
- Ostrzeżenie kompilatora CS8604 w `StartupService` (nullable `ApprovalValueName`) — usunięte przez walidację.
- Dodano `favicon.ico`, aby wyeliminować 404 w konsoli WebView2.
