# Jak zbudować wtyczkę do Amadeusza

Dla programisty z innego zespołu, który chce podłączyć swój program (stronę CDE, Teklę, własne narzędzie) do Amadeusza
i nie zna reszty tego repozytorium. Tu jest wszystko, czego potrzeba do pierwszej działającej wtyczki: którą drogę wybrać,
jakie porty wolno używać, co trzeba zabezpieczyć, gdzie trzymać login i hasło i jakie polecenia są dostępne. Szczegóły są
w plikach, do których prowadzą linki.

**Wtyczka** to kod po stronie Twojego programu, który zadaje pytania lokalnemu modelowi przez Amadeusza i oddaje odpowiedź
Twojemu programowi. Wzorem jest wtyczka strony CDE — mały program konsolowy `CdeAmadeusz.exe` w repozytorium CDE
([wtyczka-cde.md](wtyczka-cde.md)).

## Zasady, które obowiązują zawsze

Decyzje właściciela Amadeusza (2026-11-18, potwierdzone 2026-11-28):

1. **Najmniejszy możliwy styk.** Wtyczka używa tylko publicznego API bibliotek, folderów umiejętności i — w drodze B —
   bramy HTTP na tym komputerze. Nic więcej.
2. **Wtyczka żyje po stronie Twojego programu**, w Twoim repozytorium, i utrzymuje ją Twój zespół.
3. **Amadeusz nie dostaje kodu dla konkretnego programu:** żadnego serwera, portu ani „trybu obsługi”. Próba z osobnym
   serwerem w Amadeuszu (pull request #1, port 11437) została zamknięta; ten port nie jest używany.
4. **Bezpiecznie i odpornie na zmiany po obu stronach:** to, czego wtyczka używa, sprawdza test kontraktu w tym repozytorium
   (wzór: `WtyczkaCdeKontraktTests`), a zmiany, które łamią wtyczki, są opisane w „Zmianach kontraktu”.

## Dwie drogi

| | **A. Biblioteki w procesie wtyczki** (zalecana) | **B. Brama działającego Amadeusza na tym PC** |
|---|---|---|
| Co to jest | wtyczka osadza `LokalneAI.Harness` (i w razie potrzeby `.Postgres`, `.Office`, `.Ocr`, `.Rfem`) i sama prowadzi sesję | wtyczka wysyła zwykłe zapytania API Ollamy albo OpenAI na `http://127.0.0.1:11435` |
| Umiejętności, polecenia, strażnicy | tak: umiejętności z `profile\`, polecenia wykonuje Twój kod, SQL tylko do odczytu, strażnik bezpieczeństwa | nie: sam model, bez narzędzi i bez zasad umiejętności |
| Kiedy | pytania o dane Twojego programu, polecenia w Twoim programie, odpowiedzi z tabelami i wykresami | proste wywołanie modelu: streszczenie, tłumaczenie, klasyfikacja tekstu |
| Język | .NET: .NET Framework 4.8 albo .NET 10 (biblioteki to netstandard2.0) | dowolny (HTTP + JSON) |
| Port | żaden własny; model przez bramę albo Ollamę na tym PC | żaden własny; łączy się z `127.0.0.1:11435` |
| Wzór | `CdeAmadeusz.exe` (repozytorium CDE, `wtyczki\amadeusz\`) | przykłady PowerShell, curl, Python i OpenAI SDK w [sterowanie.md](sterowanie.md) |

### Droga A: biblioteki w procesie wtyczki

Najprostszy i najbezpieczniejszy układ: **jedno pytanie = jedno uruchomienie procesu wtyczki.** Twój program uruchamia
wtyczkę, podaje pytanie (i dane logowania użytkownika) na standardowe wejście, a odpowiedź czyta ze standardowego wyjścia.
Proces kończy się po odpowiedzi — hasło nie zostaje w pamięci, nie ma portu ani serwera. Tak działa `CdeAmadeusz.exe`
(`CdeAmadeusz.exe pytanie`: jeden obiekt JSON na wejściu, jeden na wyjściu). Wtyczka w programie z oknem (WPF, WinForms)
może zamiast tego trzymać sesję w oknie — gotowy panel to `HarnessPanel` z `LokalneAI.Harness.Wpf`.

| Projekt | Kiedy | Działa na |
|---|---|---|
| `LokalneAI.Harness` | zawsze: sesja, umiejętności, klient modelu, strażnicy, wykresy | netstandard2.0 (.NET Framework 4.8 i .NET 10); paczka `System.Text.Json` |
| `LokalneAI.Harness.Postgres` | pytania do bazy PostgreSQL (umiejętność `cde`) | netstandard2.0; paczka `Npgsql` 8 |
| `LokalneAI.Harness.Office` | Word, Excel, Outlook, PowerPoint (umiejętność `office`) | netstandard2.0; COM zainstalowanego Microsoft 365 |
| `LokalneAI.Harness.Ocr` | OCR i PDF (umiejętności `ocr`, `czytanie`, polecenia `pdf_*` w `office`) | netstandard2.0; natywne dll x64 (Tesseract, PDFium) |
| `LokalneAI.Harness.Rfem` | modele RFEM 5 (umiejętność `rfem`) | netstandard2.0 |
| `LokalneAI.Harness.Wpf` | gotowy panel rozmowy | net48 i net10.0-windows |

Budowanie wymaga .NET SDK 10. Repozytorium Amadeusza jest prywatne; podłącz je jako submoduł git z referencją do projektu
albo buduj wtyczkę skryptem, który dostaje ścieżkę do kopii repozytorium (tak robi `zbuduj.ps1` w repozytorium CDE). Zapisz
przy wtyczce skrót commitu Amadeusza, z którym ją zbudowano. Pełny opis podłączenia:
[biblioteki-dla-agentow.md](biblioteki-dla-agentow.md), sekcja 4.

### Droga B: brama Amadeusza na tym komputerze

Gdy na komputerze działa okno Amadeusza, jego brama słucha na `http://127.0.0.1:11435` i mówi API Ollamy (`/api/chat`,
`/api/generate`, `/api/embed`) i API zgodnym z OpenAI (`/v1/chat/completions`). Program z tego samego komputera łączy się
bez hasła, staje w tej samej kolejce co okno i liczy na komputerze wybranym w „Gdzie liczyć”. Wystarczy zmienić port
z 11434 na 11435 i dodać nagłówek `X-LokalneAI-Program: <nazwa>`. Trasy, nagłówki, kody błędów i sprawdzone przykłady:
[sterowanie.md](sterowanie.md).

Droga B nie daje umiejętności: model nie dostaje zasad, wiedzy ani poleceń i niczego nie wykonuje. Do pytań o dane
Twojego programu wybierz drogę A — biblioteka sama pyta model przez tę samą bramę (`LocalGateway.ChooseUrl()`).

### Droga C: Amadeusz steruje Twoim programem (rura nazwana)

Odwrotny kierunek: użytkownik pisze w Amadeuszu („pogrupuj po zakresie”), a polecenie wykonuje Twój **uruchomiony** program
z oknem. Program nie dostaje okna rozmowy ani modelu — tylko krótką obsługę poleceń. Wzór: TransmittalMaster
(umiejętność `transmittalmaster`, opis styku: [wtyczka-transmittalmaster.md](wtyczka-transmittalmaster.md)).

- **Strona programu:** rura nazwana na tym komputerze (np. `TransmittalMaster.Sterowanie`), tylko dla bieżącego użytkownika
  i z odmową dla połączeń z sieci (reguła Deny dla SID NETWORK — .NET sam nie odrzuca klientów zdalnych). Jedno połączenie =
  jedna linia JSON UTF-8 `{"kontrakt":1,"polecenie":"…","argumenty":{…}}` i jedna linia odpowiedzi `{"ok":true,"wynik":"…"}` albo
  `{"ok":false,"blad":"…"}`. Program sam sprawdza argumenty i odpowiada krótkim tekstem po polsku, który czyta model; błąd mówi,
  co poprawić (np. listę poprawnych nazw pól).
- **Strona Amadeusza:** umiejętność w `profile\<nazwa>\` z polami `"program"` i `"rura"` w `profil.json` i poleceniami w `narzedzia.json`
  ([profile.md](profile.md)). Okno daje jej wykonawcę `ProgramPipeExecutor` — ogólnego, bez kodu dla konkretnego programu. Tylko
  umiejętności z instalatora; własna umiejętność z polem `rura` działa jako sama wiedza.
- **Porty:** żadnych. Rura nie jest portem sieciowym i nie wywołuje okna zapory.
- **Strażnik bezpieczeństwa** sprawdza wywołania jak zawsze. Polecenia, które tylko zmieniają widok, mają `"zmienia_model": false`;
  polecenie zmieniające dane programu ma `true` i pytanie o zgodę.
- **Kontrakt:** nazwy rury i poleceń sprawdza test w `LokalneAI.Harness.Tests` (dla TM: `ProgramPipeExecutorTests`); zmiana po jednej
  stronie wymaga zmiany po drugiej.

### Droga D: Amadeusz uruchamia skrypt Twojego programu (Python)

Gdy Twój program to skrypty Pythona bez okna (np. `cfd_prezentacja`: podgląd 3D wiatru z RWIND), Amadeusz może je wołać sam.
Wzór: umiejętność `cfd` i skrypt `C:\ODS\cfd_prezentacja\amadeusz.py`.

- **Strona programu:** jeden plik `.py`, który czyta ze standardowego wejścia jedną linię JSON UTF-8
  `{"kontrakt":1,"polecenie":"…","argumenty":{…}}` (ta sama co w drodze C), sam sprawdza argumenty i drukuje tekst dla modelu.
  Kod wyjścia 0 = wynik, inny = błąd. Dla małego modelu: wynik zaczyna się od `WYNIK`, błąd od `BŁĄD` z jednym `ZRÓB: …`, a każdy
  wynik kończy się linią `NASTĘPNY KROK: …` — model prowadzi wtedy użytkownika przez cały proces bez znajomości programu.
- **Strona Amadeusza:** umiejętność w `profile\<nazwa>\` z polami `"program"`, `"skrypt"` (pełna ścieżka `.py`) i opcjonalnie
  `"limit_czasu_s"` w `profil.json` ([profile.md](profile.md)); parametry-ścieżki poleceń wpisz w `"sciezki"` w `narzedzia.json`.
  Okno daje jej wykonawcę `ProgramScriptExecutor` — ogólnego, bez kodu dla konkretnego programu, bez powłoki (argumenty idą tylko
  w JSON, nie w wierszu poleceń). Ścieżki muszą być pełne i w dozwolonych folderach; spoza nich sesja pyta użytkownika o dostęp.
  Tylko umiejętności z instalatora; własna umiejętność z polem `skrypt` działa jako sama wiedza.
- **Zgoda:** polecenia z `"zmienia_model": false` idą bez pytania; zmiana (np. instalacja bibliotek) — `true` i pytanie o zgodę.
- **Porty:** żadnych.
- **Kontrakt:** nazwy poleceń porównuje test w `LokalneAI.Harness.Tests` (dla `cfd`: `ProgramScriptExecutorTests` czyta słownik
  `POLECENIA` w skrypcie, gdy repozytorium leży na komputerze); zmiana po jednej stronie wymaga zmiany po drugiej.

### Czego wtyczce nie wolno

| Nie rób | Dlaczego / zamiast |
|---|---|
| własnego portu, serwera albo trybu dla wtyczki w programie Amadeusz | decyzja właściciela (zasada 14 w [AGENTS.md](../AGENTS.md)); wtyczka działa po stronie Twojego programu |
| łączenia się z Ollamą innego komputera (`http://inny-pc:11434`) | Ollama słucha tylko na `127.0.0.1` i ma tak zostać; inne komputery wpuszcza tylko brama przez HTTPS z hasłem gościa |
| zmiany `OLLAMA_HOST` na adres inny niż `127.0.0.1` | Ollama byłaby w sieci bez hasła i szyfrowania; Amadeusz to wykrywa (`OllamaExposure`) i wyłącza udostępnianie |
| udostępniania bramy dalej (przekierowanie portu, własny serwer pośredni na `0.0.0.0`) | omija hasło gościa, podsieć i limity; brama jest dla programów na tym PC |
| wywołań bramy z JavaScriptu w przeglądarce | brama odrzuca zapytania z nagłówkiem `Origin` (403); wołaj ją z serwera swojego programu |
| zapisu w `%ProgramFiles%\Amadeusz` (także w `profile\`) | folder programu jest tylko do odczytu; dane wtyczki trzymaj w jej własnych folderach |
| czytania `%APPDATA%\LokalneAI\klucze.json`, wpisów `Amadeusz:*` w Menedżerze poświadczeń, edycji `ustawienia.json` | to sekrety i ustawienia okna Amadeusza; wtyczka ma własne (sekcja „Login i hasło”) |
| `POST /api/pull`, `/api/delete`, `/api/create` | brama zwraca 404; pobranie modelu na istniejącym aktualizuje go i zmienia szablon |
| haseł, loginów, adresów serwerów i plików z poświadczeniami w repozytorium | zasada 12 w [AGENTS.md](../AGENTS.md); w przykładach tylko `serwer`, `baza`, `uzytkownik` |
| zgody „tak” z automatu na polecenia zmieniające dane | wtyczka bez człowieka przy ekranie odmawia każdej zmiany (sekcja „Zabezpieczenia”) |

## Porty

| Port | Kto słucha | Adres | Wtyczka |
|---|---|---|---|
| **11434** (TCP, HTTP) | Ollama (osobny program) | tylko `127.0.0.1` — nigdy w sieci | może się łączyć z tego samego komputera, gdy okno Amadeusza nie działa (`LocalGateway.ChooseUrl()` robi to sama) |
| **11435** (TCP) | brama Amadeusza (`LokalneAI.Gateway`) | `http://127.0.0.1:11435` dla programów z tego PC, bez hasła i bez limitów gościa; przy włączonym udostępnianiu także `https://<adres w sieci lokalnej>:11435` dla innych komputerów — tylko HTTPS (TLS 1.2/1.3), tylko z hasłem gościa i potwierdzonym odciskiem certyfikatu, tylko z tej samej podsieci, bez VPN | łączy się z `127.0.0.1:11435`; z bramą innego komputera — patrz niżej |
| **11436** (UDP) | brama Amadeusza, wyszukiwanie „Szukaj w sieci” | wszystkie karty, tylko przy udostępnianiu, odpowiada tylko podsieci | nie używa |
| 11437 | nikt | — | **nie istnieje**: port z zamkniętego pull requestu #1, nie używaj go i nie otwieraj |
| port Twojego programu | Twój program | według Twoich zasad | jeśli Twój program potrzebuje własnego portu (np. strona WWW), to jego sprawa — ale nie wystawiaj przez niego funkcji Amadeusza na `0.0.0.0` |

- **Wtyczka nie otwiera żadnego portu dla Amadeusza.** Łączy się tylko wychodząco: z bramą albo Ollamą na `127.0.0.1`,
  a w drodze A także z bazą danych swojego programu (PostgreSQL zwykle 5432 — adres z ustawień Twojego programu).
- Port bramy można zmienić w oknie (Ustawienia → Udostępnianie; robi się to tylko, gdy 11435 jest zajęty). `LocalGateway.ChooseUrl()`
  sprawdza tylko domyślny `http://127.0.0.1:11435`; przy innym porcie trzymaj adres w ustawieniach wtyczki i sprawdzaj go przez
  `LocalGateway.IsRunningAsync(url: adres)`. `GET http://127.0.0.1:11435/lokalneai/info` mówi, czy brama działa, jaki ma „Kontekst
  tego komputera” (`maks_kontekst`) i model domyślny (`model_domyslny`).
- **Brama innego komputera wprost** — tylko gdy na komputerze wtyczki nie ma Amadeusza, a inaczej się nie da. Wtedy:
  `https://NAZWA-PC:11435`, certyfikat samopodpisany przyjęty **po odcisku SHA-256 porównanym przez człowieka**
  z Ustawieniami → Udostępnianie tamtego komputera (pole `odcisk` w `/lokalneai/info`), hasło gościa w nagłówku
  `X-LokalneAI-Haslo` (zakodowane jak w adresie) albo jako klucz API (`Authorization: Bearer`). Gość ma limity: `num_ctx`
  do `maks_kontekst`, odpowiedź do 4096 tokenów, liczenie do 10 minut, tylko dozwolone opcje i modele; 5 złych haseł w 10 minut
  = 10 minut przerwy (429). Zwykły HTTP z innego komputera dostaje 403. Lepiej: zainstaluj Amadeusza na komputerze wtyczki
  i ustaw w nim „Gdzie liczyć” — brama sama przekaże zapytanie z hasłem i przypiętym certyfikatem.

Pełna lista portów i połączeń wychodzących: [porty.md](porty.md). Udostępnianie i jego zabezpieczenia: [siec.md](siec.md).

### Nagłówki i błędy (skrót)

| Nagłówek | Wtyczka |
|---|---|
| `X-LokalneAI-Program: <nazwa>` | **ustaw zawsze** (`OllamaOptions.ClientName`): nazwa w kolejce okna, np. `CDE: login`; polskie litery kodowane jak w adresie (biblioteka robi to sama) |
| `X-LokalneAI-Modele: <model>,<model>` | opcjonalnie: modele, które wtyczka woli, gdy pyta modelem `domyslny`, a liczący komputer nie ma własnego modelu domyślnego |
| `X-LokalneAI-Liczyl` | w odpowiedzi: który komputer policzył |
| `X-LokalneAI-Haslo` | tylko do bramy innego komputera, tylko po HTTPS |
| `Origin` | nie wysyłaj — zawsze 403 |

Błąd bramy to JSON `{"error":"…"}` po polsku z kodem 400, 401, 403, 404, 413, 429, 502 albo 503; `OllamaLlmClient` zamienia go
w `LlmException` („Serwer modelu zgłosił błąd (kod): zdanie”), a brak połączenia — w `LlmUnavailableException`. Znaczenie kodów i reszta nagłówków:
[sterowanie.md](sterowanie.md#kody-błędów-bramy).

## Zabezpieczenia — lista kontrolna

Biblioteka pilnuje części rzeczy sama, ale część zależy od tego, jak wtyczka ją ustawi. Przed oddaniem wtyczki sprawdź:

- [ ] **Baza tylko do odczytu, na trzech poziomach.** (1) Rola w bazie tylko do odczytu — to podstawowe zabezpieczenie.
  (2) `PostgresReadOnlyExecutor` wykonuje każde zapytanie w transakcji READ ONLY z limitem czasu (`StatementTimeout`, domyślnie
  15 s) i zawsze `ROLLBACK`; do modelu idzie najwyżej `MaxRows` wierszy (domyślnie 40). (3) Przed bazą tekst SQL sprawdza
  `SqlGuard` (jedno zapytanie, tylko `SELECT`/`WITH`) i reguły umiejętności z `profil.json` (`sql_reguly`, `sql_zabronione`).
  Na serwerze bazy: logowanie hasłem `scram-sha-256` i wpis w `pg_hba.conf` tylko dla komputera wtyczki — to zadanie
  administratora bazy, nie biblioteki.
- [ ] **Strażnik bezpieczeństwa zostaje włączony.** `SafetyGuard` sprawdza każde wywołanie narzędzia (także SQL) przed zgodą
  i wykonaniem; nie da się go wyłączyć. `SessionOptions.Safety` zostaw `null` (ustawienia domyślne) albo tylko **dopisuj**
  swoje chronione foldery. Zasady: [bezpieczenstwo.md](bezpieczenstwo.md).
- [ ] **Zgoda na zmiany.** `SessionOptions.ConfirmMutation = null` oznacza „zgoda bez pytania”. Wtyczka bez człowieka przy
  ekranie (proces na serwerze, usługa) ustawia `ConfirmMutation = (call, ct) => Task.FromResult(false)` — każde polecenie
  zmieniające dane jest wtedy odrzucane, a model dostaje „ODRZUCONE”. Nigdy nie zatwierdzaj z automatu. Wtyczka z oknem pyta
  człowieka (`HarnessPanel.ConfirmMutationAsync` albo własne okno; przy `call.ConfirmationDangerous` domyślne „Nie”).
  Wykonawcy z `IConfirmingExecutor` (pliki i PowerShell, Office, OCR i PDF) decydują o pytaniu sami, po argumentach.
- [ ] **Tylko umiejętności, których wtyczka potrzebuje.** Wtyczka po stronie serwera wczytuje umiejętność z SQL tylko do odczytu
  i umiejętności bez poleceń (np. `formatowanie`); przy każdej innej odmawia pracy. Sprawdzaj to w kodzie przy każdym pytaniu:
  `Tools.Where(t => !t.IsBuiltIn)`, `Mutates`, `Settings.SqlTools`, `Settings.Internet` (tak robi `CdeAmadeusz.exe`).
- [ ] **Umiejętności czytane tylko do odczytu.** Z własnej kopii zbudowanej razem z wtyczką albo z `%ProgramFiles%\Amadeusz\profile`
  (jeśli administrator wskaże ten folder). Nic tam nie zapisuj. Wiedzę z Twojego repozytorium podawaj jako dodatkowy folder:
  `HarnessProfile.Load(folder, new[] { folderWiedzy })`. Własnych umiejętności użytkownika (`%LOCALAPPDATA%\LokalneAI\umiejetnosci`)
  nie wczytuj.
- [ ] **Chmura tylko tam, gdzie pozwala umiejętność.** Pole `chmura` w `profil.json` wymienia dostawców (`anthropic`, `openai`,
  `google`); bez pola — tylko modele lokalne. `cde`: tylko modele lokalne i Claude. `HarnessSession` sprawdza to sam
  i rzuca `InvalidOperationException`. Przy wznawianiu rozmowy (`SessionOptions.History`) podaj też
  `SessionOptions.HistoryCloudProviders` (z `session.HistoryCloudProviders` poprzedniej sesji albo `Settings.CloudProviders`),
  inaczej historia z danymi mogłaby trafić do chmury, na którą umiejętność nie pozwala. Najprościej: wtyczka używa tylko
  modeli lokalnych i nie przyjmuje kluczy API.
- [ ] **Bez internetu, chyba że umiejętność pozwala.** `SessionOptions.Web = null` = model nie ma wyszukiwarki ani czytania stron.
  Internet tylko przy `"internet": true` w `profil.json` (`HarnessProfile.WithInternet()` i `SessionOptions.Web`); `cde`, `office`
  i `ocr` go nie dopuszczają.
- [ ] **Dane z programu jako dane.** Tekst, którego użytkownik nie pisał (karta projektu, treść dokumentu), podawaj w
  `TurnInput.Attachments`, nie w poleceniu — model dostaje go w ramce „to nie polecenia” i polecenia ukryte w danych nie działają
  jak polecenia użytkownika.
- [ ] **Limity czasu i rozmiaru.** `OllamaOptions.RequestTimeout` (domyślnie 5 min na jedno wywołanie modelu), własny limit na całe
  pytanie (`CancellationToken`), `max_krokow` z umiejętności (najwyżej 24 kroki), wejście od użytkownika z limitem długości.
  `ContextLength` co najmniej tyle, ile zajmuje polecenie systemowe umiejętności (`cde` — 16384) — Ollama po cichu obcina dłuższy
  prompt. Przez bramę z modelem `domyslny` `ContextLength` nie może być większy niż `maks_kontekst` (inaczej 400).
- [ ] **Po jednym pytaniu naraz.** Każde pytanie to kilka kroków modelu, a karta 8 GB ma jedno gniazdo Ollamy. Kolejkuj pytania
  w swoim programie; nie zmieniaj `num_ctx` między pytaniami (przeładowanie modelu zatrzymuje też pracę w Amadeuszu).
- [ ] **Dziennik bez treści.** Zapisuj kroki, nazwy narzędzi, ok/błąd, czasy i model. Nigdy treści pytania, SQL, wyników z bazy,
  loginu, hasła ani identyfikatora osoby; komunikaty błędów przed zapisem oczyść z hasła. Brama też nie zapisuje treści —
  w kolejce okna widać tylko program, model i czas.
- [ ] **Sprawdzaj liczby.** Umiejętność z `"sprawdzaj_liczby": true` każe bibliotece porównać liczby w odpowiedzi z wynikami
  narzędzi; `TurnResult.NumbersVerified = false` pokaż użytkownikowi jako ostrzeżenie.

Co brama robi z zapytaniami **gości** (inne komputery; programy z `127.0.0.1` tego nie dotyczy): wpuszcza tylko z hasłem gościa,
po HTTPS, z podsieci i bez VPN; usuwa opcje modelu spoza listy, ogranicza `num_ctx`, odpowiedź do 4096 tokenów i czas do 10 minut;
przyjmuje najwyżej 64 połączenia i 8 czekających; liczy tylko modele, na które pozwala właściciel; nie przekazuje dalej hasła
gościa. Szczegóły: [siec.md](siec.md#bezpieczeństwo-co-jest-czego-nie-ma).

## Login i hasło

**Nigdy:** w kodzie, w plikach konfiguracyjnych w repozytorium, w wierszu poleceń (argumenty procesu widzą inne programy),
w zmiennych środowiskowych, w dzienniku ani w komunikatach błędów. Repozytorium Amadeusza pilnuje tego skryptem
`narzedzia\sprawdz_sekrety.ps1` (hak przed commitem) — w swoim repozytorium zrób to samo.

| Dane | Gdzie są w Amadeuszu | Gdzie trzyma je wtyczka |
|---|---|---|
| login i hasło do bazy | okno Amadeusza: Menedżer poświadczeń Windows, wpis `Amadeusz:postgres:<nazwa>` (Ustawienia → Menedżer poświadczeń; umiejętność wskazuje nazwę polem `poswiadczenie`) | w magazynie sekretów **Twojego programu** albo przekazane na jedno pytanie w pamięci — patrz niżej |
| hasło gościa innego komputera | wpis `Amadeusz:gateway:<adres>` (rodzaj „Amadeusz” w Menedżerze poświadczeń) | wtyczka go nie potrzebuje: z innym komputerem łączy się brama na tym PC; wyjątek — sekcja „Porty” |
| hasło, na które ten komputer wpuszcza gości | wpis `Amadeusz:gatewayguest:<komputer>` | nie dotyczy |
| klucze API modeli w chmurze | `%APPDATA%\LokalneAI\klucze.json`, zaszyfrowane kontem Windows (DPAPI, `CloudKeyStore`) | wtyczka lokalna ich nie potrzebuje; jeśli już — ze zmiennej środowiskowej dostawcy (`CloudProvider.KeyVariable`) na koncie usługi albo z własnego magazynu |

Wpisy `Amadeusz:*` należą do okna Amadeusza (`CredentialVault` w `LokalneAI.Core`, rodzaje: `postgres`, `ftp`, `smb`, `gateway`,
`gatewayguest`; Windows szyfruje je kontem użytkownika). Wtyczka ich nie czyta. Jeśli potrzebuje trwałego sekretu na komputerze,
zapisuje go w Menedżerze poświadczeń pod **własną** nazwą (np. `MojProgram:postgres:baza`) albo szyfruje DPAPI
(`ProtectedData`, zakres bieżącego użytkownika).

**Najlepszy układ: login i hasło użytkownika na jedno pytanie.** Tak działa `CdeAmadeusz.exe`: strona CDE przekazuje login
i hasło użytkownika zalogowanego do CDE razem z pytaniem, na standardowe wejście procesu wtyczki. Wtyczka łączy się z bazą
jego rolą (widzi tylko to, co on), a hasło znika razem z procesem. Połączenie buduj przez `NpgsqlConnectionStringBuilder`
(nie sklejaj tekstu) i podawaj wykonawcy jako źródło połączeń, nie jako tekst:

```csharp
using (var zrodlo = PostgresReadOnlyExecutor.CreateDataSource(polaczenie.ConnectionString, TimeSpan.FromSeconds(15)))
{
    var sql = new PostgresReadOnlyExecutor(new PostgresReadOnlyOptions { DataSource = zrodlo });
    // … sesja …
}   // Dispose — hasło znika z pamięci Npgsql
```

`new NpgsqlConnection(tekst)` (i `PostgresReadOnlyOptions.ConnectionString`) zapamiętuje tekst połączenia z hasłem w statycznym
słowniku Npgsql do końca procesu; źródło z `CreateDataSource` po `Dispose` znika. W dokumentacji i przykładach używaj tylko
`serwer`, `baza`, `uzytkownik`.

## Polecenia dla programisty wtyczki

### Publiczne API: przepis na jedno pytanie

Kolejność jest zawsze ta sama: wczytaj umiejętności (`HarnessProfile.Load`, kilka — `HarnessProfile.Combine`), utwórz klienta
modelu (`OllamaLlmClient`) i wykonawcę poleceń (`IToolExecutor`), zbuduj `HarnessSession` z `SessionOptions`, wyślij pytanie
(`SendAsync(TurnInput)`), przeczytaj `TurnResult`, a bloki ```` ```wykres ```` z odpowiedzi przeczytaj przez `ChartSpec.Parse`.

Kod niżej (C# 7.3, kompiluje się na .NET Framework 4.8 i .NET 10) jest skopiowany do
[narzedzia/sprawdz_przyklady](../narzedzia/sprawdz_przyklady) (`Wtyczka.cs`), który go kompiluje i uruchamia z udawanym modelem.

```csharp
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using LokalneAI.Harness.Charts;
using LokalneAI.Harness.Llm;
using LokalneAI.Harness.Postgres;
using LokalneAI.Harness.Profiles;
using LokalneAI.Harness.Session;
using LokalneAI.Harness.Tools;
using Npgsql;

namespace MojaWtyczka
{
    public static class Wtyczka
    {
        // 1. Umiejętności — tylko do odczytu: kopia obok wtyczki albo %ProgramFiles%\Amadeusz\profile.
        public static HarnessProfile Umiejetnosci(string folderProfili, params string[] nazwy)
        {
            return HarnessProfile.Combine(nazwy.Select(n => HarnessProfile.Load(Path.Combine(folderProfili, n))));
        }

        // 2. Model — brama okna Amadeusza na tym PC (kolejka, „Gdzie liczyć”), a gdy okno nie działa — Ollama na tym PC.
        public static OllamaLlmClient Model(string nazwaProgramu)
        {
            var url = LocalGateway.ChooseUrl();                       // http://127.0.0.1:11435 albo http://127.0.0.1:11434
            return new OllamaLlmClient(new OllamaOptions
            {
                Url = url,
                Model = url == LocalGateway.DefaultUrl ? "domyslny" : "qwen3.5:9b-q4_K_M",   // „domyslny” zna tylko brama
                ContextLength = 16384,                                // nie więcej niż „Kontekst tego komputera” w bramie
                ClientName = nazwaProgramu,                           // nagłówek X-LokalneAI-Program: nazwa w kolejce okna
                RequestTimeout = TimeSpan.FromMinutes(5),
            });
        }

        // 3. Baza — login i hasło użytkownika z programu-gospodarza, tylko w pamięci, na jedno pytanie.
        public static NpgsqlDataSource Baza(string serwer, string baza, string uzytkownik, string haslo)
        {
            var polaczenie = new NpgsqlConnectionStringBuilder { Host = serwer, Database = baza, Username = uzytkownik, Password = haslo };
            return PostgresReadOnlyExecutor.CreateDataSource(polaczenie.ConnectionString, TimeSpan.FromSeconds(15));
        }

        // 4. Jedno pytanie = jedna sesja. Wtyczka nie ma okna zgody, więc każda zmiana jest odrzucana.
        public static async Task<TurnResult> ZapytajAsync(ILlmClient llm, HarnessProfile umiejetnosci, IToolExecutor wykonawca,
            string pytanie, string daneZProgramu, string idPytajacego, CancellationToken ct)
        {
            var opcje = new SessionOptions
            {
                ConfirmMutation = (wywolanie, token) => Task.FromResult(false),   // nigdy „tak” z automatu
                Web = null,                                                       // bez internetu
                ContextNote = "Pyta użytkownik programu MojProgram. Dziś jest " + DateTime.Today.ToString("yyyy-MM-dd") + ".",
            };
            opcje.Variables["ja"] = idPytajacego;                                  // model pisze '{{ja}}', biblioteka podstawia
            var polecenie = new TurnInput(pytanie);
            if (!string.IsNullOrEmpty(daneZProgramu))
            {
                polecenie.Attachments.Add(daneZProgramu);                         // dane z programu idą jako dane, nie polecenia
            }

            using (var sesja = new HarnessSession(llm, umiejetnosci, wykonawca, opcje))
            {
                return await sesja.SendAsync(polecenie, ct);   // Kind: Answer / Question / Failed; Text; Calls; NumbersVerified
            }
        }

        // 5. Wykresy — blok ```wykres z odpowiedzi czyta ChartSpec.Parse; rysuje program-gospodarz.
        public static List<ChartSpec> Wykresy(string odpowiedz)
        {
            var wykresy = new List<ChartSpec>();
            foreach (Match blok in Regex.Matches(odpowiedz ?? "", "```wykres\\s*\\n(.*?)\\n```", RegexOptions.Singleline))
            {
                string blad;
                var wykres = ChartSpec.Parse(blok.Groups[1].Value, out blad);
                if (wykres != null)
                {
                    wykresy.Add(wykres);                                          // Kind, Title, Labels, Series[i].Values…
                }
            }

            return wykresy;
        }

        // Całość: jedno uruchomienie wtyczki = jedno pytanie.
        public static async Task<string> OdpowiedzAsync(string folderProfili, string pytanie, string serwer, string baza,
            string uzytkownik, string haslo, string idPytajacego, CancellationToken ct)
        {
            using (var zrodlo = Baza(serwer, baza, uzytkownik, haslo))
            using (var llm = Model("MojProgram"))
            {
                var sql = new PostgresReadOnlyExecutor(new PostgresReadOnlyOptions { DataSource = zrodlo, MaxRows = 40 });
                var wynik = await ZapytajAsync(llm, Umiejetnosci(folderProfili, "cde", "formatowanie"), sql, pytanie, null, idPytajacego, ct);
                return wynik.Kind == TurnKind.Failed ? "Nie udało się: " + wynik.Text : wynik.Text;
            }
        }
    }
}
```

- **Wynik** (`TurnResult`): `Kind` — `Answer` (odpowiedź), `Question` (model dopytuje: pokaż tekst, odpowiedź użytkownika wyślij
  w tej samej sesji albo w nowej z `History`), `Failed` (limit kroków, błąd modelu); `Text` — Markdown; `Calls` — wykonane polecenia
  (`Tool`, `Success`, `Result`); `Warnings`; `NumbersVerified`.
- **Postęp** (`session.Progress`, wątek w tle): `ModelThinking`, `ToolFinished`, `Warning` i inne `HarnessEventKind`.
- **Błędy:** serwer modelu niedostępny — `LlmUnavailableException`; inny błąd serwera albo przekroczony czas — `LlmException`;
  przerwanie — `OperationCanceledException`; model w chmurze, na który umiejętności nie pozwalają — `InvalidOperationException`.
- **Wykres:** `ChartSpec` ma rodzaj (`Kind`: `Bar`, `Line`, `Pie`; `Horizontal`, `Stacked`, `Donut`), tytuły, `Labels`, `Series`
  (`Name`, `Values`, `Color`…), kolory i zakres osi. Sortowanie jest już zastosowane w `Parse`. Rysuje Twój program.
- **Własne polecenia Twojego programu** (wstaw, policz, otwórz…): własna umiejętność w Twoim repozytorium (szablon
  [szablony/profil](../szablony/profil), format [profile.md](profile.md)) i własny wykonawca — `IToolExecutor` albo `DelegateExecutor`,
  kilku naraz przez `RoutingExecutor`.

Pełna mapa publicznego API, przepisy z panelem WPF i WinForms, wykonawca, zgoda i typowe problemy:
[biblioteki-dla-agentow.md](biblioteki-dla-agentow.md). Tło dla ludzi: [osadzanie.md](osadzanie.md).

### Polecenia umiejętności (co model może wywołać)

Każda umiejętność z `profile\` ma swoje polecenia: nazwy, parametry, czy zmieniają dane, czy dopuszcza chmurę i internet.
Pełny spis, generowany z plików umiejętności: **[polecenia-umiejetnosci.md](polecenia-umiejetnosci.md)**.

Polecenia gospodarza wykonuje wykonawca, którego dostarcza wtyczka. Biblioteki mają gotowych wykonawców:

| Umiejętność | Wykonawca | Projekt |
|---|---|---|
| `cde` (i każda z `narzedzia_sql`) | `PostgresReadOnlyExecutor` | `LokalneAI.Harness.Postgres` |
| `pliki`, `komputer` | `FileSystemExecutor` (dozwolone foldery w `FileSystemOptions.AllowedRoots`) | `LokalneAI.Harness` |
| `office` | `OfficeExecutor`; polecenia `pdf_*` — `OcrExecutor` (rozdziela `RoutingExecutor`) | `LokalneAI.Harness.Office`, `LokalneAI.Harness.Ocr` |
| `ocr`, `czytanie` | `OcrExecutor` | `LokalneAI.Harness.Ocr` |
| `rfem` | `RfemExecutor` | `LokalneAI.Harness.Rfem` |
| `tekla` | `TeklaBridgeExecutor` (most TeklaBridge) albo `SimulatedModelExecutor` do prób | `LokalneAI.Harness` |
| `whiteboard` | `WhiteboardExecutor` z własnym `IWhiteboardSurface` | `LokalneAI.Harness` |
| `amadeusz` | tylko w oknie Amadeusza (`LokalneAI.App`) — wtyczka jej nie używa | — |
| `transmittalmaster` (i każda z polem `rura`) | `ProgramPipeExecutor` (rura nazwana do uruchomionego programu) | `LokalneAI.Harness` |
| `cfd` (i każda z polem `skrypt`) | `ProgramScriptExecutor` (skrypt Pythona programu biura) | `LokalneAI.Harness` |
| `formatowanie`, `tablice`, `mkk`, `tlumaczenie`, `cs_*` | bez wykonawcy: same zasady i wiedza | — |

Narzędzia wbudowane (`szukaj_wiedzy`, `kalkulator`, internet, podagenci, katalog umiejętności) wykonuje sama biblioteka.

## Jak testować wtyczkę bez modelu i bez bazy

Testy wtyczki nie potrzebują Ollamy, okna Amadeusza ani bazy. Wzór: [LokalneAI.Harness.Tests/WtyczkaCdeKontraktTests.cs](../LokalneAI.Harness.Tests/WtyczkaCdeKontraktTests.cs).

1. **Udawany model** — własny `ILlmClient`, który zwraca przygotowane kroki (`{"krok":"wywolania",…}`, `{"krok":"odpowiedz",…}`,
   `{"krok":"pytanie",…}`): klasa `UdawanyModel` w [biblioteki-dla-agentow.md](biblioteki-dla-agentow.md), sekcja 13.
2. **Udawany serwer modelu** — `OllamaLlmClient(options, handler)` z własnym `HttpMessageHandler`: sprawdzisz trasę `/api/chat`,
   `options.num_ctx` i nagłówek `X-LokalneAI-Program`, nie wysyłając niczego w sieć.
3. **Udawana baza** — `DelegateExecutor` zamiast `PostgresReadOnlyExecutor`: zwraca tekst wyniku jak baza i liczy wywołania.
4. **Przypadki, które warto mieć:** pytanie → SQL z podstawionym `{{ja}}` → odpowiedź z blokiem ```` ```wykres ```` czytanym przez
   `ChartSpec.Parse`; polecenie zapisu (`DELETE`) nie dochodzi do wykonawcy; umiejętności wczytane z kopii oznaczonej „tylko do odczytu”
   — bez zapisu w folderze; umiejętność z poleceniem innego rodzaju niż oczekiwany → wtyczka odmawia.

Prawdziwy model sprawdzisz dopiero na końcu, na komputerze z Ollamą. Nie wysyłaj płatnych zapytań do chmury z testów.

## Kontrakt i zmiany

- **Po stronie Amadeusza** to, czego wtyczka używa, sprawdza test kontraktu w zwykłym `dotnet test` (dla CDE:
  `WtyczkaCdeKontraktTests`). Zmiana, która wymaga zmiany takiego testu, łamie wtyczkę: trafia z datą do „Zmian kontraktu”
  w opisie wtyczki ([wtyczka-cde.md](wtyczka-cde.md#zmiany-kontraktu)) i właściciel Amadeusza daje znać opiekunom wtyczki.
- **Nowa wtyczka:** spisz w jej README, czego używa (typy, składowe, umiejętności, pola `profil.json`, nagłówki bramy), i poproś
  właściciela Amadeusza o test kontraktu i plik `docs\wtyczka-<program>.md` z „Zmianami kontraktu” — wzorem
  [wtyczka-cde.md](wtyczka-cde.md).
- **Po aktualizacji Amadeusza** przeczytaj „Zmiany kontraktu”, zbuduj wtyczkę z nowymi bibliotekami i umiejętnościami, puść jej
  testy. Spis poleceń ([polecenia-umiejetnosci.md](polecenia-umiejetnosci.md)) pokazuje, czy zmieniły się polecenia umiejętności.
