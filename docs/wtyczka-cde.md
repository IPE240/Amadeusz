# Wtyczka CDE — czego się trzymać przy zmianach w Amadeuszu

Strona CDE (repozytorium `CDE`, serwer w biurze) ma okienko „Pytanie do agenta”. Na pytania odpowiada lokalny model przez
**wtyczkę po stronie CDE**: mały program konsolowy `CdeAmadeusz.exe`, który osadza biblioteki tego repozytorium tak, jak
opisuje [osadzanie.md](osadzanie.md). Wtyczka nie jest częścią Amadeusza — jej źródła, testy i skrypty leżą w repozytorium
CDE w folderze `wtyczki\amadeusz\` (opis: `wtyczki\amadeusz\README.md` tamże). Program Amadeusz nie ma żadnego kodu dla CDE.

Decyzja użytkownika (2026-11-18): „Nie rób rewolucji w Amadeuszu. (…) Wtyczka po stronie CDE. Do Amadeusza dodaj tylko
instrukcję, żeby wiedział, czego się trzymać przy ewentualnych zmianach.” Ten plik jest tą instrukcją.

## Jak to działa (w skrócie)

1. Użytkownik strony CDE zadaje pytanie. CDE uruchamia `CdeAmadeusz.exe pytanie` i podaje pytanie jako JSON na standardowe
   wejście; odpowiedź (jeden obiekt JSON) wraca standardowym wyjściem i proces się kończy. Bez okna, portu i klucza.
2. Wtyczka wczytuje umiejętność `cde` i — gdy pytanie prosi o tabelę albo wykres — także `formatowanie`
   (`HarnessProfile.Load`, `HarnessProfile.Combine`), tworzy `HarnessSession` z `OllamaLlmClient` i
   `PostgresReadOnlyExecutor`, zadaje pytanie i oddaje tekst odpowiedzi.
3. Baza: login i hasło użytkownika zalogowanego do CDE (tylko odczyt, transakcje READ ONLY). Model: tylko lokalny albo
   na komputerze w sieci biura — okno Amadeusza na serwerze CDE nie musi działać.
4. Bloki ```` ```wykres ```` z odpowiedzi wtyczka czyta przez `ChartSpec.Parse` i przekazuje stronie CDE w stałej postaci;
   stronę (HTML i SVG) rysuje CDE własnym kodem.

## Od czego wtyczka zależy

Zmiana któregokolwiek z poniższych elementów może zepsuć pytania na stronie CDE. Nie znaczy to, że nie wolno ich
zmieniać — znaczy, że zmianę trzeba sprawdzić (rozdział „Jak sprawdzić”) i opisać.

### Publiczne API bibliotek

| Typ | Co wtyczka używa |
|---|---|
| `LokalneAI.Harness.Session.HarnessSession` | konstruktor `(ILlmClient, HarnessProfile, IToolExecutor, SessionOptions)`, `SendAsync`, `Progress`, `Context.UsedTokens`, `Dispose` |
| `SessionOptions` | `ConfirmMutation`, `History`, `Web`, `ContextNote`, `Variables` |
| `TurnResult`, `TurnKind`, `ExecutedCall`, `HarnessEvent`, `HarnessEventKind` | `Kind`, `Text`, `Calls` (`Tool`, `Success`, `Result`), zdarzenia `ModelThinking`, `ToolFinished`, `Warning` |
| `LokalneAI.Harness.Profiles.HarnessProfile` | `Load`, `Combine`, `Parts`, `Tools`, `SystemText`, `CardText`, `Settings` (`SqlTools`, `Internet`, `CloudProviders`, `Temperature`, `AllowsCloud`) |
| `ToolDefinition` | `Name`, `Mutates`, `IsBuiltIn` |
| `LokalneAI.Harness.Tools` | `IToolExecutor`, `ToolCall` (`Name`, `Definition`, `GetString`), `ToolResult` (`Ok`, `Error`), `DelegateExecutor`, `BuiltInTools` (`KnowledgeName`, `CalculatorName`, `IsWeb`) |
| `LokalneAI.Harness.Llm` | `ILlmClient`, `ICloudAwareLlmClient`, `OllamaLlmClient(OllamaOptions, HttpMessageHandler)` (`Url`, `Model`, `ContextLength`, `Temperature`, `KeepAlive`, `RequestTimeout`, `ClientName`), `LlmRequest`, `LlmResponse`, `LlmMessage`, `LlmException`, `LlmUnavailableException`, `LocalGateway` (`IsRunningAsync`, `OllamaUrl`, `ProgramHeader`), `CloudProvider.IsOllamaCloudModel` |
| `LokalneAI.Harness.Validation.NumberGuard` | `Extract`, `FindUnsupported` |
| `LokalneAI.Harness.Charts` | `ChartSpec.Parse` i właściwości (`Kind`, `Horizontal`, `Stacked`, `Donut`, `Title`, `XTitle`, `YTitle`, `Labels`, `Series`, `PointColors`, `Groups`, `GroupColors`, `ReverseY`, `YMin`, `YMax`, `ShowValues`, `Height`, `MaxSlices`, `FillBetween`, `FillColor`), `ChartSeries`, `ChartKind`, `ChartColors.Parse` |
| `LokalneAI.Harness.Postgres` | `PostgresReadOnlyExecutor`, `PostgresReadOnlyOptions` (`ConnectionString`, `StatementTimeout`, `MaxRows`) |

Wtyczka nie używa `LokalneAI.Core`, `LokalneAI.Gateway`, `LokalneAI.App` ani WPF.

### Umiejętności (folder `profile`)

- **`profile\cde`** — musi zostać umiejętnością **tylko do odczytu bazy**: jedyne polecenia gospodarza to SQL z listy
  `narzedzia_sql` w `profil.json`, żadne polecenie nie zmienia danych (`Mutates`), bez internetu. Wbudowane wolno tylko
  `szukaj_wiedzy` i `kalkulator`. Wtyczka sprawdza to przy każdym pytaniu i przy innym profilu odmawia pracy (błąd `profil`),
  więc dopisanie do `cde` polecenia innego rodzaju wyłączy odpowiedzi na stronie CDE.
- **`profile\formatowanie`** — musi zostać umiejętnością **bez narzędzi** (same zasady w `system.md`). Wtyczka dołącza tylko
  umiejętności bez narzędzi; `pliki`, `komputer`, `office`, `tekla`, `ocr`, `rfem` są ze strony CDE niedostępne z zasady.
- Zmienna `{{ja}}` w profilu `cde` (identyfikator osoby pytającego) i reguły SQL z `profil.json` (`sql_reguly`,
  `sql_zabronione`) — wtyczka na nich polega przy ochronie cudzych godzin.
- Daty wpisane w `system.md` i `karta.md` umiejętności `cde` (rok, rok-miesiąc, rok-miesiąc-dzień — np. data ostatniego
  importu) wtyczka uznaje za sprawdzone, gdy model je powtórzy; innych liczb z tych tekstów nie. Trzymaj te daty aktualne:
  nieaktualna data w karcie będzie podawana użytkownikom strony CDE bez ostrzeżenia.
- Format folderu profilu: `system.md`, `karta.md`, `narzedzia.json`, `profil.json` (pola `narzedzia_wbudowane`,
  `narzedzia_sql`, `internet`, `chmura`), `przyklady.jsonl`, `wiedza\` — jak w [profile.md](profile.md).

### Blok `wykres`

Format bloku ```` ```wykres ```` żyje już w **czterech** miejscach: `ChartSpec.Parse`, `profile\formatowanie\system.md`,
`ChartView` (okno) oraz rysowanie na stronie CDE (`src\cde\api\reply_view.py` w repozytorium CDE). Wtyczka przekłada
`ChartSpec` na stałą postać: `typ` (`slupkowy`/`liniowy`/`kolowy`) z flagami `poziomy`, `skumulowany`, `pierscien`, tytuły,
`etykiety`, `serie` (nazwa, wartości, kolor, linia, wypełnienie, przerywana), kolory punktów i grup, `odwroc_y`, zakres osi,
podpisy wartości, wysokość, liczba części, wypełnienie między seriami.

- Nowe pole w `ChartSpec`, które tylko rozszerza zapis modelu (inna nazwa pola, nowy sposób podania danych), nie wymaga
  niczego po stronie CDE.
- Nowy **rodzaj** wykresu albo nowa opcja rysowania (nowa wartość `ChartKind`, nowa właściwość wpływająca na wygląd) — strona
  CDE jej nie narysuje, dopóki nie dopisze się jej we wtyczce (`ChartBlocks.cs`) i w `reply_view.py`. Zgłoś to w opisie
  zmiany.
- Zmiana nazwy albo znaczenia istniejącej właściwości `ChartSpec`, `ChartSeries`, `ChartKind` — wtyczka przestanie się
  budować albo strona narysuje co innego.

### Okno i sieć (tylko gdy CDE nie poda adresu modelu)

Gdy administrator CDE nie wskaże serwera modelu, wtyczka wybiera go sama:

- okno Amadeusza działa na tym komputerze → jego brama (`LocalGateway.IsRunningAsync`, port z ustawień, domyślnie 11435);
- okno nie działa, a w `%APPDATA%\LokalneAI\ustawienia.json` tego konta Windows „Gdzie liczyć” wskazuje inny komputer →
  brama tamtego komputera. Wtyczka czyta z pliku (tylko odczyt) pola `computeOn`, `computeOnName`, `gatewayPort`, `model`,
  `modelProvider`;
- inaczej Ollama na tym komputerze.

Z bramy innego komputera wtyczka czyta `GET /lokalneai/info` (pola `program`, `komputer`, `udostepnia`, `maks_kontekst`)
i wysyła nagłówki `X-LokalneAI-Program` oraz `X-LokalneAI-Komputer`. Zmiana nazw tych pól, nagłówków albo pól pliku ustawień
zmienia wybór komputera liczącego dla CDE ([siec.md](siec.md)).

## Jak sprawdzić po zmianie

Potrzebny klon repozytorium CDE (zwykle obok tego repozytorium) i .NET SDK 10. Skrypty niczego nie zapisują w tym
repozytorium — wyniki budowania trafiają do `_lokalne\wtyczka_amadeusz\` w repozytorium CDE.

```powershell
# testy wtyczki (udawany model i udawana baza — bez Ollamy i bez bazy)
..\cde\wtyczki\amadeusz\testuj.ps1 -Amadeusz .

# zbudowanie wtyczki z bieżącymi bibliotekami i profilami
..\cde\wtyczki\amadeusz\zbuduj.ps1 -Amadeusz .
```

Jeśli testy wtyczki nie przechodzą albo wtyczka się nie buduje po Twojej zmianie:

1. Zmiana była przypadkowa (zmieniona nazwa, usunięty element) — przywróć zgodność, np. zostaw stary element obok nowego.
2. Zmiana jest zamierzona — napisz to wyraźnie w opisie commitu („zmienia API używane przez wtyczkę CDE: …”) i przekaż
   użytkownikowi; poprawkę wtyczki robi się w repozytorium CDE, nie tutaj.

Wtyczka jest budowana razem z profilami: po zmianie `profile\cde` albo `profile\formatowanie` strona CDE dostaje nową wersję
dopiero po ponownym `zbuduj.ps1` i skopiowaniu wyniku na serwer CDE (albo gdy administrator CDE wskaże folder profili
ustawieniem `CDE_AMADEUSZ_PROFILE`).

## Czego tu nie robić

- Nie dodawaj do programu Amadeusz serwera, portu ani trybu „obsługi CDE” — gałąź `tryb-obslugi-cde` z taką próbą
  (2026-11-18) została zastąpiona wtyczką i nie jest scalana.
- Nie przenoś kodu wtyczki do tego repozytorium.
- Nie zapisuj tu adresów serwera CDE, loginów ani haseł (zasada 12 w `AGENTS.md`).
