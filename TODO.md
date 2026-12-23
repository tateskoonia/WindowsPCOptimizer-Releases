# TODO / znane ograniczenia

## Do weryfikacji na maszynie z uprawnieniami administratora

- [ ] Przetestować `/api/app/elevate` (restart z UAC, przekazanie `--elevated`, przejęcie muteksu) w opublikowanej wersji.
- [ ] Czyszczenie `C:\Windows\Temp` i `C:\Windows\SoftwareDistribution\Download` z podniesionymi uprawnieniami (obecnie tylko ścieżka „brak uprawnień”).
- [ ] Przełączanie i przywracanie wpisów autostartu w `HKLM\...\Run` (32/64-bit) oraz folderu „wszyscy użytkownicy”.
- [ ] Przełączenie autostartu wpisu z folderu użytkownika (gałąź `StartupApproved\StartupFolder`).
- [ ] Uruchomienie `sfc /verifyonly`, `DISM /Online /Cleanup-Image /CheckHealth`, `chkdsk C: /scan` i weryfikacja parsowania kodów wyjścia/postępu.
- [ ] Odczyt temperatur ACPI/WMI na sprzęcie, który je udostępnia (tutaj czujniki były niedostępne).
- [ ] Przełączenie planu zasilania (`powercfg /setactive`) i cofnięcie na innym planie niż „Wysoka wydajność”.

## Instalator i dystrybucja

- [ ] Zainstalować Inno Setup 6 i zbudować `WindowsPCOptimizer-Setup-1.0.0.exe` (`scripts\build-installer.ps1`); zweryfikować instalację, deinstalację i skróty.
- [ ] Opcjonalnie: dołączyć `installer\redist\MicrosoftEdgeWebView2Setup.exe` (Evergreen Bootstrapper) — skrypt `.iss` automatycznie wykryje plik i doinstaluje WebView2, jeśli go brakuje. W domyślnym trybie przeglądarki WebView2 nie jest potrzebny (tylko dla `--desktop`).
- [ ] Rozważyć podpisanie kodu exe/instalatora (Authenticode), aby uniknąć ostrzeżeń SmartScreen.
- [ ] Opcjonalnie: publikacja jako pojedynczy plik (`PublishSingleFile`) — obecnie folder (174 MB self-contained) dla przewidywalności WebView2 `WebView2Loader.dll`.

## Funkcje / ulepszenia

- [ ] Analiza zajętości dysku: możliwość wyboru podfolderu (teraz tylko katalog główny dysku), anulowanie długiego skanowania, zapis wyników w tle.
- [ ] Czyszczenie: przywracanie punktu przywracania / harmonogram automatyczny (poza zakresem wersji 1.0).
- [ ] Monitor: konfigurowalna liczba punktów historii wykresów, eksport próbek.
- [ ] Diagnostyka: więcej kontroli (np. punkt przywracania, backupy, sterowniki), eksport raportu do PDF/HTML.
- [ ] Ustawienia: motyw jasny jest walidowany w backendzie (`light`), ale frontend ma wyłącznie paletę ciemną — należy albo dodać motyw jasny, albo usunąć pole z modelu (obecnie UI go nie pokazuje).
- [ ] `SettingsService` — autonomiczny harmonogram przypomnień o czyszczeniu (opcjonalnie).
- [ ] Testy E2E interfejsu (np. Playwright wobec trybu `--headless` / `http://localhost:5099`) zamiast skryptów CDP — obejmą też przeglądarki inne niż WebView2.
- [ ] Testy manualne trybu przeglądarki w Chrome/Edge/Firefox: wszystkie moduły, menu tray (Otwórz w przeglądarce, Kopiuj adres, Zakończ), restart z UAC.
- [ ] Opcjonalnie: przycisk „Otwórz w przeglądarce” także w trybie `--desktop` (obecnie desktop używa własnego okna WebView2; serwer słucha na losowym porcie 127.0.0.1).
- [ ] Opcjonalnie: token sesji w URL/fetch dla trybu lokalnego serwera (obecnie API na localhost nie wymaga uwierzytelnienia — każde lokalne procesy mogą wywołać `/api/*`, tak jak w wersji desktop).
- [ ] Testy jednostkowe dla `StartupService.SetEnabled` z wstrzykiwalnym rejestrem (obecnie testowane tylko odczytowo + ręczny smoke na HKCU).
- [ ] Testy `TweakService.Apply/Revert` na izolowanym kluczu testowym (obecnie smoke na `menu-delay` z przywróceniem).

## Drobne uwagi techniczne

- Ostrzeżenie MSBuild `MSB3277` (WindowsBase 4.0 vs 5.0) pochodzi z pakietu Microsoft.Web.WebView2 (składnik WPF). Można wyciszyć, wykluczając `Microsoft.Web.WebView2.Wpf.dll` z referencji, jeśli w przyszłości przeszkadza.
- `DiskUsage` skanuje cały katalog główny dysku (na tej maszynie ~35 s dla ~477 GB) — w interfejsie jest spinner i komunikat; brak anulowania.
- Baza SQLite i katalog WebView2 rosną w `%LOCALAPPDATA%\WindowsPCOptimizer`; historia/logi są ograniczane (logi do 5000 wpisów), historii nie przycinamy.
- `Program.ShowFatal` nie zapisuje wyjątku do bazy logów (komunikat odwołuje się do logów) — do poprawy: zapis do pliku `%LOCALAPPDATA%\WindowsPCOptimizer\logs\fatal.log`.
