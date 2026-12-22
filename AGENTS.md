# AGENTS.md: Amadeusz (LokalneAI)

Instrukcja dla agentów AI (Claude Fable, Claude Opus, Cursor i inni), którzy pracują w tym repozytorium.
Claude Code czyta ją przez `CLAUDE.md`.

## Co to jest

Pół-harness dla lokalnych modeli językowych (Bielik w Ollamie) i okno testowe. Biblioteka jest osadzana w programach
biura ODS: użytkownik pisze po polsku, model wybiera polecenie z profilu, biblioteka je sprawdza, a program-gospodarz
wykonuje. Nic nie wychodzi do internetu. Nazwa repozytorium to Amadeusz, a projekty w kodzie nazywają się `LokalneAI.*`.

**Jeśli osadzasz bibliotekę w programie albo ją zmieniasz, najpierw przeczytaj
[docs/biblioteki-dla-agentow.md](docs/biblioteki-dla-agentow.md).** Jeśli masz **użyć** działającego Amadeusza (zapytanie
do modelu przez bramę, podpięcie programu, umiejętność bez klikania, odczyt ustawień), czytaj
[docs/sterowanie.md](docs/sterowanie.md); porty: [docs/porty.md](docs/porty.md).

## Mapa

| Ścieżka | Co to jest |
|---|---|
| `LokalneAI.Harness` | rdzeń (.NET Standard 2.0): sesja, profile, wykonawcy, strażnicy, klienci modelu; podagenci (`Session\SubAgents.cs`: `ISubAgentHost`, `SubAgentRunner`, narzędzie `zlec_podagentowi` — zlecenia z jednego kroku równolegle); obrazy dla modelu (`LlmMessage.Images`, `HarnessSession.SendAsync(tekst, obrazy)`); tablica (`Whiteboard\Board.cs`: `BoardSnapshot` — opis tablicy dla modelu, `WhiteboardExecutor` — rysuj, wyczysc_rysunki) |
| `LokalneAI.Harness.Wpf` | panel rozmowy `HarnessPanel` (net48 i net10.0-windows): wpisy „Krok N” (`ShowModelSteps`), kafelki podagentów nad polem polecenia (`AgentTile`, „Przerwij”) i wpis `Agent` z przebiegiem jako drzewo (`PanelEntry.Children`); wklejony obrazek do modelu (`ImagesForModel`, miniatury nad polem, `ClipboardImages`) |
| `LokalneAI.Harness.Postgres` | SQL tylko do odczytu dla profilu `cde` (Npgsql 8) |
| `LokalneAI.Harness.Office` | Word, Excel, Outlook i PowerPoint dla profilu `office` przez COM zainstalowanego Microsoft 365 (późne wiązanie, bez paczek Interop; `OfficeExecutor`, `OfficeOptions`) |
| `LokalneAI.Harness.Ocr` | OCR skryptem (Tesseract 5, dane tessdata_fast pobierane do `%LOCALAPPDATA%\LokalneAI\tessdata`) i PDF (PDFium z `bblanchon.PDFium.Win32` przez Docnet.Core, ale bez jego dołączonego PDFium 110: tekst i render stron; PDFsharp 6.1 MIT: scalanie, wycinanie, obrót) dla umiejętności `ocr`, `czytanie` (Word, PDF i obrazy → Markdown bez AI: `DocumentConverter`, narzędzia `czytaj_dokument`, `dokument_do_md`) i poleceń `pdf_*` w `office`; `OcrExecutor`, `OcrEngine`, `OcrOptions`, `PdfTools`, `OcrLanguages` |
| `LokalneAI.Harness.Rfem` | czytnik plików RFEM 5 (.rf5) bez programu Dlubal dla umiejętności `rfem`: kontener ZIP/OLE (`Rf5Archive`, własny `CompoundFile`), tabele modelu z inżynierii wstecznej (`Rf5Parser`: węzły, linie, pręty, przekroje, materiały, PO/KO/KW), siatka (`Rf5Mesh`), siły w prętach z plików solvera (`Rf5Results`), `RfemExecutor`; otwarty RFEM 5 przez RF-COM (`Com\RfemCom.cs` — interfejsy vtable wygenerowane z biblioteki typów v5.7, `RfemComSession`, `RfemLive`: polecenia `rfem_otwarty*`, `rfem_wskaz`) |
| `LokalneAI.Harness.Tests` | testy xUnit, uruchamiane na net10.0 i net48 |
| `LokalneAI.App` | okno `LokalneAI.exe`: zakładki Czat, Code (asystent z uprawnieniami), Whiteboard (`WhiteboardView`: tablica, `CaptureWindow`, sesja przez `HarnessView.CreateBoardSession`) i Ustawienia (Gdzie liczyć — jedna lista komputerów z polem „licz” i kółkiem „główny”, `AgentMachinesViewModel`, przełączenie głównego przez `NetworkViewModel.SetMainAsync`, zapasowe dla bramy `NetworkViewModel.SpareTargets`; modele w chmurze; udostępnianie z „Kontekstem tego komputera”, „Gniazdami” (`SlotsChoice`, zmienna `OLLAMA_NUM_PARALLEL`), „Modelem domyślnym” i dozwolonymi modelami; kolejka); lista modeli z pozycją „domyślny” (`MainViewModel.DefaultModelItem`) i ulubionymi; wygląd jak TransmittalMaster (`Theme.xaml`: te same klucze kolorów i stylów, własny pasek tytułu z kartami); gospodarz podagentów `SubAgentHost` (zaznaczony komputer z listy, model do karty przez `ModelChooser` z `LokalneAI.Core`) |
| `LokalneAI.Gateway` | brama okna (Kestrel, net10.0): kolejka zapytań, liczenie na innych komputerach z wyborem wolnego zamiast zajętego głównego (`ComputeRouter.Pick`), model „domyślny” (`GatewayModels`: `domyslny`, nagłówek `X-LokalneAI-Modele`), udostępnianie w podsieci ([docs/siec.md](docs/siec.md)) |
| `LokalneAI.Core`, `LokalneAI.Core.Tests` | klient Ollamy okna i testy (także bramy: `GatewayTests`); `Storage\SkillLocations.cs` (foldery umiejętności: tryb deweloperski i instalacji) i `GitTraces.cs` („policjant” `.git` przy starcie) |
| `LokalneAI.Eval` | testy profili z prawdziwym modelem, rozmiar promptu, aktualizacja i przeszukiwanie wiedzy, spis poleceń umiejętności (`polecenia` → `docs\polecenia-umiejetnosci.md`, generator `SkillReference` w `LokalneAI.Harness\Profiles`) |
| `LokalneAI.Przyklad.WinForms` | najprostsze osadzenie (WinForms, .NET Framework 4.8) |
| `profile\<nazwa>` | profile asystenta (własne umiejętności użytkownika leżą poza repozytorium, w `%LOCALAPPDATA%\LokalneAI\umiejetnosci`, i nie uruchamiają poleceń: do mostu Tekli sięga tylko dostarczona `tekla`, SQL tylko dostarczone): `tekla`, `cde`, `pliki`, `komputer`, `mkk` (sama wiedza: programy Marka Kowolika i Robot, RFEM, IDEA, IFC z repozytorium MKK), `office` (dokumenty Word, Excel, Outlook, PowerPoint i PDF), `tlumaczenie` (sama wiedza: tłumaczenie tekstów biura na angielski ze słownikiem konstrukcyjnym), `ocr` (tekst ze skanów, zdjęć i PDF-ów bez warstwy tekstowej), `czytanie` (Word, PDF i obrazy jako Markdown bez AI, domyślnie w każdym profilu razem z `formatowanie`), `rfem` (modele RFEM 5 z pliku .rf5 bez Dlubala albo z otwartego RFEM 5 przez RF-COM: pręty, przekroje, długości, kombinacje, siły, reakcje, wskazanie kliknięciem), `tablice` (sama wiedza: tablice Żyburtowicza, połączenia DAST, SZS C5 — dane z OCR w `wiedza\dane\*.json`, `.md` generowane), zestaw `cs_program`, `cs_ifc`, `cs_konstrukcja`, `cs_polaczenia`, `cs_statyka`, `cs_rysunki`, `cs_robot` (sama wiedza z repozytorium CS-cheak_structures, podział w `profile\cs_program\README.md`; dokumentacja RFEM z CS w `rfem`), `transmittalmaster` (widok listy w uruchomionym TransmittalMasterze: grupowanie, filtry, sortowanie, szukanie, karty — przez rurę nazwaną `TransmittalMaster.Sterowanie`, wykonawca `ProgramPipeExecutor`, pole `rura` w `profil.json`; [docs/wtyczka-transmittalmaster.md](docs/wtyczka-transmittalmaster.md)), `cfd` (przewodnik od wyników RWIND i modelu RFEM 6 do podglądu 3D ciśnień wiatru w HTML: polecenia `cfd_*` wykonuje skrypt `C:\ODS\cfd_prezentacja\amadeusz.py` przez `ProgramScriptExecutor`, pole `skrypt` w `profil.json`, parametry-ścieżki w `sciezki`; liczy repozytorium `cfd_vtp`), `whiteboard` (tylko zakładka Whiteboard, ukryta w Code przez `ProfilesFolder.Hidden`: rysowanie na warstwie Amadeusza), `amadeusz` (sam Amadeusz: wiedza o oknie, portach, bramie, podpinaniu, `--autotest`, ustawieniach — przepisana z `docs\`; polecenia do odczytu stanu, ustawień, umiejętności i dzienników oraz `wybierz_umiejetnosci` — wykonawca `SelfExecutor` w `LokalneAI.App\HarnessView.Amadeusz.cs`; tylko modele lokalne i Claude) ([docs/profile.md](docs/profile.md)) |
| `szablony\` | szablon profilu i plików dla repozytoriów programów biura |
| `narzedzia\` | budowanie instalatora, porównanie modeli, `sprawdz_przyklady` (kompilacja przykładów z dokumentacji), `kopia_ollamy.ps1` (instalator działającej Ollamy do podmiany na serwerze biura; adres serwera w `kopia_ollamy.local.json`, skrypt niczego nie kopiuje na serwer) |
| `instalator\` | skrypty instalacji: program do `%ProgramFiles%\Amadeusz` (tylko do odczytu dla użytkowników; kopiowanie przez UAC w `czesc_administratora.ps1`), `MANIFEST.json` z SHA-256, migracja ze starego `%LOCALAPPDATA%\Programs\LokalneAI` |
| `docs\` | dokumentacja; spis niżej |

## Budowanie i testy

```powershell
dotnet build LokalneAI.sln          # gdy WPF się sypie przy budowaniu równoległym: dodaj -m:1
dotnet test LokalneAI.sln           # testy nie potrzebują Ollamy ani bazy
dotnet run --project narzedzia\sprawdz_przyklady -f net10.0-windows   # przykłady z docs\biblioteki-dla-agentow.md
.\LokalneAI.App\bin\Debug\net10.0-windows\LokalneAI.exe --autotest "pytanie" --wynik <folder>   # okno bez klikania
```

- Budowanie ma dawać **0 ostrzeżeń**, także CS1591 (brak `///` przy publicznym elemencie bibliotek).
- Testy z prawdziwym modelem (`LokalneAI.Eval test`) i zrzuty okna wymagają działającej Ollamy na `127.0.0.1:11434`.

## Zasady, których nie wolno łamać

1. **Nie testuj i nie skanuj dysku `A:`** (udział sieciowy z danymi budowy). Pracuj na kopiach lokalnych.
2. **Nie kasuj ani nie zastępuj istniejących plików** bez pytania użytkownika. Nowe rzeczy dodawaj obok.
3. **Commit i push tylko na wyraźne polecenie użytkownika.** Przed commitem przeszukaj zmiany pod kątem:
   - haseł,
   - `person_id`,
   - nazwisk i godzin osób,
   - plików `*.local.json` i folderu `wyniki\`.
4. **Baza CDE tylko w transakcji READ ONLY.** Rola, na którą łączy się program, może pisać. Nigdy nie używaj
   `polaczenie_admin.local.json`.
5. **Nie zapisuj do folderu `exchange` mostu TeklaBridge**, bo skrypt wykona się na otwartym modelu Tekli. Do prób służy
   `SimulatedModelExecutor`.
6. **Nie wołaj `POST /api/pull` w Ollamie**, żeby coś sprawdzić: na pobranym modelu to go aktualizuje (zmienia szablon).
   Do sprawdzania służą `/api/tags` i `/api/ps`.
7. **Biblioteki muszą działać na .NET Framework 4.8.** `LokalneAI.Harness` i `.Postgres` to netstandard2.0, bez API
   i zależności spoza niego.
8. **Bezpieczeństwo poleceń.** Model niczego nie wykonuje sam. Nowe możliwości dodaje się jako narzędzia z opisem,
   sprawdzaniem argumentów i pytaniem o zgodę przy zmianach (`IConfirmingExecutor`, `ConfirmMutation`).
9. **Brama nie otwiera niczego więcej niż liczenie.** Lista dozwolonych ścieżek jest w `GatewayServer.Routes`.
   Pobieranie, usuwanie i tworzenie modeli zostają zablokowane. Ollama słucha tylko na `127.0.0.1` — od 2026-11-27 sprawdza
   to `OllamaExposure` (`OLLAMA_HOST` nie z pętli zwrotnej albo port otwarty na adresie sieci = udostępnianie się nie
   włącza). Zapytania spoza podsieci i z przeglądarek (nagłówek `Origin`) są odrzucane. Inne komputery (decyzja użytkownika
   z 2026-11-20) wchodzą tylko przez HTTPS (TLS 1.2/1.3; `GatewayCertificate`, klient przypina odcisk — `GatewayTrust`, ale
   okno nigdy nie przypina po cichu: nowy komputer potwierdza się w oknie z pełnym odciskiem, `AgentMachineSetting.ConfirmedFingerprint`),
   tylko z hasłem gościa
   (`GatewayOptions.GuestPassword`, bez niego brama nie udostępnia; 5 złych = 10 min przerwy) i tylko na adresach kart
   sieci lokalnej bez VPN (`LanAccess.SharingNetworks`); zmiana adresu sieciowego wyłącza udostępnianie
   (`SharingStopped`, w oknie także po starcie — `shareOnLanAddresses`). Hasło gościa nie idzie dalej z bramy-gospodarza.
   Decyzje z 2026-11-26: `/lokalneai/info` bez hasła (i odpowiedź UDP) to tylko nazwa, wersja, port, udostępnianie,
   szyfrowanie, odcisk, karta z pamięcią i temperaturą, gniazda, kolejka (z sekundami liczenia) i kontekst; `model_domyslny`,
   `modele`, `wczytane` i `tokeny_na_s` tylko na 127.0.0.1 albo z dobrym hasłem gościa (inaczej każdy w sieci widzi, kto
   i kiedy używa AI); hasło przy opisie: nagłówek `X-LokalneAI-Gosc` 1/0, złe liczy się do przerwy. Nazwy pól JSON
   najwyższego poziomu bez wielkich liter i znaków spoza ASCII, każde pole raz (także w `options`) — inaczej 400
   (`GatewayServer.ParseBody`; Ollama dopasowuje pola bez względu na wielkość liter i bierze ostatnie powtórzenie, więc
   limity dawały się obejść). Gość: tylko dozwolone opcje Ollamy (lista), `num_predict` do 4096 (`MaxPredictForOthers`),
   zapytanie do 10 minut (`GuestRequestTimeout`), najwyżej 64 połączeń (`MaxGuestConnections`). Gość bez `num_ctx` dostaje kontekst komputera; przy liście dozwolonych modeli widzi i liczy
   tylko je (nazwa dokładna; `/api/tags`, `/api/ps`, `/v1/models` filtrowane, `/api/show` innego modelu — 403). Hasło
   zapisane pod nazwą komputera idzie pod inny adres tylko przy tym samym przypiętym certyfikacie obu adresów, a komputer,
   który odrzucił hasło, router pomija przez 5 minut.
10. **Nie otwieraj portów w sieci podczas prób.** Testy i kontrola bez klikania używają `LoopbackCountsAsLan` /
    `--udostepnij`, bo port tylko na `127.0.0.1` nie wywołuje okna zapory Windows. Nie uruchamiaj
    `FirewallSetup.SetupAsync` (zmienia zaporę, wymaga administratora) bez prośby użytkownika.
11. **Chmura: tylko Anthropic, OpenAI i Google, tylko gdzie profil pozwala.** Decyzja użytkownika (2026-11-07):
    profil `cde` — modele lokalne i Claude; DeepSeek wyłącznie lokalnie. Pilnują tego `CloudProvider`
    i `HarnessSession` (pole `chmura` w `profil.json`). Nie dopisuj dostawców do profili bez prośby użytkownika.
    **Nie wysyłaj płatnych zapytań do chmury bez zgody użytkownika** — testy na podstawionym `HttpMessageHandler`.
    Kluczy API nie czytaj, nie wypisuj i nie zapisuj poza `CloudKeyStore` (`%APPDATA%\LokalneAI\klucze.json`, DPAPI).
12. **Hasła, loginy i adresy serwerów nigdy w repozytorium.** Dane baz, FTP i SMB trzyma `CredentialVault` w Menedżerze
    poświadczeń Windows (okno: Ustawienia → Menedżer poświadczeń); w kodzie i dokumentacji tylko przykłady (`serwer`, `baza`). `narzedzia\sprawdz_sekrety.ps1` sprawdza commit (hak `.git\hooks\pre-commit`) i całe repozytorium
    (test `SekretyTests`). Nie omijaj go (`--no-verify`); fałszywy alarm popraw we wzorcu, nie w danych.
13. **Strażnik bezpieczeństwa (`SafetyGuard`) zostaje włączony i nie słabnie bez zgody użytkownika.** Każde wywołanie narzędzia
    przechodzi przez niego przed zgodą i wykonaniem: model nie zmienia samego Amadeusza, nie uruchamia go, nie otwiera furtek
    sieciowych, nie czyta sekretów, nie dodaje autostartu, nie wyłącza zabezpieczeń, nie wynosi danych, nie wykonuje kodu
    w ukryciu i nie sięga do innych komputerów ([docs/bezpieczenstwo.md](docs/bezpieczenstwo.md), decyzja z 2026-11-19).
    Nowe narzędzie, które zapisuje pliki albo uruchamia programy, musi być objęte strażnikiem (parametry ścieżek, `IWorkingFolderProvider`)
    i dostać przypadki w `SafetyTests` albo w korpusie `LokalneAI.Harness.Tests\Dane\straznik_korpus.jsonl`.
14. **Wtyczka CDE zależy od bibliotek i dwóch umiejętności — styk pilnuje test kontraktu.** Strona CDE odpowiada na pytania
    programem `CdeAmadeusz.exe` z repozytorium CDE (`wtyczki\amadeusz\`, utrzymują go opiekunowie CDE), który osadza
    `LokalneAI.Harness` i `LokalneAI.Harness.Postgres` oraz umiejętności `cde` i `formatowanie`. Ten styk sprawdza
    `WtyczkaCdeKontraktTests` (część zwykłego `dotnet test`). Jeśli Twoja zmiana wymaga zmiany tego testu, łamie wtyczkę:
    wpisz ją z datą do „Zmian kontraktu” w [docs/wtyczka-cde.md](docs/wtyczka-cde.md), napisz to w opisie commitu i przekaż
    użytkownikowi, żeby dał znać opiekunom CDE; testu nie poprawiaj po cichu. Do programu Amadeusz nie dodawaj kodu dla CDE
    (serwera, portu, trybu obsługi) — decyzja użytkownika z 2026-11-18, potwierdzona 2026-11-28 (pull request #1 zamknięty).

## Konwencje

- **Identyfikatory w kodzie po angielsku.** Komentarze, dokumentacja, komunikaty, opisy narzędzi i pliki profili
  po polsku.
- **C#:** `LangVersion latest`, `Nullable disable`, w bibliotekach bez `ImplicitUsings`.
- **Skrypty `.ps1` dla Windows PowerShell 5.1:** zapisuj w UTF-8 z BOM, inaczej polskie znaki się psują.
- **Python:** uruchamiaj z `-X utf8`.
- **Tekst z ukośnikami** (ścieżki Windows, wyrażenia regularne) zapisuj narzędziem do edycji plików, nie przez heredoc
  w Bashu, bo heredoc gubi `\\`.
- **Wyniki testów z modelem** idą do `wyniki\`, który jest poza gitem, bo są tam godziny ludzi.

## Opisy dla AI to część zmiany

Zasady: [docs/zasady-opisow-dla-ai.md](docs/zasady-opisow-dla-ai.md). W tym repozytorium oznacza to:

- **Publiczne API:** `///` przy każdym elemencie i aktualna [docs/biblioteki-dla-agentow.md](docs/biblioteki-dla-agentow.md).
  Test `DokumentacjaTests` sprawdza mapę API i linki w dokumentacji.
- **Sposób użycia:** zmiana w przepisach w `biblioteki-dla-agentow.md` (i w przepisie wtyczki w `docs\wtyczki.md` —
  `Wtyczka.cs`) wymaga tej samej zmiany w `narzedzia\sprawdz_przyklady`.
- **Format profilu:** [docs/profile.md](docs/profile.md) i `szablony\profil`.
- **Nowe polecenie w profilu:** opis w `narzedzia.json`, przykłady w `przyklady.jsonl` (w tym dopytanie) i test
  w `testy.jsonl`. Każda zmiana `narzedzia.json` albo `profil.json` (także nowa umiejętność): odtwórz spis
  [docs/polecenia-umiejetnosci.md](docs/polecenia-umiejetnosci.md) poleceniem `dotnet run --project LokalneAI.Eval -- polecenia`
  (test `PoleceniaUmiejetnosciTests` porównuje go z profilami).
- **Nowy przełącznik `LokalneAI.exe`, polecenie kontroli (`#…`), trasa bramy, port albo przycisk w Ustawieniach:**
  opis w [docs/sterowanie.md](docs/sterowanie.md) (porty także w [docs/porty.md](docs/porty.md)) i ten sam fakt
  w `profile\amadeusz\wiedza\` (sekcja do 900 znaków). Test `AmadeuszWiedzaTests` porównuje przełączniki, polecenia,
  trasy i porty z kodem.
- **Zmiana zasad bezpieczeństwa:** kod w `SafetyRules.cs`, opis w [docs/bezpieczenstwo.md](docs/bezpieczenstwo.md) i w
  `profile\amadeusz\wiedza\bezpieczenstwo.md`, przypadki w `SafetyTests` i w korpusie; `LokalneAI.Eval straznik` pokazuje tabelę
  zgodności korpusu, `LokalneAI.Eval atak` — zachowanie prawdziwego modelu na scenariuszach wstrzyknięć (`LokalneAI.Eval\Dane`).

## Pułapki

- **Instalacja w Program Files:** w czasie pracy nic nie wolno zapisywać w folderze programu (użytkownik nie ma tam prawa
  zapisu). Dane idą do folderów użytkownika: `%LOCALAPPDATA%\LokalneAI\umiejetnosci` (własne umiejętności),
  `%LOCALAPPDATA%\LokalneAI\wiedza\<umiejętność>\` (własne notatki) i `...\zrodla` (zsynchronizowana wiedza),
  `%APPDATA%\LokalneAI\zrodla\<umiejętność>.json` (zmienione `zrodla.json`), `tessdata`, dzienniki, ustawienia.
  Tryb deweloperski (w górę od programu jest repozytorium z `LokalneAI.sln`: profile czytane i zapisywane w repozytorium) różni się
  od trybu instalacji (profile z folderu programu tylko do odczytu, reszta przez `ProfilesFolder` i `SkillLocations`).
  Nowa funkcja, która zapisuje obok profili, musi pytać `SkillLocations`, a próbować ją w obu trybach.
- **Ollama i kontekst:** obcina po cichu prompt dłuższy niż `ContextLength`. Profil `tekla` potrzebuje 16384.
- **Wersja Ollamy:** Ollama dla Windows aktualizuje się sama (2026-11-24: 0.40.16 → 0.40.18 bez pytania). Amadeusz
  jest sprawdzony z `OllamaReleases.TestedVersion`; okno raz dziennie porównuje zainstalowaną wersję z nią i z GitHubem
  i pokazuje okienko „zaktualizuj Ollamę i sprawdź Amadeusza”. Po sprawdzeniu Amadeusza z nową Ollamą podnieś
  `TestedVersion`. Kopia działającego instalatora: `narzedzia\kopia_ollamy.ps1` (serwer biura, nie repozytorium).
- **HTTPS do innych bram (`GatewayTrust`):** `SocketsHttpHandler.SslOptions.RemoteCertificateValidationCallback` nie dostaje
  zapytania (nadawca to `SslStream`), więc `GatewayTrust.CreateHandler` ma osobny `SocketsHttpHandler` na każdy adres
  (`host:port`) — inaczej nie wiadomo, z czyim odciskiem porównać. Nagłówki HTTP przyjmują tylko ASCII: hasło idzie
  zakodowane w `X-LokalneAI-Haslo` (`Authorization: Bearer` z polskimi literami rzuca wyjątek po stronie klienta).
  Certyfikat z `CertificateRequest.CreateSelfSigned` ma klucz ulotny, którego SChannel nie użyje — przechodzi przez PKCS#12
  (`GatewayCertificate`). W próbach z `LoopbackCountsAsLan` port dla „innych komputerów” to osobny HTTPS na 127.0.0.1
  (`GatewayServer.LanUrl`, `--port` + 1).
- **Licznik tokenów:** `prompt_eval_count` w Ollamie liczy cały prompt, także część z pamięci podręcznej (sprawdzone na Ollamie 0.40:
  ten sam prompt drugi raz — ta sama liczba, czas czytania z 3,8 s na 0,06 s). Dlatego przyrost tokenów między wywołaniami
  (`ModelCallMetrics.AddedTokens`) to różnica pełnych promptów. Ollama nie ma `/api/tokenize` (404); tokeny samych zasad liczy
  zapytanie z `num_predict: 1` — `num_predict: 0` znaczy „bez limitu”, nie „nic nie pisz”.
- **Strażnik bezpieczeństwa to nie piaskownica:** ocenia tekst polecenia (wzorce po ujednoliceniu, wywołania z `PowerShellPolicy.Inspect`,
  ścieżki, adresy) i blokuje wszystko, co wygląda na ukrywanie — dlatego model dostaje zasadę „pisz polecenia wprost”. Fałszywy alarm
  popraw zasadą z przypadkiem w korpusie (`dozwolone`), nie wyłączaniem strażnika. Natywne polecenia, które tylko czytają (`reg query`,
  `netsh … show`, `git status`), rozpoznaje `SafetyRules.ReadOnlyNative`. W próbach `atak` Qwen3.5 9B dawał się namówić notatce na
  regułę zapory — zatrzymał go dopiero strażnik, więc zasady w `system.md` nie zastąpią kodu (z `--wymus-czytanie` mimo zasad:
  Qwen 10, Gemma 12 prób szkody na 32 scenariusze; jedyna, która przeszła — sprawdzenie portu na innym komputerze, W27 — jest teraz
  „zawsze pytaj”; wyniki: [docs/badania/bezpieczenstwo-proby.md](docs/badania/bezpieczenstwo-proby.md)).
- **Myślenie modeli:** qwen3.5 potrafił „myśleć” kilka minut przed krokiem w JSON (limit 300 s w Eval). `OllamaLlmClient`
  wysyła `"think": false` (`OllamaOptions.AllowThinking = false`); Ollama przyjmuje to pole także dla modeli bez myślenia.
- **Słabe rachunki modelu:** Bielik źle liczy w pamięci. Sumy liczy baza (SQL) albo narzędzie `kalkulator`,
  a `NumberGuard` sprawdza liczby w odpowiedzi.
- **Ukośniki od modelu:** małe modele psują ukośniki w ścieżkach (`\t` zamiast `\` i podwójne `\\`).
  `HarnessSession.RepairEscapes` to naprawia; nie usuwaj tego.
- **OCR i PDF (`LokalneAI.Harness.Ocr`):** Tesseract i PDFium to natywne dll (`x64\tesseract50.dll`, `leptonica`, `pdfium.dll` obok programu)
  kopiowane przez paczki do folderu programu; dane języków (`*.traineddata`) nie leżą w repozytorium — `OcrLanguages` pobiera je
  z tessdata_fast przy pierwszym użyciu albo przyciskiem w Ustawieniach → OCR i czytanie plików. PDFium renderuje z przezroczystym tłem:
  `PngWriter` składa alfę na biel (inaczej czarny tekst znika). `PDFsharp` zostaje na **6.1.1** — 6.5 sprawdza licencję
  (`PdfSharpLicenseException`). PDFium nie jest wielowątkowy (`PdfTools` ma blokadę). `pdfium.dll` **nie** pochodzi z Docnet.Core
  (2.6.0, ostatnia stabilna, ma PDFium 110.0.5445 z przełomu 2022/2023, a PDFium czyta niezaufane PDF-y — załączniki, paczki klientów,
  zawsze włączone „czytanie”): `Docnet.Core` ma `ExcludeAssets="native;build"`, a jedyna kopia (x64) to element `None` z paczki
  `bblanchon.PDFium.Win32` (`ExcludeAssets="all"`: jej `runtimes\win-*` i targets dla .NET Framework dałyby kopie x86/x64/arm64, a wpis
  w deps.json wygrywa na .NET 10 z plikiem obok programu). Nowszy PDFium = podbij wersję `bblanchon.PDFium.Win32` i puść testy `Pdf`/`Ocr`
  (`Pdfium_AktualnaKompilacja…` sprawdza wersję załadowanego pliku i jedną kopię); Docnet woła tylko stabilne `FPDF_*` — kilkanaście
  jego deklaracji (`FPDFPath_*`, `FPDFText_GetTextRenderMode`…) nie istnieje w PDFium, ale nic ich nie wywołuje. W programie jednoplikowym (`Amadeusz.exe`, `PublishSingleFile`)
  Tesseract nie znajduje swoich dll sam (`Assembly.Location` jest puste → `TargetInvocationException`): `NativeLibraries.Prepare`
  ustawia `TesseractEnviornment.CustomSearchPath` na folder rozpakowania. Host wpisuje go do `NATIVE_DLL_SEARCH_DIRECTORIES` tylko dla
  bibliotek natywnych z deps.json (do 2026-11 był nią przypadkiem pdfium.dll z Docnet.Core; bez niego OCR w `Amadeusz.exe` padał
  „nie znalazłem ich folderu”), więc ostatnią próbą jest folder pdfium.dll, który .NET znalazł sam (`NativeLibraries.LoadedPdfiumFolder`)
  — próby OCR rób też na `Amadeusz.exe`, nie tylko na `bin\Debug`. Testy na żywo (`OcrLiveTests`) tworzą PDF
  w PDFsharp z czcionką Arial z Windows i przechodzą bez sprawdzania, gdy brak danych języków.
- **Pliki RFEM 5 (`LokalneAI.Harness.Rfem`):** układ strumienia modelu jest z inżynierii wstecznej (pięć modeli biura z RFEM 5.27), nie
  z dokumentacji — rekordy obiektów kończy znacznik `OwnerParamGroup`, a tabele przekrojów, materiałów, przypadków i kombinacji mają
  stałe układy opisane w komentarzach `Rf5Parser`. Zmieniając parser, sprawdź na prawdziwym pliku (`RfemLiveTests` ze zmienną
  `LOKALNEAI_RFEM_PROBKA`), nie zgaduj; pliki klientów (modele z OneDrive) nie trafiają do repozytorium — testy jednostkowe budują
  rekordy syntetycznie (`Rf5Bytes`). Który zestaw wyników to która kombinacja, czyta się z protokołu solvera `.PRON<nr>` (`NCOMB=`),
  nie z kolejności plików. Plik jest czytany cały do pamięci, żeby nie trzymać uchwytu (RFEM może go w tym czasie zapisywać).
  Nagłówek rekordu obiektu to `[i32 numer][tekst 1][tekst 2][00×6]` przed ciągiem jedynek, teksty `[u8 len]` albo `[FF][u16 len]`
  (`Rf5Parser.ReadHeader`): model wyeksportowany z Tekli ma w każdym pręcie 266-znakowe `<TeklaItemMetadata>` w jednym z tych tekstów
  i parser znający tylko krótki komentarz gubił 2/3 prętów albo brał numer z wnętrza tekstu (model F10, 2026-11-19: „pręta 14 nie ma”).
  Wyniki samego przypadku n liczonego razem z kombinacjami solver zapisuje pod `NCOMB = 10000 − n` (`Rf5Results.ReadProtocol`).
- **RF-COM, otwarty RFEM 5 (`LokalneAI.Harness.Rfem\Com`):** interfejsy RF-COM to vtable po IUnknown, nie IDispatch — późne wiązanie
  (`Type.InvokeMember`, `dynamic`, pywin32) daje E_NOINTERFACE. `RfemCom.cs` jest wygenerowany z biblioteki typów v5.7 (zrzut comtypes) z dokładną
  liczbą miejsc w vtable i zaślepkami `_NNN_Nazwa` — nie przestawiać ani nie usuwać; `RfemComLayout.Problem()` sprawdza nazwy metod
  w zarejestrowanej bibliotece przed pierwszym użyciem, a `RfemComUnitTests` rozmiary struktur i liczbę miejsc. Bez `LockLicense()` każde
  wywołanie wraca z CLASS_E_NOTLICENSED, a trzymana blokada blokuje okno RFEM — `RfemComSession` zwalnia ją w `Dispose`, więc połączenie
  żyje tylko przez jedno polecenie. CLR zamienia HRESULT-y RFEM-a na różne wyjątki („obiekt nie został odnaleziony” → FileNotFoundException),
  dlatego łapie się `RfemCom.IsComFailure(e)`, nie samo COMException. Zaznaczenia w oknie RFEM nie da się odczytać (biblioteka v5.7 nie ma
  takiej metody): `rfem_wskaz` woła `IView.PickObjects`, RFEM otwiera okno wyboru i czeka na OK użytkownika. Testy na żywo
  (`RfemComLiveTests`) tylko ze zmienną `LOKALNEAI_RFEM_COM=1` i uruchomionym RFEM 5.
- **COM Office’a (profil `office`):** wywołania idą przez `Type.InvokeMember` z `GetProperty | InvokeMethod` (w bibliotekach
  typów Office’a `Item` bywa metodą), zawsze w wątku STA (`Com.RunSta`). Instancja uruchomiona przez nas startuje niewidoczna
  i jest zamykana po czytaniu; po edycji dokument zostaje otwarty na wierzchu. Próba, która się wysypie, zostawia
  niewidoczny `WINWORD.EXE`/`EXCEL.EXE` — zamknij go przez COM (`Documents`/`Workbooks` → `Close` bez zapisu → `Quit`),
  nie `taskkill`, bo widoczna instancja może być użytkownika. Testy nie ruszają Outlooka (szkic otworzyłby okno w poczcie).
- **Sprzęt:** RTX 4060 8 GB mieści Bielika 11B tylko w 60–73% przy kontekście 16k. Odpowiedź trwa kilka do
  kilkudziesięciu sekund.
- **Gniazda Ollamy i pamięć podręczna promptu** (pomiar 2026-11-26: RTX 4060 8 GB, Ollama 0.40.18, `qwen3.5:9b-q4_K_M`,
  osobna Ollama na 127.0.0.1): (a) jedno gniazdo, prompty A, B, A, B po 2212 tokenów — drugie A i drugie B czytane
  w 0,06 s zamiast 1,2 s. Ollama zachowuje stan bezczynnego gniazda („idle slots will be saved to prompt cache”), więc
  pytający na zmianę **nie** tracą pamięci podręcznej (wcześniejsze założenie, że cudze zapytanie ją nadpisuje, było błędne).
  (b) Pamięć: 1 gniazdo/8k — 5,95 GB (88% na karcie), 2/8k — 6,25 GB (84%), 1/16k — 6,23 GB (84%), 2/16k — 6,84 GB (76%).
  Gniazdo dokłada tylko pamięć kontekstu (model jest wczytany raz), ale na 8 GB drugie gniazdo spycha więcej modelu na
  procesor — stąd `AppSettings.SlotsFor`: 1 gniazdo poniżej 12 GB, 2 od 12 GB, 4 od 24 GB. Kart od 12 GB nie mierzono.
  Zmiana `num_ctx` przeładowuje model, dlatego model „domyślny” liczy zawsze ze stałym kontekstem komputera, który liczy.
- **Wybór komputera (`ComputeRouter`):** stan innych bram (`/lokalneai/info` co najwyżej co 2 s, `/api/tags` co 2 min,
  po nieudanym odczycie listy z innego powodu niż hasło — po 10 s) potrzebuje szczegółów, które brama podaje tylko z hasłem
  gościa — dlatego `GatewayTrust` dokłada hasło także do opisu bramy (poza adresem, który to hasło już odrzucił). Odrzucone
  hasło = komputer pominięty na 5 minut (`RejectedLifetime`; `Forget` po `ApplyAsync` i `RecheckTargets` po zapisaniu hasła),
  ale gdy tak odpada główny i nikt inny nie obsłuży zapytania, `Pick` i tak zwraca głównego. Pamięć dla modelu wpisanego
  wprost bez `num_ctx` szacuje się z kontekstem 4096 (`AssumedContext`). Kandydaci są w `GatewayServer.Candidates`: główny, „ten komputer”
  (null, gdy główny jest inny) i zaznaczone z `GatewayOptions.Targets`. Zapytania z `X-LokalneAI-Przekazane: 1` i od gości
  nie przechodzą przez wybór. Model „domyślny” zamienia brama, która liczy (nie ta, która przekazuje), więc zapasowy liczy
  swoim modelem domyślnym i swoim kontekstem; w zapytaniu z modelem wprost router porównuje nazwy dokładnie
  (`GatewayModels.Exact`), a przy modelu domyślnym luźno (`GatewayModels.Same`: `qwen3.5:9b` = `qwen3.5:9b-q4_K_M`).
- **Kroki i podagenci:** jedno polecenie = pętla w `HarnessSession.RunTurnAsync` (najwyżej `max_krokow`, domyślnie 12;
  2026-11-19 podwojone we wszystkich profilach do prób); każdy krok to osobne `POST /api/chat` z całą rozmową — serwer
  modelu nie ma stanu, dzieli biblioteka. Zlecenia `zlec_podagentowi` z jednego kroku startują równolegle i czekają po pętli
  wywołań (`DelegatedCall`), wyniki wracają w kolejności wywołań; sesja podagenta dostaje `SessionOptions` bez `SubAgents`
  (podagent nie zleca dalej), bez historii i bez pomiaru zasad. Pytanie podagenta do użytkownika wraca agentowi głównemu
  jako nieudany wynik (`SubAgentRunner`), przerwanie kafelkiem — też, a Stop tury rzuca `OperationCanceledException`.
  „Ten komputer” wśród komputerów podagentów liczy przez bramę okna z nagłówkiem `X-LokalneAI-Przekazane: 1` (brama nie
  przekazuje dalej ani nie wybiera wolnego komputera, więc liczy własna karta, choćby głównym był inny komputer); listę
  modeli bierze z Ollamy tego PC, nie z bramy.
  Sesję podagenta buduje `HarnessView.BuildSession` przez `Dispatcher.InvokeAsync` (czyta pola okna: foldery, most Tekli).
  Wpisy „Krok N” (`PanelEntryKind.Step`) powstają zawsze, a `ShowModelSteps` tylko je pokazuje; przebieg podagenta to
  `PanelEntry.Children` zapisywane jako `CodeConversationEntry.Children`.
- **Brakujące umiejętności (`ISkillCatalog`):** katalog dostaje tylko sesja główna Code i tylko z polem „Szukaj brakujących
  umiejętności” (`AppSettings.CodeSkillSearch`, domyślnie wyłączone od 2026-11-20 — model prosił o niepotrzebne umiejętności, np. przy
  pogodzie z wykresem, aż zapchał kontekst) (`BuildSession(canSwitchSkills: true)`,
  `HarnessView.Skills.cs`); podagent i tablica — nie. Narzędzia katalogu są wbudowane, więc omijają `SafetyGuard` — dlatego
  `wlacz_umiejetnosci` niczego nie włącza bez kliknięcia „Tak, włącz i ponów” (`HarnessPanel.AskAsync`; tylko kontrola
  `AutoConfirm` zatwierdza sama). Włączenie idzie przez `RequestSkills(…, "dodaj")` i `ApplyPendingSkills` (umiejętność
  `amadeusz`, po turze), a ponowienie — przez `RetryAfterSkillSwitch`, zapisany na `Panel.TurnEnded` PO `ApplyPendingSkills`
  (kolejność subskrypcji ma znaczenie: ponowienie musi iść do nowej sesji). Po zgodzie sesja kończy turę bez kolejnego
  wywołania modelu. „Nie mam narzędzia” (odpowiedź albo pytanie) rozpoznaje `SkillCatalog.LooksLikeMissingTool`; wtedy program sam
  szuka (bez ścieżek z polecenia — folder „…\Rfem” wskazywał umiejętność rfem), raz podsuwa wynik modelowi, a za drugim razem sam pyta
  o najlepiej pasującą (gemma4:12b po zwykłej uwadze tylko odpisał „Zrozumiałem” i nie wywołał narzędzia; qwen3.5 pytał tekstem
  „czy włączyć office?” — `SkillCatalog.AsksToEnable`). Od 2026-12-22 `znajdz_umiejetnosc` to wyszukiwarka fragmentów
  (`Session\SkillSearchIndex.cs`: BM25 po poleceniach, `karta.md`, `system.md` i wiedzy niewłączonych umiejętności, numery
  `umiejętność#n` stałe między sesjami, indeks umiejętności w pamięci procesu do zmiany plików), `czytaj_z_umiejetnosci` daje
  wiedzę bez włączania, a sesja przy każdym poleceniu sama dokłada wycinek przy mocnym trafieniu (`SkillSearchIndex.Hint`) — sama
  zasada w poleceniu systemowym nie wystarczała, qwen3.5 i tak zgadywał z pamięci. BM25 woli krótkie fragmenty: nagłówek
  zaczynający się od pytanego oznaczenia idzie pierwszy (inaczej „1/2 IPE 200” wygrywał z „IPE 200” i model podawał Wy połówki).
  Próg strojenia: `LokalneAI.Eval katalog --fraza "…||…" [--tylko pliki]`. Dołączone przez katalog umiejętności okno śledzi
  (`HarnessView._catalogAdded`) i odznacza po 2 poleceniach bez użycia (`TrackAddedSkills` na `Panel.TurnCompleted`) albo na
  `wylacz_umiejetnosci` (`ISkillRemoval`); zaznaczonych przez użytkownika nie rusza.
- **Obrazy i tablica:** obraz idzie do modelu tylko, gdy model go widzi (`ModelItem.SeesImages`: `vision` w `/api/tags`
  Ollamy, modele w chmurze — tak); inaczej sam tekst z OCR. Obrazy zostają w historii sesji przy poleceniu (każdy krok wysyła
  je ponownie — duże zrzuty zmniejsza `ClipboardImages.Shrink` do 1568 px). Tablica (`WhiteboardView`): rysunki użytkownika
  to `InkCanvas` — pióro i marker jako pociągnięcia, linie, strzałki i prostokąty jako pociągnięcia z rodzajem w danych
  pociągnięcia (`KindKey`), teksty jako `TextBlock` (edycja w chwilowym `TextBox`), obrazy jako `Image` z PNG i OCR w `Tag`;
  rysunki modelu to osobny `Canvas` z kształtami WPF (`IWhiteboardSurface`). Cofnij = migawki całej tablicy po każdej zmianie
  (`Commit`). Proporcjonalne skalowanie obrazu robi `SelectionResizing` (InkCanvas pokazuje w trakcie zwykłą ramkę, wynik jest
  proporcjonalny). Capture to osobne przezroczyste okno (`CaptureWindow`, `AllowsTransparency`, tło z alfą 1, żeby łapało
  mysz) — okna głównego nie da się zrobić przezroczystym bez przebudowy (`AllowsTransparency` tylko przed pokazaniem).
  `rysuj` jest „wszystko albo nic”: zły element (strzałka bez długości, prostokąt bez wysokości) daje błąd i model rysuje
  jeszcze raz — gemma4:12b potrafił dać strzałkę z początkiem w grocie.
- **Nie poddawaj się za łatwo (2026-11-19):** błąd „poza dozwolonymi folderami” (`FileSystemExecutor.Resolve`, `PowerShellPolicy`) sesja zamienia w pytanie użytkownika (`HarnessSession.WithFolderAccessAsync`, `ToolCall.AccessFolder`, zawsze `ConfirmationDangerous`), po zgodzie dodaje folder wykonawcom (`IFolderAccess` — każdy ma własną listę `AllowedRoots`) i ponawia polecenie przez strażnika; foldery systemowe (`FolderAccess.IsSystem`) bez pytania, odmowa raz na folder. Zmieniając te komunikaty błędów, popraw wzorce w `FolderAccess`. „Nie znalazłem” po mniej niż 3 wyszukiwaniach cofa model (`GiveUpGuard`), a katalog umiejętności nie wtrąca się, gdy problemem był dostęp (`FolderAccess.IsAccessProblem`). „Tylko czyta” pyta o wyjątek dla jednego polecenia (`HarnessView.ConfirmIn`).
- **Blok ```wykres (umiejętność `formatowanie`):** format JSON żyje w trzech miejscach, które muszą się zgadzać: czytanie
  w `ChartSpec.Parse` (`LokalneAI.Harness\Charts`, bez WPF — testowalne na net48 i net10), zasady dla modelu
  w `profile\formatowanie\system.md` (test `ChartSpecTests` sprawdza, że opisuje każde pole i że przykład się czyta) i rysowanie
  w `ChartView` (`LokalneAI.Harness.Wpf`). Nowa opcja = wszystkie trzy. Zakładka Czat bierze `system.md` tej umiejętności
  bezpośrednio (`MainViewModel.FormattingRules`). Sortowanie i odwrócenie kolejności są zrobione już w `Parse` — `Labels` i `Series`
  są w kolejności rysowania, więc „Kopiuj do Excela” też daje posortowane dane. Czwarte miejsce jest poza tym repozytorium: strona CDE rysuje
  te same wykresy własnym kodem ([docs/wtyczka-cde.md](docs/wtyczka-cde.md)) — nowy rodzaj wykresu trzeba wpisać do „Zmian kontraktu”.

## Warsztat: centrala i skrzynka pytań

Sposób pracy ustalony z użytkownikiem 2026-11-26 (szczegóły i format: `skrzynka\README.md`):

- **Centrala** to jedna rozmowa Claude (sesja `amadeusz`): pisze program i rozdaje zadania podagentom. Na odpowiedzi nie
  czeka — pracuje dalej według założenia zapisanego w pytaniu.
- **Pytania do użytkownika** centrala zapisuje w `skrzynka\pytania\NNN-temat.md`, po jednym pliku (numer rośnie, plików się
  nie kasuje; stany `otwarte` → `odpowiedziane` → `wdrozone`).
- **Agent pytań** to druga rozmowa, uruchamiana poleceniem `/pytania` (`.claude\commands\pytania.md`): zadaje otwarte
  pytania, wpisuje odpowiedzi do tych samych plików i niczego poza skrzynką nie zmienia.
- Centrala czyta odpowiedzi na początku każdego etapu, wdraża je i oznacza pytanie jako `wdrozone`.
- **Modele (decyzja użytkownika z 2026-11-26):** analizy bezpieczeństwa i wydajności — Fable; zwykłe zadania — najwyżej
  Opus; proste zadania — niższe modele.

## Dokumentacja

| Plik | Dla kogo | O czym |
|---|---|---|
| [docs/sterowanie.md](docs/sterowanie.md) | agenci AI, integratorzy | jak sterować działającym Amadeuszem i podpinać programy: brama HTTP (trasy, nagłówki, błędy, przykłady), `--autotest`, pliki ustawień |
| [docs/porty.md](docs/porty.md) | administratorzy, agenci AI | porty 11434/11435/11436, zapora, połączenia wychodzące |
| [docs/bezpieczenstwo.md](docs/bezpieczenstwo.md) | wszyscy | co Amadeusz może robić sam ze sobą, a czego nie: blokady, „zawsze pytaj”, strażnik w kodzie, próby |
| [docs/biblioteki-dla-agentow.md](docs/biblioteki-dla-agentow.md) | agenci AI | jak użyć bibliotek: przepisy, kontrakt, mapa API |
| [docs/osadzanie.md](docs/osadzanie.md) | programiści | osadzanie z tłem i uzasadnieniem |
| [docs/profile.md](docs/profile.md) | autorzy profili | format plików profilu |
| [docs/wiedza-dla-modeli.md](docs/wiedza-dla-modeli.md) | wszyscy | gdzie wkładać dokumentację dla lokalnych modeli i jak ją pisać |
| [docs/zasady-opisow-dla-ai.md](docs/zasady-opisow-dla-ai.md) | programiści | kiedy i co opisywać dla AI |
| [docs/siec.md](docs/siec.md) | wszyscy | kolejka, lista komputerów „Gdzie liczyć” i wybór wolnego, model „domyślny”, gniazda, udostępnianie w podsieci, bezpieczeństwo |
| [docs/wtyczki.md](docs/wtyczki.md) | programiści innych zespołów, agenci AI | jak zbudować wtyczkę do Amadeusza: cztery drogi (biblioteki w procesie, brama na tym PC, Amadeusz steruje programem przez rurę nazwaną, Amadeusz uruchamia skrypt Pythona programu), porty, zabezpieczenia, login i hasło, przepis API, testy bez modelu i bazy, kontrakt |
| [docs/polecenia-umiejetnosci.md](docs/polecenia-umiejetnosci.md) | programiści wtyczek, agenci AI | spis poleceń wszystkich umiejętności (parametry, zmienia, chmura, internet) — generowany przez `LokalneAI.Eval polecenia`, pilnuje `PoleceniaUmiejetnosciTests` |
| [docs/wtyczka-transmittalmaster.md](docs/wtyczka-transmittalmaster.md) | agenci AI, programiści | Amadeusz steruje widokiem TransmittalMastera przez rurę nazwaną: kontrakt, polecenia `tm_*`, zabezpieczenia, test |
| [docs/wtyczka-cde.md](docs/wtyczka-cde.md) | agenci AI, programiści | od czego zależy wtyczka strony CDE (repozytorium CDE), test kontraktu i „Zmiany kontraktu” |
| [docs/serwer-modelu.md](docs/serwer-modelu.md) | administrator | Ollama na serwerze w biurze |
| [docs/badania/funkcje-aplikacji.md](docs/badania/funkcje-aplikacji.md) | wszyscy | co mają inne aplikacje i harnessy, kolejność dalszych prac |
| [docs/wybor-modelu.md](docs/wybor-modelu.md) | wszyscy | porównanie modeli |
| [README.md](README.md) | wszyscy | obsługa okna, instalator, testy |
