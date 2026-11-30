# Wtyczka CDE — czego się trzymać przy zmianach w Amadeuszu

Strona CDE (repozytorium `CDE`, serwer w biurze) ma okienko „Pytanie do agenta”. Na pytania odpowiada lokalny model przez
**wtyczkę po stronie CDE**: mały program konsolowy `CdeAmadeusz.exe`, który osadza biblioteki tego repozytorium tak, jak
opisuje [osadzanie.md](osadzanie.md). Wtyczka nie jest częścią Amadeusza — jej źródła, testy i skrypty leżą w repozytorium
CDE w folderze `wtyczki\amadeusz\` (opis: `wtyczki\amadeusz\README.md` tamże) i utrzymują ją opiekunowie CDE. Program
Amadeusz nie ma żadnego kodu dla CDE.

Decyzja użytkownika (2026-11-18): „Nie rób rewolucji w Amadeuszu. (…) Wtyczka po stronie CDE. Do Amadeusza dodaj tylko
instrukcję, żeby wiedział, czego się trzymać przy ewentualnych zmianach.” Ten plik jest tą instrukcją. Potwierdzenie
z 2026-11-28: pull request #1 (serwer CDE w Amadeuszu na porcie 11437) zamknięty, wtyczka zostaje po stronie CDE, styk ma być
jak najmniejszy, a pilnuje go test kontraktu w tym repozytorium (`WtyczkaCdeKontraktTests`).

Cele właściciela: najmniejszy możliwy styk, bezpiecznie, odporność na zmiany po obu stronach, a pytania ze strony CDE nie mogą
spowalniać pracy w Amadeuszu.

Ogólna instrukcja dla każdej wtyczki (dwie drogi, porty, zabezpieczenia, login i hasło, przepis API, testy):
[wtyczki.md](wtyczki.md); polecenia umiejętności, także `cde` i `formatowanie`: [polecenia-umiejetnosci.md](polecenia-umiejetnosci.md).

## Jak to działa (w skrócie)

1. Użytkownik strony CDE zadaje pytanie. CDE uruchamia `CdeAmadeusz.exe pytanie` i podaje pytanie jako JSON na standardowe
   wejście; odpowiedź (jeden obiekt JSON) wraca standardowym wyjściem i proces się kończy. Bez okna, portu, serwera i klucza.
2. Wtyczka wczytuje umiejętność `cde` i — gdy pytanie prosi o tabelę albo wykres — także `formatowanie`
   (`HarnessProfile.Load`, `HarnessProfile.Combine`), tworzy `HarnessSession` z `OllamaLlmClient` i
   `PostgresReadOnlyExecutor`, zadaje pytanie i oddaje tekst odpowiedzi.
3. Baza: login i hasło użytkownika zalogowanego do CDE (tylko odczyt, transakcje READ ONLY). Hasło najlepiej przez
   `PostgresReadOnlyOptions.DataSource` z `PostgresReadOnlyExecutor.CreateDataSource` zwalniane po pytaniu — wtedy tekst
   połączenia z hasłem nie zostaje w statycznym słowniku Npgsql. Model: tylko lokalny albo na komputerze w sieci biura.
4. Bloki ```` ```wykres ```` z odpowiedzi wtyczka wycina sama, czyta przez `ChartSpec.Parse` i przekazuje stronie CDE w stałej
   postaci; stronę (HTML i SVG) rysuje CDE własnym kodem.

## Test kontraktu

`LokalneAI.Harness.Tests\WtyczkaCdeKontraktTests.cs` (zwykłe `dotnet test`, net10.0 i net48, bez Ollamy i bez bazy) sprawdza
dokładnie to, czego wtyczka używa:

- publiczne typy i składowe z tabeli niżej (wystarczy, że się kompilują);
- wczytanie `cde` i `formatowanie` z kopii folderów oznaczonych „tylko do odczytu”, z dodatkowym folderem wiedzy
  (`HarnessProfile.Load(folder, extraKnowledgeFolders)`) — bez zapisu czegokolwiek w folderze umiejętności;
- sesję: `OllamaLlmClient` z podstawionym HTTP (`/api/chat`, `num_ctx`, nagłówek `X-LokalneAI-Program: CDE`), wykonawca SQL
  w miejscu `PostgresReadOnlyExecutor`, pytanie → wywołanie SQL z podstawionym `{{ja}}` → odpowiedź z blokiem ```` ```wykres ````,
  który czyta `ChartSpec.Parse`; zapis (`DELETE`) nie dochodzi do wykonawcy;
- ustawienia umiejętności: `cde` ma tylko polecenia SQL (`narzedzia_sql`), żadne nie zmienia danych, bez internetu, chmura
  tylko `anthropic`, argument `sql` taki, jak czyta `PostgresReadOnlyExecutor`; `formatowanie` bez narzędzi gospodarza;
  razem — bez internetu, podagentów i szukania umiejętności.

Test nie zależy od treści `system.md`, `karta.md` ani przykładów. **Jeśli ten test trzeba zmienić, zmiana łamie wtyczkę:**
dopisz ją do „Zmian kontraktu” na końcu tego pliku (z datą: co się zmieniło i co wtyczka musi zrobić), napisz to w opisie
commitu („zmienia kontrakt wtyczki CDE: …”) i przekaż użytkownikowi, żeby dał znać opiekunom CDE. Poprawkę wtyczki robi się
w repozytorium CDE, nie tutaj. Nie poprawiaj testu po cichu i nie dopisuj do niego rzeczy, których wtyczka nie używa.

## Od czego wtyczka zależy

Zmiana któregokolwiek z poniższych elementów może zepsuć pytania na stronie CDE. Nie znaczy to, że nie wolno ich
zmieniać — znaczy, że zmianę sprawdza test kontraktu, a zmianę zamierzoną trzeba opisać (wyżej).

### Publiczne API bibliotek

Stan na main `25c8c16` (2026-11-27) i tę zmianę:

| Typ | Co wtyczka używa |
|---|---|
| `LokalneAI.Harness.Session.HarnessSession` | konstruktor `(ILlmClient, HarnessProfile, IToolExecutor, SessionOptions)`, `SendAsync(string)` (są też `SendAsync(string, obrazy)` i `SendAsync(TurnInput)`), `Progress`, `Context.UsedTokens`, `History`, `Dispose` |
| `SessionOptions` | `ConfirmMutation`, `History`, `HistoryCloudProviders`, `Web`, `ContextNote`, `Variables`; `Safety` zostaje null (domyślne ustawienia strażnika); `SubAgents` i `SkillCatalog` zostają null |
| `TurnInput` | gdy wtyczka dokłada dane ze strony (np. kartę projektu): `Command` = pytanie, `Attachments` = dane — od 2026-11-27 sesja podaje je modelowi jako dane, nie polecenia |
| `TurnResult`, `TurnKind`, `ExecutedCall`, `HarnessEvent`, `HarnessEventKind` | `Kind`, `Text`, `Calls` (`Tool`, `Success`, `Result`), `Warnings`, `NumbersVerified`; zdarzenia `ModelThinking`, `ToolFinished`, `Warning` |
| `LokalneAI.Harness.Profiles.HarnessProfile` | `Load(folder)`, `Load(folder, extraKnowledgeFolders)`, `Combine`, `Parts`, `Tools`, `FindTool`, `SystemText`, `CardText`, `Knowledge`, `Settings` (`SqlTools`, `Internet`, `CloudProviders`, `AllowsCloud`, `Temperature`, `MaxSteps`, `Models`, `ForbiddenRelations`, `SqlRules`) |
| `ToolDefinition` | `Name`, `Mutates`, `IsBuiltIn`, `Parameters` |
| `LokalneAI.Harness.Tools` | `IToolExecutor`, `ToolCall` (`Name`, `Definition`, `GetString`), `ToolResult` (`Ok`, `Error`, `Success`), `DelegateExecutor`, `BuiltInTools` (`KnowledgeName`, `CalculatorName`, `IsWeb`, `IsDelegate`, `IsSkillTool`) |
| `LokalneAI.Harness.Llm` | `ILlmClient`, `ICloudAwareLlmClient`, `OllamaLlmClient(OllamaOptions, HttpMessageHandler)` (`Url`, `Model`, `ContextLength`, `Temperature`, `KeepAlive`, `RequestTimeout`, `ClientName`), `LlmRequest`, `LlmResponse`, `LlmMessage`, `LlmException`, `LlmUnavailableException`, `LocalGateway` (`IsRunningAsync`, `DefaultUrl`, `OllamaUrl`, `ProgramHeader`), `CloudProvider.IsOllamaCloudModel` |
| `LokalneAI.Harness.Validation.NumberGuard` | `Extract`, `FindUnsupported` |
| `LokalneAI.Harness.Charts` | `ChartSpec.Parse` i właściwości (`Kind`, `Horizontal`, `Stacked`, `Donut`, `Title`, `XTitle`, `YTitle`, `Labels`, `Series`, `PointColors`, `Groups`, `GroupColors`, `ReverseY`, `YMin`, `YMax`, `ShowValues`, `Height`, `MaxSlices`, `FillBetween`, `FillColor`), `ChartSeries` (`Name`, `Values`, `Color`, `AsLine`, `Fill`, `Dashed`), `ChartKind`, `ChartColors.Parse` |
| `LokalneAI.Harness.Postgres` | `PostgresReadOnlyExecutor` (także `CreateDataSource`), `PostgresReadOnlyOptions` (`ConnectionString` albo `DataSource`, `StatementTimeout`, `MaxRows`, `SqlArgument`) |

Wtyczka nie używa `LokalneAI.Core` (więc ani `SkillLocations`, ani `CredentialVault`), `LokalneAI.Gateway`, `LokalneAI.App`
ani WPF. Nie ma podagentów, więc `SubAgentLimits` (limit zasad podagenta 60% kontekstu) jej nie dotyczy.

### Zachowanie biblioteki, na którym wtyczka polega

- **Strażnik bezpieczeństwa** (`SafetyGuard`, zasada 13 w `AGENTS.md`) działa zawsze, od 2026-11-27 także dla poleceń z
  `narzedzia_sql` — tekst SQL przechodzi przez niego przed wykonaniem, a potem przez `SqlGuard`, reguły `sql_reguly`,
  `sql_zabronione` i transakcję READ ONLY. Fałszywy alarm strażnika na zwykłym SELECT-cie wyłączy odpowiedź na stronie CDE:
  przypadki SQL trzymaj w korpusie strażnika (`dozwolone`).
- **Zasada chmury rozmowy** (`HistoryCloudRule`, `SessionOptions.HistoryCloudProviders`, od 2026-11-27): gdy wtyczka wznawia
  rozmowę (`History`), podaje też `HistoryCloudProviders` = `Settings.CloudProviders` umiejętności (dla `cde` — `anthropic`).
  Z samymi modelami lokalnymi zasada niczego nie blokuje.
- **Zmienna `{{ja}}`** (identyfikator osoby pytającego) — biblioteka podstawia ją w argumentach (`SessionOptions.Variables`),
  a reguła `sql_reguly` w `cde` odrzuca zapytanie o godziny bez niej. Na tym stoi ochrona cudzych godzin.
- **Liczby** — `NumberGuard` (`sprawdzaj_liczby` w `cde`) sprawdza, czy liczby z odpowiedzi są w wynikach SQL.

### Umiejętności (folder `profile`)

- **`profile\cde`** — musi zostać umiejętnością **tylko do odczytu bazy**: jedyne polecenia gospodarza to SQL z listy
  `narzedzia_sql` w `profil.json`, żadne polecenie nie zmienia danych (`Mutates`), bez internetu, chmura tylko `anthropic`.
  Wbudowane wolno tylko `szukaj_wiedzy` i `kalkulator`. Wtyczka sprawdza to przy każdym pytaniu i przy innym profilu odmawia
  pracy (błąd `profil`), więc dopisanie do `cde` polecenia innego rodzaju wyłączy odpowiedzi na stronie CDE.
- **`profile\formatowanie`** — musi zostać umiejętnością **bez narzędzi** (same zasady w `system.md`). Wtyczka dołącza tylko
  umiejętności bez narzędzi; `pliki`, `komputer`, `office`, `tekla`, `ocr`, `rfem` są ze strony CDE niedostępne z zasady.
- **`profil.json`:** pola `narzedzia_wbudowane`, `narzedzia_sql`, `internet`, `chmura`, `sql_reguly`, `sql_zabronione`,
  `sprawdzaj_liczby`, `max_krokow` (`Settings.MaxSteps`; `Combine` bierze największą wartość: `cde` 12, `formatowanie` 8),
  a od 2026-11-26 także `modele` (`Settings.Models` — wtyczka może wziąć z niego model, gdy CDE nie poda własnego).
- **Rozmiar:** polecenie systemowe `cde` ma po przeglądzie z 2026-11-18 ok. 10 tys. tokenów (`profile\cde\README.md`), więc
  wtyczka liczy z kontekstem co najmniej 16384 — Ollama po cichu obcina dłuższy prompt.
- **Wiedza z repozytorium CDE:** od 2026-11-27 `profile\cde\zrodla.json` pobiera do wiedzy modelu tylko
  `cdeReposForAI/rozmowa_z_baza_cde/OPIS_KOLUMN.md`. Wtyczka nie synchronizuje wiedzy (`KnowledgeSync` sięga do GitHuba) —
  ten plik ma we własnym repozytorium i podaje jego folder jako `extraKnowledgeFolders` w `HarnessProfile.Load`. Nie dokładaj
  do wiedzy plików, które `zrodla.json` celowo pomija (README serwera bazy, `handbook/glossary.md`, notatki z adresami).
- Daty wpisane w `system.md` i `karta.md` umiejętności `cde` (rok, rok-miesiąc, rok-miesiąc-dzień — np. data ostatniego
  importu) wtyczka uznaje za sprawdzone, gdy model je powtórzy; innych liczb z tych tekstów nie. Trzymaj te daty aktualne:
  nieaktualna data w karcie będzie podawana użytkownikom strony CDE bez ostrzeżenia.
- Format folderu profilu: `system.md`, `karta.md`, `narzedzia.json`, `profil.json`, `przyklady.jsonl`, `wiedza\` — jak
  w [profile.md](profile.md).

### Skąd wtyczka bierze umiejętności

Od 2026-11-27 Amadeusz instaluje się w `%ProgramFiles%\Amadeusz` (tylko do odczytu dla użytkowników; układ opisuje
`SkillLocations` w `LokalneAI.Core`). Wtyczka czyta umiejętności **tylko do odczytu**: z własnej kopii zbudowanej razem
z nią (`zbuduj.ps1` w repozytorium CDE) albo z `%ProgramFiles%\Amadeusz\profile`, gdy administrator CDE wskaże ten folder
(`CDE_AMADEUSZ_PROFILE`). Niczego tam nie zapisuje. Własnych umiejętności użytkownika (`%LOCALAPPDATA%\LokalneAI\umiejetnosci`)
nie wczytuje — SQL mają tylko umiejętności z instalatora (decyzja z 2026-11-27).

### Blok `wykres`

Format bloku ```` ```wykres ```` żyje w **czterech** miejscach: `ChartSpec.Parse`, `profile\formatowanie\system.md`,
`ChartView` (okno) oraz rysowanie na stronie CDE (`src\cde\api\reply_view.py` w repozytorium CDE). Wtyczka przekłada
`ChartSpec` na stałą postać: `typ` (`slupkowy`/`liniowy`/`kolowy`) z flagami `poziomy`, `skumulowany`, `pierscien`, tytuły,
`etykiety`, `serie` (nazwa, wartości, kolor, linia, wypełnienie, przerywana), kolory punktów i grup, `odwroc_y`, zakres osi,
podpisy wartości, wysokość, liczba części, wypełnienie między seriami. Sortowanie i odwrócenie osi X robi już `Parse`
(`Labels` i `Series` są w kolejności rysowania), więc wtyczka ich nie potrzebuje.

- Nowe pole w `ChartSpec`, które tylko rozszerza zapis modelu (inna nazwa pola, nowy sposób podania danych), nie wymaga
  niczego po stronie CDE.
- Nowy **rodzaj** wykresu albo nowa opcja rysowania (nowa wartość `ChartKind`, nowa właściwość wpływająca na wygląd) — strona
  CDE jej nie narysuje, dopóki nie dopisze się jej we wtyczce (`ChartBlocks.cs`) i w `reply_view.py`. Wpisz to do „Zmian
  kontraktu”.
- Zmiana nazwy albo znaczenia istniejącej właściwości `ChartSpec`, `ChartSeries`, `ChartKind` — test kontraktu przestanie się
  kompilować; to zmiana łamiąca.

### Model, sieć i to, żeby CDE nie spowalniało Amadeusza

- Wtyczka pyta model jak każdy inny program: najlepiej przez bramę okna Amadeusza na tym samym komputerze
  (`LocalGateway.IsRunningAsync`, `http://127.0.0.1:11435`), z `ClientName = "CDE"` (nagłówek `X-LokalneAI-Program` — pytania
  CDE widać w kolejce okna). Brama sama wybiera komputer według „Gdzie liczyć” ([siec.md](siec.md)). Gdy okno nie działa —
  Ollama na `127.0.0.1:11434` albo serwer modelu wskazany przez administratora CDE.
- **Inne komputery** od instalatora 0.9.0 (2026-11-26) przyjmują zapytania tylko przez HTTPS z przypiętym odciskiem
  i z hasłem gościa (zasada 9 w `AGENTS.md`). Wtyczka nie ma ani hasła, ani zaufanego odcisku, więc nie łączy się z bramą
  innego komputera bezpośrednio — robi to brama okna na tym komputerze. Pola pliku `%APPDATA%\LokalneAI\ustawienia.json`
  (`computeOn`, `computeOnName`, `gatewayPort`, `model`, `modelProvider`) istnieją nadal, ale wtyczka może z nich wziąć
  co najwyżej port bramy i model; `/lokalneai/info` innego komputera bez hasła podaje tylko opis bez modeli.
- **Bez przeładowań modelu:** zmiana `num_ctx` przeładowuje model w Ollamie, a przeładowanie zatrzymuje także pracę
  w Amadeuszu. Wtyczka pyta modelem `domyslny` przez bramę (brama liczy go ze stałym kontekstem komputera — „Kontekst tego
  komputera” musi mieć co najmniej 16384) albo tym samym modelem i kontekstem, którego używa okno.
- **Po jednym pytaniu:** CDE kolejkuje pytania u siebie i nie uruchamia wielu `CdeAmadeusz.exe` naraz — każde pytanie to kilka
  kroków modelu, a gniazd Ollamy na karcie 8 GB jest jedno ([AGENTS.md](../AGENTS.md), „Gniazda Ollamy”).

## Jak sprawdzić po zmianie

W tym repozytorium wystarczy `dotnet test LokalneAI.sln` — test kontraktu jest jego częścią. Programiści Amadeusza nie muszą
uruchamiać skryptów wtyczki. Opiekunowie CDE (albo ktoś, kto chce sprawdzić całość) mają w repozytorium CDE:

```powershell
# testy wtyczki (udawany model i udawana baza — bez Ollamy i bez bazy)
..\cde\wtyczki\amadeusz\testuj.ps1 -Amadeusz .

# zbudowanie wtyczki z bieżącymi bibliotekami i profilami
..\cde\wtyczki\amadeusz\zbuduj.ps1 -Amadeusz .
```

Skrypty niczego nie zapisują w tym repozytorium — wyniki budowania trafiają do `_lokalne\wtyczka_amadeusz\` w repozytorium CDE.
Wtyczka jest budowana razem z profilami: po zmianie `profile\cde` albo `profile\formatowanie` strona CDE dostaje nową wersję
dopiero po ponownym `zbuduj.ps1` i skopiowaniu wyniku na serwer CDE (albo gdy administrator CDE wskaże folder profili
ustawieniem `CDE_AMADEUSZ_PROFILE`).

## Czego tu nie robić

- Nie dodawaj do programu Amadeusz serwera, portu ani trybu „obsługi CDE” — gałąź `tryb-obslugi-cde` z taką próbą
  (pull request #1, port 11437, parowanie i szyfrowanie) została zamknięta 2026-11-28. Z niej przeszła tylko poprawka
  `PostgresReadOnlyExecutor` (źródło połączeń bez hasła w pamięci Npgsql).
- Nie przenoś kodu wtyczki do tego repozytorium.
- Nie zapisuj tu adresów serwera CDE, loginów ani haseł (zasada 12 w `AGENTS.md`).

## Zmiany kontraktu

Zmiany, które wtyczka musiała albo musi uwzględnić — najnowsze na górze. Każda zmiana testu `WtyczkaCdeKontraktTests` trafia tu.

| Data | Zmiana | Co wtyczka musi zrobić |
|---|---|---|
| 2026-11-28 | Test kontraktu `WtyczkaCdeKontraktTests`; `PostgresReadOnlyOptions.DataSource` i `PostgresReadOnlyExecutor.CreateDataSource` (dodatek, stare API bez zmian) | nic; może przejść na `DataSource`, żeby hasło nie zostawało w pamięci procesu |
| 2026-11-28 | Przegląd umiejętności `cde` (z 2026-11-18) w main: polecenie systemowe ok. 10 tys. tokenów, notatka `wiedza\strona_cde.md` | kontekst co najmniej 16384 |
| 2026-11-27 | Strażnik także dla `narzedzia_sql`; `HistoryCloudRule` i `SessionOptions.HistoryCloudProviders`; `TurnInput` (dane jako dane); `zrodla.json` `cde` zawężony do `OPIS_KOLUMN.md`; instalacja w `%ProgramFiles%\Amadeusz`, SQL tylko w umiejętnościach z instalatora | przy `History` podać `HistoryCloudProviders`; wiedzę z CDE podawać przez `extraKnowledgeFolders`; profile czytać tylko do odczytu |
| 2026-11-26 | `profil.json`: `modele` (`Settings.Models`); brama innych komputerów tylko przez HTTPS z hasłem gościa (instalator 0.9.0) | nie łączyć się z innym komputerem bezpośrednio; pytać przez bramę na tym komputerze |
