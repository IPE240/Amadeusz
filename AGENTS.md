# AGENTS.md: Amadeusz (LokalneAI)

Instrukcja dla agentów AI (Claude Fable, Claude Opus, Cursor i inni), którzy pracują w tym repozytorium.
Claude Code czyta ją przez `CLAUDE.md`.

## Co to jest

Pół-harness dla lokalnych modeli językowych (Bielik w Ollamie) i okno testowe. Biblioteka jest osadzana w programach
biura ODS: użytkownik pisze po polsku, model wybiera polecenie z profilu, biblioteka je sprawdza, a program-gospodarz
wykonuje. Nic nie wychodzi do internetu. Nazwa repozytorium to Amadeusz, a projekty w kodzie nazywają się `LokalneAI.*`.

**Jeśli osadzasz bibliotekę w programie albo ją zmieniasz, najpierw przeczytaj
[docs/biblioteki-dla-agentow.md](docs/biblioteki-dla-agentow.md).**

## Mapa

| Ścieżka | Co to jest |
|---|---|
| `LokalneAI.Harness` | rdzeń (.NET Standard 2.0): sesja, profile, wykonawcy, strażnicy, klienci modelu |
| `LokalneAI.Harness.Wpf` | panel rozmowy `HarnessPanel` (net48 i net10.0-windows) |
| `LokalneAI.Harness.Postgres` | SQL tylko do odczytu dla profilu `cde` (Npgsql 8) |
| `LokalneAI.Harness.Office` | Word, Excel, Outlook i PowerPoint dla profilu `office` przez COM zainstalowanego Microsoft 365 (późne wiązanie, bez paczek Interop; `OfficeExecutor`, `OfficeOptions`) |
| `LokalneAI.Harness.Ocr` | OCR skryptem (Tesseract 5, dane tessdata_fast pobierane do `%LOCALAPPDATA%\LokalneAI\tessdata`) i PDF (PDFium przez Docnet.Core: tekst i render stron; PDFsharp 6.1 MIT: scalanie, wycinanie, obrót) dla umiejętności `ocr` i poleceń `pdf_*` w `office`; `OcrExecutor`, `OcrEngine`, `OcrOptions`, `PdfTools`, `OcrLanguages` |
| `LokalneAI.Harness.Rfem` | czytnik plików RFEM 5 (.rf5) bez programu Dlubal dla umiejętności `rfem`: kontener ZIP/OLE (`Rf5Archive`, własny `CompoundFile`), tabele modelu z inżynierii wstecznej (`Rf5Parser`: węzły, linie, pręty, przekroje, materiały, PO/KO/KW), siatka (`Rf5Mesh`), siły w prętach z plików solvera (`Rf5Results`), `RfemExecutor` |
| `LokalneAI.Harness.Tests` | testy xUnit, uruchamiane na net10.0 i net48 |
| `LokalneAI.App` | okno `LokalneAI.exe`: zakładki Czat, Code (asystent z uprawnieniami) i Ustawienia (gdzie liczyć, modele w chmurze, udostępnianie, obsługa CDE, kolejka); lista modeli z ulubionymi; wygląd jak TransmittalMaster (`Theme.xaml`: te same klucze kolorów i stylów, własny pasek tytułu z kartami) |
| `LokalneAI.Gateway` | brama okna (Kestrel, net10.0): kolejka zapytań, liczenie na innym komputerze, udostępnianie w podsieci ([docs/siec.md](docs/siec.md)); wejście „obsługa CDE” (`CdeServer`: pytania strony CDE do profilu `cde`, tylko `127.0.0.1`, [docs/obsluga-cde.md](docs/obsluga-cde.md)) |
| `LokalneAI.Core`, `LokalneAI.Core.Tests` | klient Ollamy okna i testy (także bramy: `GatewayTests`) |
| `LokalneAI.Eval` | testy profili z prawdziwym modelem, rozmiar promptu, aktualizacja i przeszukiwanie wiedzy |
| `LokalneAI.Przyklad.WinForms` | najprostsze osadzenie (WinForms, .NET Framework 4.8) |
| `profile\<nazwa>` | profile asystenta: `tekla`, `cde`, `pliki`, `komputer`, `mkk` (sama wiedza: programy Marka Kowolika i Robot, RFEM, IDEA, IFC z repozytorium MKK), `office` (dokumenty Word, Excel, Outlook, PowerPoint i PDF), `tlumaczenie` (sama wiedza: tłumaczenie tekstów biura na angielski ze słownikiem konstrukcyjnym), `ocr` (tekst ze skanów, zdjęć i PDF-ów bez warstwy tekstowej), `rfem` (modele RFEM 5 z pliku .rf5: pręty, przekroje, długości, kombinacje, siły — bez Dlubala), `tablice` (sama wiedza: tablice Żyburtowicza, połączenia DAST, SZS C5 — dane z OCR w `wiedza\dane\*.json`, `.md` generowane) ([docs/profile.md](docs/profile.md)) |
| `szablony\` | szablon profilu i plików dla repozytoriów programów biura |
| `narzedzia\` | budowanie instalatora, porównanie modeli, `sprawdz_przyklady` (kompilacja przykładów z dokumentacji) |
| `instalator\` | skrypty instalacji u użytkownika |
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
   Pobieranie, usuwanie i tworzenie modeli zostają zablokowane. Ollama słucha tylko na `127.0.0.1`. Zapytania spoza
   podsieci i z przeglądarek (nagłówek `Origin`) są odrzucane.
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
13. **Wejście CDE (`CdeServer`) słucha tylko na `127.0.0.1` i nie jest trasą bramy.** Hasło do bazy przychodzi w nim
    w treści szyfrowanej kluczem parowania (kontrakt wersja 2, `CdePairing`); nie wracaj do jawnego trybu wersji 1, nigdy
    nie wiąż wejścia z innym adresem i nie dodawaj jego ścieżek do `GatewayServer.Routes`. Z bazą łącz się przez
    źródło połączeń na jedno pytanie (`PostgresReadOnlyExecutor.CreateDataSource`), nie `new NpgsqlConnection(tekst)`.
    Hasła, treści pytań, SQL, wyników ani identyfikatora osoby nie zapisuj ani nie wypisuj (zdarzenia, dziennik,
    komunikaty wyjątków). Tylko profil `cde`, tylko odczyt, tylko model lokalny ([docs/obsluga-cde.md](docs/obsluga-cde.md)).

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
- **Sposób użycia:** zmiana w przepisach w `biblioteki-dla-agentow.md` wymaga tej samej zmiany
  w `narzedzia\sprawdz_przyklady`.
- **Format profilu:** [docs/profile.md](docs/profile.md) i `szablony\profil`.
- **Nowe polecenie w profilu:** opis w `narzedzia.json`, przykłady w `przyklady.jsonl` (w tym dopytanie) i test
  w `testy.jsonl`.

## Pułapki

- **Ollama i kontekst:** obcina po cichu prompt dłuższy niż `ContextLength`. Profil `tekla` potrzebuje 16384.
- **Licznik tokenów:** `prompt_eval_count` w Ollamie liczy cały prompt, także część z pamięci podręcznej.
- **Myślenie modeli:** qwen3.5 potrafił „myśleć” kilka minut przed krokiem w JSON (limit 300 s w Eval). `OllamaLlmClient`
  wysyła `"think": false` (`OllamaOptions.AllowThinking = false`); Ollama przyjmuje to pole także dla modeli bez myślenia.
- **Słabe rachunki modelu:** Bielik źle liczy w pamięci. Sumy liczy baza (SQL) albo narzędzie `kalkulator`,
  a `NumberGuard` sprawdza liczby w odpowiedzi.
- **Ukośniki od modelu:** małe modele psują ukośniki w ścieżkach (`\t` zamiast `\` i podwójne `\\`).
  `HarnessSession.RepairEscapes` to naprawia; nie usuwaj tego.
- **OCR i PDF (`LokalneAI.Harness.Ocr`):** Tesseract i PDFium to natywne dll (`x64\tesseract50.dll`, `leptonica`, `runtimes\win-x64\native\pdfium.dll`)
  kopiowane przez paczki do folderu programu; dane języków (`*.traineddata`) nie leżą w repozytorium — `OcrLanguages` pobiera je
  z tessdata_fast przy pierwszym użyciu albo przyciskiem w Ustawieniach → OCR. PDFium renderuje z przezroczystym tłem:
  `PngWriter` składa alfę na biel (inaczej czarny tekst znika). `PDFsharp` zostaje na **6.1.1** — 6.5 sprawdza licencję
  (`PdfSharpLicenseException`). PDFium nie jest wielowątkowy (`PdfTools` ma blokadę). Testy na żywo (`OcrLiveTests`) tworzą PDF
  w PDFsharp z czcionką Arial z Windows i przechodzą bez sprawdzania, gdy brak danych języków.
- **Pliki RFEM 5 (`LokalneAI.Harness.Rfem`):** układ strumienia modelu jest z inżynierii wstecznej (pięć modeli biura z RFEM 5.27), nie
  z dokumentacji — rekordy obiektów kończy znacznik `OwnerParamGroup`, a tabele przekrojów, materiałów, przypadków i kombinacji mają
  stałe układy opisane w komentarzach `Rf5Parser`. Zmieniając parser, sprawdź na prawdziwym pliku (`RfemLiveTests` ze zmienną
  `LOKALNEAI_RFEM_PROBKA`), nie zgaduj; pliki klientów (modele z OneDrive) nie trafiają do repozytorium — testy jednostkowe budują
  rekordy syntetycznie (`Rf5Bytes`). Który zestaw wyników to która kombinacja, czyta się z protokołu solvera `.PRON<nr>` (`NCOMB=`),
  nie z kolejności plików. Plik jest czytany cały do pamięci, żeby nie trzymać uchwytu (RFEM może go w tym czasie zapisywać).
- **COM Office’a (profil `office`):** wywołania idą przez `Type.InvokeMember` z `GetProperty | InvokeMethod` (w bibliotekach
  typów Office’a `Item` bywa metodą), zawsze w wątku STA (`Com.RunSta`). Instancja uruchomiona przez nas startuje niewidoczna
  i jest zamykana po czytaniu; po edycji dokument zostaje otwarty na wierzchu. Próba, która się wysypie, zostawia
  niewidoczny `WINWORD.EXE`/`EXCEL.EXE` — zamknij go przez COM (`Documents`/`Workbooks` → `Close` bez zapisu → `Quit`),
  nie `taskkill`, bo widoczna instancja może być użytkownika. Testy nie ruszają Outlooka (szkic otworzyłby okno w poczcie).
- **Sprzęt:** RTX 4060 8 GB mieści Bielika 11B tylko w 60–73% przy kontekście 16k. Odpowiedź trwa kilka do
  kilkudziesięciu sekund.
- **Blok ```wykres (umiejętność `formatowanie`):** format JSON żyje w trzech miejscach, które muszą się zgadzać: czytanie
  w `ChartSpec.Parse` (`LokalneAI.Harness\Charts`, bez WPF — testowalne na net48 i net10), zasady dla modelu
  w `profile\formatowanie\system.md` (test `ChartSpecTests` sprawdza, że opisuje każde pole i że przykład się czyta) i rysowanie
  w `ChartView` (`LokalneAI.Harness.Wpf`). Nowa opcja = wszystkie trzy. Zakładka Czat bierze `system.md` tej umiejętności
  bezpośrednio (`MainViewModel.FormattingRules`). Sortowanie i odwrócenie kolejności są zrobione już w `Parse` — `Labels` i `Series`
  są w kolejności rysowania, więc „Kopiuj do Excela” też daje posortowane dane.

## Dokumentacja

| Plik | Dla kogo | O czym |
|---|---|---|
| [docs/biblioteki-dla-agentow.md](docs/biblioteki-dla-agentow.md) | agenci AI | jak użyć bibliotek: przepisy, kontrakt, mapa API |
| [docs/osadzanie.md](docs/osadzanie.md) | programiści | osadzanie z tłem i uzasadnieniem |
| [docs/profile.md](docs/profile.md) | autorzy profili | format plików profilu |
| [docs/wiedza-dla-modeli.md](docs/wiedza-dla-modeli.md) | wszyscy | gdzie wkładać dokumentację dla lokalnych modeli i jak ją pisać |
| [docs/zasady-opisow-dla-ai.md](docs/zasady-opisow-dla-ai.md) | programiści | kiedy i co opisywać dla AI |
| [docs/siec.md](docs/siec.md) | wszyscy | kolejka, liczenie na innym komputerze, udostępnianie w podsieci, bezpieczeństwo |
| [docs/serwer-modelu.md](docs/serwer-modelu.md) | administrator | Ollama na serwerze w biurze |
| [docs/obsluga-cde.md](docs/obsluga-cde.md) | administrator, programista CDE | pytania ze strony CDE do Amadeusza: włączenie, bezpieczeństwo, kontrakt HTTP, kontrola bez klikania |
| [docs/badania/funkcje-aplikacji.md](docs/badania/funkcje-aplikacji.md) | wszyscy | co mają inne aplikacje i harnessy, kolejność dalszych prac |
| [docs/wybor-modelu.md](docs/wybor-modelu.md) | wszyscy | porównanie modeli |
| [README.md](README.md) | wszyscy | obsługa okna, instalator, testy |
