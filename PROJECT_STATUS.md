# Status projektu — Windows PC Optimizer

Ostatnia aktualizacja: **2026-12-23**

## Podsumowanie

Aplikacja jest kompletna funkcjonalnie: backend (.NET 8, ASP.NET Core minimal API w procesie + SQLite), frontend (React 18 + TypeScript + Tailwind + Recharts), host z trzema trybami — **domyślnie serwer na `http://localhost:5099` + interfejs w domyślnej przeglądarce + ikona w zasobniku** (`TrayHost`), opcjonalnie natywne okno WinForms + WebView2 (`--desktop`) oraz tryb API (`--headless`) — a także testy xUnit, skrypty publikacji i instalatora oraz dokumentacja. Wszystkie 8 modułów korzysta z rzeczywistych danych systemowych; nie ma danych przykładowych ani przycisków bez akcji.

## Środowisko weryfikacji

| Element | Wartość |
| --- | --- |
| System | Microsoft Windows 11 Pro 10.0.26300 (build 26300), x64 |
| Sprzęt | AMD Ryzen 5 2600 (6 rdzeni / 12 wątków), 15,9 GB RAM, NVIDIA GeForce RTX 4060 Ti, dyski C: (476 GB) i D: (932 GB) |
| Uprawnienia sesji | **użytkownik standardowy (bez podniesienia)** — `isElevated: false` |
| .NET | SDK 8.0.428 (środowisko uruchomieniowe 8.0.34), SDK 11.0.101 (użyte do budowy) |
| Node / npm | v26.15.0 / 11.21.3 |
| WebView2 Runtime | 159.0.4402.x (zainstalowany; potrzebny tylko dla `--desktop`) |
| Domyślna przeglądarka | Mozilla Firefox (`FirefoxURL-308046B0AF4A39CB`) — użyta do testu trybu `localhost` |
| Inno Setup (`iscc`) | **niedostępny** na tej maszynie |

## Co zostało zweryfikowane (faktycznie uruchomione)

### Budowa i testy
- `npm run build` (`tsc --noEmit && vite build`) — sukces; wynik `wwwroot/index.html`, `assets/index-*.css` (39 kB) i `assets/index-*.js` (700 kB, gzip 194 kB) + `favicon.ico`.
- `dotnet build src/WindowsPCOptimizer.App -c Debug` — 0 błędów, 0 ostrzeżeń kompilatora C#. Pozostaje jedno ostrzeżenie MSBuild `MSB3277` (konflikt `WindowsBase` 4.0 vs 5.0 wynikający z pakietu Microsoft.Web.WebView2 zawierającego bibliotekę WPF); nie wpływa na działanie aplikacji WinForms.
- `dotnet test tests/WindowsPCOptimizer.Tests` — **58/58 testów zaliczonych** w konfiguracji Debug i Release (czas ~40–70 s, w tym test skanowania katalogu głównego dysku). Wśród nich 7 nowych testów `LaunchOptionsTests` (domyślny tryb przeglądarki i port 5099, przełączniki `--desktop`/`--headless`/`--port`/`--no-open`/`--elevated`, walidacja portu, argumenty restartu z UAC).
- `scripts/build-installer.ps1` — frontend zbudowany, testy Release zaliczone, publikacja self-contained `win-x64` utworzona (`artifacts/publish/win-x64`, 174,3 MB). Krok Inno Setup pominięty z czytelnym komunikatem (brak `iscc`).

### Testy smoke API (uruchomiony opublikowany exe, `--headless --port 5100` oraz build Debug na 5099)
| Obszar | Wynik |
| --- | --- |
| `/api/health`, `/api/app/info` | OK; wersja 1.0.0, .NET 8.0.34, X64, `isElevated=false` |
| `/api/overview` | OK (~1,3 s po rozgrzaniu cache); ocena kondycji 60–70, realne CPU/RAM/GPU/dyski, rekomendacje z nawigacją, temperatura — jasny komunikat o braku czujników ACPI |
| `/api/monitor/snapshot`, `/api/processes` | OK; 265 procesów, CPU/RAM/GPU/sieć/dyski; procesy krytyczne oznaczone |
| `/api/cleaner/scan?force=true` | OK (~5 s); 8 kategorii, ~20 GB do odzyskania; `windows-temp` i `update-cache` poprawnie oznaczone jako wymagające administratora / puste |
| `/api/cleaner/clean` | bez `confirmed` → odrzucone; z potwierdzeniem dla `shader-cache` + `thumbnail-cache` → usunięto 33 pliki, zwolniono 6,88 MB, wpis w historii i logach |
| `/api/cleaner/disk-usage?root=C:\` | OK (~35 s); rzeczywiste rozmiary katalogów głównych (Users 195,8 GB, Windows 42,1 GB, …); ścieżki inne niż litera dysku odrzucone |
| `/api/startup` | OK; 24 wpisy (10 włączonych, 14 wyłączonych, 0 brakujących plików), wpisy HKLM oznaczone jako wymagające administratora |
| `/api/startup/{id}/toggle` + `/restore` | Na utworzonym na czas testu wpisie `PCO_SmokeTestEntry` (HKCU Run): wyłączenie → `hasBackup=true`, przywrócenie → `enabled=true`, `hasBackup=false`; wpis i wartość `StartupApproved` usunięte po teście |
| `/api/tweaks` | OK; 7 ustawień. Na tej maszynie wszystkie 7 było już wcześniej zastosowanych — stan odczytany niezależnie od rejestru i `powercfg` (zgodny) |
| `/api/tweaks/{id}/apply` / `revert` / undo | Na `menu-delay` z tymczasowym `MenuShowDelay=400`: apply → 100 ms + kopia, revert → 400 ms, ponowny apply + cofnięcie z historii → 400 ms; na koniec przywrócono pierwotne 0 ms. Nieznane ID → czytelny błąd |
| `/api/performance/analysis` | OK (~150 ms); rekomendacje `end-process` (PID + nazwa) i `navigate` |
| `/api/processes/kill`, `/api/performance/kill` | bez potwierdzenia → odrzucone; złą nazwa procesu → odrzucone; PID 4 (System) → odrzucone; potwierdzone zakończenie pomocniczego `cmd.exe` → sukces, wpis w historii |
| `/api/diagnostics/*` | `run-all` 9 kontroli w ~5–7 s; wyniki: system-info OK, security OK (Defender i zapora aktywne), pending-reboot ostrzeżenie, disk-health OK, network OK, event-errors ostrzeżenie (385 błędów, 6 krytycznych w 7 dni), sfc/DISM/CHKDSK `unavailable` (brak administratora); zapis raportu → ocena 90/100, raport na liście |
| `/api/settings` GET/PUT, `/api/settings/backup`, `/api/settings/restore`, `/api/settings/backups` | round-trip zapisu, kopia `settings-*.json`, przywrócenie kopii; walidacja nazwy pliku i wymóg potwierdzenia |
| `/api/updates/check` | bez skonfigurowanego manifestu → komunikat i brak połączenia sieciowego |
| `/api/history`, `/api/logs` | filtry kategorii/poziomu/źródła działają; historia zawiera wpisy z kategorii cleaner/startup/tweaks/performance/diagnostics/settings |

### Interfejs graficzny (opublikowany exe, WebView2)
- Okno 1420×900 uruchamia się z ikoną i tytułem „Windows PC Optimizer”; pojedyncza instancja (muteks) aktywna.
- Wszystkie 8 stron renderuje się z realnymi danymi; konsola WebView2 bez błędów JavaScript (po dodaniu `favicon.ico` usunięto jedyny wcześniejszy 404).
- Sprawdzone interakcje przez Chrome DevTools Protocol na działającym WebView2:
  - Diagnostyka: „Uruchom wszystkie” → paski postępu → wyniki i toast po zakończeniu → „Zapisz raport” → raport na liście.
  - Ustawienia: przełączanie zakładek Ogólne / Historia operacji (13 wierszy) / Logi (42 wiersze) / Kopie ustawień (1 kopia) / Aktualizacje.
  - PC Cleaner: podgląd kategorii (modal z 250 największymi plikami) i zamknięcie.
  - Sidebar: przechodzenie między wszystkimi stronami.
- Zrzuty ekranu z weryfikacji zapisano w `%TEMP%\opencode\pco-gui-*.png` (poza repozytorium).

### Tryb przeglądarki `http://localhost` (domyślny, opublikowany exe — zweryfikowany)

- Uruchomienie `WindowsPCOptimizer.exe` **bez argumentów**: proces żyje w tle bez okna (`MainWindowHandle=0`), serwer odpowiada na `http://localhost:5099`, `http://127.0.0.1:5099` i `http://[::1]:5099` (`/api/health` → `{"status":"ok","app":"WindowsPCOptimizer",...}`), `/` zwraca zbudowany interfejs, `/api/overview` zwraca realne dane (ocena 60–70, `Microsoft Windows 11 Pro`).
- Program otworzył interfejs w domyślnej przeglądarce: proces `firefox.exe` z adresem `localhost:5099` w linii poleceń, okno o tytule „Windows PC Optimizer - Mozilla Firefox”.
- Ikona w zasobniku tworzona przez `TrayHost` (ApplicationContext + NotifyIcon); **menu tray nie zostało przeklikane automatycznie** (kod: Otwórz w przeglądarce / Kopiuj adres / Zakończ).
- `--no-open --port 5110`: serwer startuje na `http://localhost:5110` bez otwierania przeglądarki; log: „Uruchomiono w trybie przeglądarki: http://localhost:5110”.
- **Druga instancja** (`--no-open --port 5110` przy działającej pierwszej): kończy się w ~0,3 s z kodem 0, nie tworzy drugiego serwera; pierwsza instancja nadal odpowiada. Bez `--no-open` druga instancja otwiera kartę z istniejącym interfejsem (ta ścieżka wywołuje to samo `OpenInBrowser`, które zadziałało przy pierwszym starcie).
- **Zajęty port**: przy porcie 5110 zablokowanym przez inny program (listenery TCP na 127.0.0.1 i ::1) program automatycznie uruchomił serwer na `http://localhost:5111` (log potwierdza wybrany adres).
- **Tryb `--desktop`** po refaktorze nadal działa: okno „Windows PC Optimizer”, 6 procesów `msedgewebview2.exe` powiązanych z aplikacją, poprawne zamknięcie (0 procesów aplikacji po zamknięciu okna).
- `--headless` działa jak wcześniej (API pod `127.0.0.1:<port>`).

## Czego NIE zweryfikowano (ograniczenia środowiska)

- **Podniesienie uprawnień (UAC)** — przycisk „Uruchom jako administrator” (`/api/app/elevate` z argumentem `--elevated` i oczekiwaniem na zwolnienie muteksu) nie został przetestowany end-to-end; sesja jest standardowa, więc nie testowano też realnych operacji administracyjnych.
- **Funkcje wymagające administratora**: czyszczenie `C:\Windows\Temp` i `SoftwareDistribution\Download`, przełączanie wpisów autostartu w HKLM, `sfc /verifyonly`, `DISM /CheckHealth`, `chkdsk`. Kod zwraca dla nich `unavailable`/czytelny komunikat i taki stan zaobserwowano; ścieżki „szczęśliwe” nie były uruchamiane.
- **Czujniki temperatur (ACPI/WMI)** — na tej maszynie niedostępne; UI i API poprawnie to komunikują, ale nie widziano realnego odczytu temperatury.
- **Tweak `power-plan`** — wykrywanie aktywnego planu zweryfikowane wobec `powercfg /getactivescheme`; samo przełączanie planu i cofanie nie było wykonywane (plan „Wysoka wydajność” był już aktywny, a test go nie zmieniał).
- **Autostart z folderów (folder startup)** — wyłączanie/przywracanie przetestowane tylko dla wpisu z rejestru `Run` (HKCU). Wpisy folderowe korzystają z tej samej logiki `StartupApproved` (gałąź `StartupFolder`), ale nie zostały przełączone w teście.
- **Instalator Inno Setup** — skrypt `installer/WindowsPCOptimizer.iss` nie został skompilowany z braku `iscc`; zweryfikowano samą publikację i działanie opublikowanego exe.
- **Windows 10, inne wersje buildów, dyski inne niż C:, wiele monitorów / skalowanie DPI** — nietestowane.
- **Testy UI** — brak automatycznego frameworka E2E w repozytorium; interfejs sprawdzono skryptami CDP i zrzutami ekranu (skrypty w `%TEMP%\opencode`, nie są częścią projektu).
- **Tryb przeglądarki — interakcje i inne przeglądarki** — w Firefoksie potwierdzono tylko poprawne otwarcie strony (tytuł okna, żądania do serwera); nie przeklikałem tam wszystkich modułów ani nie testowałem w Chrome/Edge/Opera/Brave. Testy interakcji (CDP) wykonano w oknie WebView2 (Chromium), a strona nie używa żadnego API specyficznego dla WebView2.
- **Menu ikony tray** (Otwórz w przeglądarce / Kopiuj adres / Zakończ) — nie przeklikane automatycznie; ścieżka otwierania przeglądarki zweryfikowana przy starcie programu.
- **Restart z UAC w trybie przeglądarki** — argumenty (`--elevated --port N --no-open`) sprawdzone testami jednostkowymi; rzeczywistego restartu z podniesieniem uprawnień nie wykonano (brak admina).

## Dane pozostawione w środowisku lokalnym

Po testach smoke w `%LOCALAPPDATA%\WindowsPCOptimizer\optimizer.db` znajdują się autentyczne wpisy historii (czyszczenie, test autostartu, zmiany `menu-delay`, zakończenie procesu pomocniczego, kopie ustawień, raporty diagnostyczne #1–#3) oraz kopia `backups\settings-*.json`. Rejestr użytkownika i system zostały przywrócone do stanu pierwotnego (wpis testowy autostartu usunięty, `MenuShowDelay` = 0, `StartupApproved` dla wpisu testowego usunięty). Bazę można bezpiecznie usunąć — aplikacja odtworzy ją przy następnym starcie.
