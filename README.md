# Windows PC Optimizer

Lokalna aplikacja dla Windows 10/11 (x64) do bezpiecznej optymalizacji komputera: czyszczenie plików tymczasowych, monitor systemu w czasie rzeczywistym, zarządzanie autostartem, odwracalne ustawienia Windows, diagnostyka oraz analiza wydajności.

Domyślnie uruchamia się jak lokalna aplikacja webowa: proces startuje serwer tylko na pętli zwrotnej pod adresem **http://localhost:5099** i otwiera interfejs w domyślnej przeglądarce. Ikona w zasobniku systemowym (tray) pozwala otworzyć kartę ponownie lub zakończyć program. Opcjonalnie dostępny jest też natywny tryb okna WebView2 (`--desktop`).

Wszystkie dane pochodzą z rzeczywistych źródeł systemowych (liczniki wydajności, WMI, rejestr, `powercfg`, narzędzia Windows). Aplikacja nie łączy się z internetem poza jawnym sprawdzeniem aktualizacji z adresu podanego przez użytkownika i nie zbiera telemetrii.

## Pobieranie gotowej wersji

Publiczne repozytorium (źródła + gotowe wydania): **https://github.com/tateskoonia/WindowsPCOptimizer-Releases**

1. Wejdź na stronę [Releases](https://github.com/tateskoonia/WindowsPCOptimizer-Releases/releases/latest).
2. Pobierz `WindowsPCOptimizer-1.0.0-win-x64.zip` i rozpakuj do dowolnego folderu.
3. Uruchom `WindowsPCOptimizer.exe` — interfejs otworzy się w domyślnej przeglądarce pod adresem `http://localhost:5099`, a ikona pojawi się w zasobniku systemowym.

Wersja jest **przenośna (portable)**: nie wymaga instalacji .NET ani Node.js, nic nie zapisuje do rejestru systemowego poza zmianami, które sam zatwierdzisz w modułach aplikacji. Dane programu (baza SQLite, kopie ustawień, logi) trafiają do `%LOCALAPPDATA%\WindowsPCOptimizer`.

## Funkcje

| Moduł | Co robi |
| --- | --- |
| **Pulpit** | Ocena kondycji systemu (0–100) wyliczana z realnych pomiarów, karty CPU/RAM/GPU/dyski, temperatury (jeśli sterownik je udostępnia), rekomendacje z przejściem do modułu. |
| **Czyszczenie** | Skanowanie i usuwanie wyłącznie z białej listy: folder tymczasowy użytkownika, `C:\Windows\Temp`, cache przeglądarek (Edge/Chrome/Firefox/Opera/Brave), cache shaderów, zrzuty awarii, cache miniatur, pobrane aktualizacje Windows, Kosz. Podgląd plików przed usunięciem, analiza zajętości dysku. |
| **Monitor** | Wykresy na żywo: CPU, RAM, GPU, sieć, dyski. Tabela procesów z wyszukiwaniem, sortowaniem i zakończeniem procesu (po potwierdzeniu, procesy krytyczne zablokowane). |
| **Autostart** | Odczyt wpisów z rejestru `Run` (HKCU/HKLM, 32/64-bit) i folderów Autostart. Włączanie/wyłączanie przez `StartupApproved` z kopią poprzedniego stanu i przyciskiem „Cofnij zmianę”. |
| **Wydajność** | Analiza bieżącego obciążenia, największe procesy pod kątem CPU i RAM, rekomendacje wynikające z pomiarów. |
| **Ustawienia Windows** | 7 odwracalnych zmian: efekty wizualne, przezroczystość, animacje, plan zasilania (najwyższa wydajność), aplikacje w tle, Game DVR, opóźnienie menu. Każda zmiana zapisuje kopię poprzedniej wartości. |
| **Diagnostyka** | 9 kontroli: informacje o systemie, bezpieczeństwo (Defender/zapora), oczekujący restart, kondycja dysków (SMART), sieć, błędy w dzienniku zdarzeń, `sfc /verifyonly`, `DISM /ScanHealth`, `chkdsk` (tylko odczyt). Wyniki w tle z postępem, zapis raportów. |
| **Ustawienia** | Konfiguracja programu, historia operacji z cofaniem, logi, kopie zapasowe ustawień, sprawdzanie aktualizacji. |

## Zasady bezpieczeństwa

- Czyszczenie usuwa pliki tylko z jawnie zdefiniowanych, bezpiecznych lokalizacji; każda ścieżka jest dodatkowo weryfikowana przez `PathSafety.IsSafeToDelete` (odrzuca katalogi systemowe, traversal, same katalogi główne).
- Program **nie** wyłącza Windows Defender, zapory ani Windows Update, nie modyfikuje usług systemowych, nie „optymalizuje” pamięci w sposób fikcyjny.
- Każda zmiana w rejestrze / planie zasilania / autostarcie jest poprzedzona kopią zapasową w lokalnej bazie SQLite i może zostać cofnięta (moduł zmiany lub Historia operacji).
- Operacje nieodwracalne (czyszczenie, zakończenie procesu) wymagają jawnego potwierdzenia w interfejsie **i** w API (`confirmed: true`).
- Procesy krytyczne systemu (System, lsass, csrss, wininit, services, svchost, sam proces aplikacji itd.) nie mogą zostać zakończone — blokada po stronie backendu.
- Telemetria jest trwale wyłączona (nie da się jej włączyć przez API).
- Wszystko działa lokalnie: serwer HTTP nasłuchuje wyłącznie na interfejsie lokalnym (`localhost` / `127.0.0.1` / `::1`), domyślnie na porcie 5099. Nie wymaga internetu ani konta w chmurze.

## Wymagania

- Windows 10 1903+ / Windows 11, x64.
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (do budowania) lub opublikowana wersja self-contained (do uruchomienia).
- Node.js 18+ / npm (do zbudowania frontendu).
- Dowolna nowoczesna przeglądarka (domyślny tryb `localhost`) — WebView2 nie jest potrzebny.
- Microsoft Edge WebView2 Runtime — tylko dla opcjonalnego trybu natywnego okna (`--desktop`); na Windows 11 zazwyczaj już zainstalowany, a instalator może go doinstalować.

## Szybki start (z kodu źródłowego)

```powershell
# 1. Frontend (buduje do src/WindowsPCOptimizer.App/wwwroot)
cd frontend
npm install
npm run build

# 2. Backend + interfejs w przeglądarce (http://localhost:5099) + ikona w tray
cd ..
dotnet run --project src/WindowsPCOptimizer.App -c Release
```

### Tryby uruchomienia i przełączniki

| Przełącznik | Działanie |
| --- | --- |
| *(brak)* | **Domyślnie:** serwer na `http://localhost:5099`, interfejs w domyślnej przeglądarce, ikona w zasobniku (menu: Otwórz w przeglądarce / Kopiuj adres / Zakończ). |
| `--port <N>` | Inny port niż 5099. Gdy port jest zajęty, program automatycznie próbuje kolejnych 20 portów (5099–5118). |
| `--no-open` | Nie otwieraj przeglądarki przy starcie (serwer i tray działają dalej). |
| `--desktop` | Natywne okno WinForms + WebView2 (dawny tryb desktopowy). |
| `--headless` | Tylko API pod `http://127.0.0.1:<port>` — bez interfejsu i bez tray (testy, automatyzacja). |

- Ponowne uruchomienie `WindowsPCOptimizer.exe` w trybie przeglądarki (gdy program już działa) nie tworzy drugiej instancji — tylko otwiera kartę z działającym interfejsem (`http://localhost:<port>`).
- Zamknięcie karty przeglądarki nie zatrzymuje serwera — program zamyka się przez menu ikony w tray: **Zakończ**.
- „Uruchom jako administrator” w interfejsie restartuje program w tym samym trybie i na tym samym porcie (z `--elevated`).

Przykład trybu headless (tylko API):

```powershell
dotnet run --project src/WindowsPCOptimizer.App -c Release -- --headless --port 5099
# GET http://127.0.0.1:5099/api/health
```

### Uruchomienie jako administrator

Część funkcji (folder `C:\Windows\Temp`, pobrane aktualizacje, wpisy autostartu w HKLM, `sfc`, `DISM`, `chkdsk`, odczyt SMART) wymaga podniesionych uprawnień. Bez nich moduły pokazują czytelny komunikat „wymaga administratora” zamiast błędu. Przycisk „Uruchom jako administrator” w interfejsie restartuje aplikację z podniesieniem uprawnień przez UAC (`Verb = "runas"`, nowa instancja z argumentem `--elevated` przejmuje muteks po zamknięciu poprzedniej) — manifest `requireAdministrator` nie jest wymagany, więc program działa też w trybie standardowym.

## Budowanie i testy

```powershell
dotnet build WindowsPCOptimizer.slnx -c Debug
dotnet test tests/WindowsPCOptimizer.Tests -c Debug
```

Testy jednostkowe (xUnit) obejmują m.in.: bezpieczeństwo ścieżek, bazę SQLite (ustawienia, historia, logi, kopie zapasowe), czyszczenie na piaskownicy (filtry wieku, białe listy, potwierdzenia), migawki rejestru (HKCU, sprzątane), usługi systemowe odczytowo oraz cofanie zmian.

### Publikacja i instalator

```powershell
# Publikacja self-contained win-x64 + opcjonalny instalator Inno Setup (jeśli zainstalowany iscc)
powershell -ExecutionPolicy Bypass -File scripts/build-installer.ps1
```

Wynik: `artifacts/publish/win-x64/WindowsPCOptimizer.exe` oraz — gdy dostępny jest Inno Setup 6 — `artifacts/installer/WindowsPCOptimizer-Setup-1.0.0.exe`. Skrypt instalatora to `installer/WindowsPCOptimizer.iss`.

## Struktura projektu

```
WindowsPCOptimizer.slnx
src/
  WindowsPCOptimizer.Core/        biblioteka net8.0-windows: modele, SQLite, usługi, P/Invoke, WMI
  WindowsPCOptimizer.App/         host: Kestrel (minimal API) + wwwroot + tray (tryb przeglądarki) / WinForms + WebView2 (--desktop)
  WindowsPCOptimizer.App/wwwroot/ zbudowany frontend (React/Vite)
frontend/                         React 18 + TypeScript + Tailwind + Recharts + lucide-react
tests/WindowsPCOptimizer.Tests/   testy xUnit
installer/WindowsPCOptimizer.iss  skrypt Inno Setup
scripts/build-installer.ps1       publikacja + instalator
docs: README.md, ARCHITECTURE.md, PROJECT_STATUS.md, TODO.md, CHANGELOG.md
```

## Dokumentacja

- [`ARCHITECTURE.md`](ARCHITECTURE.md) — architektura, przepływ danych, API, baza danych, mechanizmy bezpieczeństwa.
- [`PROJECT_STATUS.md`](PROJECT_STATUS.md) — aktualny stan projektu, co zostało zweryfikowane i w jakim środowisku.
- [`TODO.md`](TODO.md) — znane ograniczenia i pomysły na przyszłość.
- [`CHANGELOG.md`](CHANGELOG.md) — historia zmian.

## Rozwiązywanie problemów

- **Pusta strona / brak interfejsu** — sprawdź, czy `wwwroot/index.html` istnieje w folderze aplikacji (`npm run build` w `frontend/`). W trybie headless API działa niezależnie od frontendu.
- **Przeglądarka się nie otworzyła** — wejdź ręcznie na `http://localhost:5099` (lub port wypisany w logu aplikacji); ikona w tray → „Kopiuj adres” / „Otwórz w przeglądarce”.
- **Port zajęty** — program sam szuka wolnego portu w zakresie 5099–5118; możesz też podać `--port 6000`. Gdy 20 kolejnych portów jest zajętych, pojawi się komunikat.
- **„Brak WebView2”** — dotyczy tylko trybu `--desktop`; w domyślnym trybie przeglądarki zainstaluj nic nie trzeba.
- **Brak temperatur / liczników GPU** — zależy to od sterowników i uprawnień; aplikacja wyraźnie oznacza brak danych zamiast pokazywać wartości przykładowe.
- **Druga instancja** — aplikacja jest jednokrotna (muteks globalny); w trybie przeglądarki ponowne uruchomienie otwiera kartę działającego interfejsu, w trybie `--desktop` przywraca istniejące okno.
