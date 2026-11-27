# Obsługa CDE: pytania ze strony CDE do Amadeusza

Czytelnik: administrator serwera, na którym działa strona CDE, i programista strony CDE.

Strona CDE (program w Pythonie) ma okienko „Pytanie do agenta”. Gdy stoi jako serwer z logowaniem, pytanie może trafić
do Amadeusza na **tym samym komputerze**. Odpowiada prawdziwy harness Amadeusza z umiejętnością `cde`: SQL tylko do
odczytu, strażnicy zapytań, sprawdzanie liczb. Odpowiedź wraca na stronę.

```
 serwer (jeden komputer)
 ┌───────────────────────────────────────────────────────────────────────┐
 │ strona CDE (Python)            okno Amadeusza                         │
 │   pytanie + login i hasło  ──► wejście CDE :11437 (tylko 127.0.0.1)   │
 │   (szyfrowane kluczem          │ profil cde, SQL tylko do odczytu     │
 │    parowania)                  ├──► baza CDE (login i hasło z pytania)│
 │                                └──► brama :11435 ──► Ollama / inny PC │
 └───────────────────────────────────────────────────────────────────────┘
```

Obsługa CDE jest częścią okna Amadeusza, jak brama. Nie jest osobnym programem ani wtyczką. Zamknięcie okna zamyka wejście
i przerywa trwające pytania.

## Jak włączyć na serwerze

1. Na serwerze działa okno Amadeusza (wystarczy zminimalizowane) i Ollama z modelem lokalnym.
2. *Ustawienia → Obsługa CDE*: zaznacz **Przyjmuj pytania ze strony CDE na tym komputerze**. Port zostaw **11437**,
   chyba że jest zajęty. Portu bramy (11435) okno nie przyjmie.
3. Przy pierwszym włączeniu powstaje **klucz parowania**. Kliknij **Kopiuj** i wklej go na serwerze CDE do
   `CDE_AMADEUSZ_KLUCZ` (plik `.env`). Bez niego strona CDE nie zapyta Amadeusza.
4. *Model do obsługi CDE*: „ten sam co w oknie” albo konkretny model lokalny. Gdy w oknie wybrany jest model w chmurze,
   obsługa CDE i tak liczy lokalnie: modelem domyślnym biura (Bielik 11B), a gdy go nie ma — zwraca błąd 503.
5. Po stronie CDE ustaw `CDE_AMADEUSZ_URL=http://127.0.0.1:11437`.
6. **Baza:** w `pg_hba.conf` serwera bazy wpis dla komputera z Amadeuszem musi mieć metodę **`scram-sha-256`** —
   nie `trust`, `sspi`, `gss` ani `cert`. Przy tamtych metodach baza nie sprawdza hasła pytającego, więc Amadeusz
   mógłby wejść jako inny użytkownik, niż ten, kto pyta.

Stan sekcji pokazuje „Działa na 127.0.0.1:11437”, liczbę obsłużonych pytań i czas ostatniego. Niżej jest ostatni błąd
modelu albo bramy z przyczyną (np. „komputer liczący przyjmuje kontekst do 8192”) i lista ostatnich pytań: czas,
pytający, model, wynik, czas trwania. Treści pytań i odpowiedzi tam nie ma. Zmiana przełącznika, portu, modelu albo
klucza działa od razu, bez ponownego uruchamiania okna. Zły port zatrzymuje wejście, a stan mówi dlaczego.

**Wygeneruj nowy** (z potwierdzeniem) unieważnia stary klucz od razu. Potem wklej nowy na serwerze CDE. Klucz jest
zaszyfrowany kontem Windows w `%APPDATA%\LokalneAI\klucze.json`, jak klucze API. Nie ma go w ustawieniach, dziennikach
ani odpowiedziach HTTP.

## Gdzie liczy model

Gdzie liczy model, decyduje okno (*Ustawienia → Gdzie liczyć*). Pytania z CDE czekają w tej samej kolejce co czat,
widać je jako „CDE: <pytający>”. Strona CDE o tym nie wie.

**Gdy „Gdzie liczyć” wskazuje inny komputer albo lista ma zaznaczone zapasowe komputery** (brama liczy na wolnym, gdy
główny jest zajęty), pytania i wyniki z bazy (np. godziny pytającego) mogą iść do tamtych komputerów po sieci biura —
szyfrowanym połączeniem (HTTPS z przypiętym odciskiem certyfikatu i hasłem gościa, [siec.md](siec.md)). Właściciel tamtego
komputera widzi w swojej kolejce etykietę „CDE: login”. To świadomy wybór właściciela serwera, ale trzeba o nim wiedzieć —
sekcja „Obsługa CDE” wymienia te komputery. Tamte komputery muszą przyjmować od innych kontekst **co najmniej 16384**
(*Udostępnianie → Największy kontekst dla innych*). Inaczej każde pytanie skończy się błędem 503, a przyczyna pojawi się
w sekcji „Obsługa CDE”.

## Co wolno, czego nie

| Zasada | Jak |
|---|---|
| tylko ten komputer | gniazdo słucha na `127.0.0.1` (nie na wszystkich kartach z filtrem adresów). Konfiguracja z `appsettings.json` i zmiennych środowiskowych nie może dołożyć adresu; gdy nasłuch nie jest tylko na `127.0.0.1`, wejście się zatrzymuje. Z sieci portu nie widać, okno zapory się nie pojawia. Przełącznik „udostępniaj” bramy go nie dotyczy |
| tylko sparowany program | z wejścia korzysta tylko ten, kto zna klucz parowania. W wersji 1 kontraktu mógł to być każdy proces i każdy użytkownik zalogowany na tym komputerze; a gdy Amadeusz był wyłączony, obcy proces mógł zająć port i odebrać hasło. Teraz strona CDE sprawdza podpis Amadeusza, zanim cokolwiek wyśle, a treść pytania i odpowiedzi jest szyfrowana |
| bez przeglądarek | zapytanie z nagłówkiem `Origin` dostaje 403; nagłówek `Host` musi być `127.0.0.1`, `localhost` albo `[::1]` (ochrona przed podmianą DNS) |
| tylko programy | każde zapytanie musi mieć nagłówek `X-LokalneAI-Program` (np. `CDE`), a POST — `Content-Type: application/json` |
| tylko umiejętność `cde` | profil `profile\cde` z instalatora (`%ProgramFiles%\Amadeusz\profile\cde`, tylko do odczytu; przy pracy z repozytorium — `profile\cde` repozytorium, `SkillLocations`), wczytywany przy każdym pytaniu. Nigdy własna umiejętność `cde` użytkownika (`%LOCALAPPDATA%\LokalneAI\umiejetnosci`) ani jego wiedza do niej (`%LOCALAPPDATA%\LokalneAI\wiedza\cde`); umiejętność wyłączona przez policjanta od gita — błąd 500. Profil z poleceniem zmieniającym dane, z poleceniem innym niż SQL albo z internetem jest odrzucany (500). Umiejętności działające na komputerze (`pliki`, `komputer`, `office`, `tekla`) — nigdy |
| tylko odczyt bazy | `PostgresReadOnlyExecutor`: transakcja READ ONLY, limit czasu zapytania, zawsze ROLLBACK, strażnik `SqlGuard` i lista zabronionych relacji profilu. Każde wywołanie przechodzi też przez strażnika bezpieczeństwa sesji (`SafetyGuard`, [bezpieczenstwo.md](bezpieczenstwo.md)) — bez dziennika blokad, bo argumenty to SQL. Zgoda na zmiany i na „zawsze pytaj” zawsze „nie”. Historia z CDE idzie tylko do modelu lokalnego (`HistoryCloudProviders` puste) |
| bez własnych uprawnień | Amadeusz łączy się loginem i hasłem użytkownika zalogowanego do CDE, przysłanymi w pytaniu. Ma dokładnie te prawa, co ten użytkownik (o ile `pg_hba.conf` wymaga hasła — punkt 6 wyżej). Pole `host` musi być jednym serwerem: bez przecinków, ukośników i spacji |
| tylko model lokalny | model z listy komputera, który liczy (Ollama przez bramę okna). Model w chmurze i modele „-cloud” Ollamy — nigdy, nawet gdy są wybrane w oknie; gdy ustawienia okna kierują liczenie poza sieć biura, wejście odpowiada 503, zanim połączy się z bazą. Internet dla modelu wyłączony |
| bez pamięci | rozmowa jest bezstanowa: historia wraca w odpowiedzi, a CDE odsyła ją z następnym pytaniem. Z bazą program łączy się przez źródło połączeń zbudowane na jedno pytanie i zwalniane po nim, więc po pytaniu hasło nie zostaje w żadnej strukturze programu (zwykłe `new NpgsqlConnection(tekst)` zostawiłoby je w statycznym słowniku Npgsql do końca procesu — pilnuje tego test). Kopie w pamięci zarządzanej znikają przy odśmiecaniu; bufory z treścią program zeruje sam, na ile się da |
| bez śladów | hasło, treść pytania, SQL, wyniki i identyfikator osoby nie trafiają do ustawień, `historia.jsonl`, `bledy.log`, zdarzeń bramy ani konsoli. Błąd wewnętrzny zwraca tylko typ wyjątku. Komunikat bazy może mieć login i adres serwera, hasła — nigdy |
| limity | najwyżej 4 pytania naraz (429), limit czasu pytania 300 s, najwyżej 900 s (504), ciało zapytania do 256 KB |

## Kontrakt HTTP (wersja 2)

Adres: `http://127.0.0.1:11437`. Odpowiedzi to JSON w UTF-8. Treść pytania i odpowiedzi po odszyfrowaniu jest taka
sama jak w wersji 1; zmienia się tylko sposób przesłania.

### Klucz parowania i przebieg

- **Klucz** `K`: 32 losowe bajty, zapis tekstowy base64url bez dopełnienia (43 znaki). `HMAC` = HMAC-SHA256, teksty
  w UTF-8. `nc` i `ns` to wyzwania: 32 znaki szesnastkowe małymi literami (serwer przyjmuje `nc` o długości 32–64, `[0-9a-f]`).

1. CDE → `GET /lokalneai/cde/info?wyzwanie=<nc>` (z nagłówkiem `X-LokalneAI-Program`).
2. Amadeusz → `200` z polami opisu (niżej) i dodatkowo `"wyzwanie": "<ns>"` (ważne **60 s**, **jednorazowe**, serwer
   pamięta najwyżej 256 naraz — najstarsze wypadają) oraz `"podpis": hex(HMAC(K, "LokalneAI-CDE-2|serwer|" + nc + "|" + ns))`.
3. CDE sprawdza podpis w stałym czasie. Zły albo brak — nic nie wysyła.
4. Obie strony liczą klucz sesji `Ks = HMAC(K, "LokalneAI-CDE-2|sesja|" + nc + "|" + ns)` (32 bajty).
5. CDE → `POST /lokalneai/cde/pytanie` z nagłówkami `X-LokalneAI-Program`, `Content-Type: application/json`,
   **`X-LokalneAI-Wyzwanie: <ns>`** i ciałem `{"szyfr": "<base64>"}`.
6. Amadeusz: brak nagłówka, `ns` nieznane, zużyte albo przeterminowane, albo treść nie daje się odszyfrować → **403
   `zabronione`** jawnym JSON-em, bez żadnej pracy (bez listy modeli, bazy i modelu). Każda próba zużywa `ns`, także nieudana.
7. Po odszyfrowaniu **każda** odpowiedź (200 i błędy 400, 422, 429, 503, 504, 500) ma właściwy kod HTTP i ciało
   `{"szyfr": "<base64>"}`. Jawnym JSON-em `{"blad","kod"}` wracają tylko błędy sprzed odszyfrowania: 403, 404 i 400
   (zły `Content-Type`, za duże ciało, brak pola `szyfr`).

**Szyfrogram:** `base64` (standardowe, z dopełnieniem) z bajtów `n` (12 losowych) ‖ szyfrogram ‖ znacznik (16 bajtów),
AES-256-GCM kluczem `Ks`. Dane dodatkowe (AAD): `pytanie` dla zapytania, `odpowiedz` dla odpowiedzi. Tekst jawny to
JSON z opisu niżej, w UTF-8.

**Wektor testowy** (obie strony mają na niego test; w Amadeuszu `CdeServerTests.Parowanie_WektorTestowyZKontraktu`):

```
K (bajty)        = 00 01 02 … 1f
klucz (tekst)    = AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8
nc               = 00112233445566778899aabbccddeeff
ns               = ffeeddccbbaa99887766554433221100
podpis           = 39bcac476e469a8391edc241a7f63b4407c75baa8744c2f11056bf6d6a89689f
Ks (hex)         = c3278d19ba2724981d1f0459a1698cea0ac0c11d8e6e9abc7e04a50616eed24d
n (hex)          = 6465666768696a6b6c6d6e6f
tekst jawny      = {"pytanie":"Ile projektów jest w fazie R?"}      (UTF-8, bez spacji)
AAD              = pytanie
szyfr (base64)   = ZGVmZ2hpamtsbW5vbspQmOifvAgnqjhlcQ9BB/99Mzh2bPbOASrjXNYYPlVewWfTLeyuP/Q0Jrkmzjlza+dFlkKHnlG3fCvM
```

### `GET /lokalneai/cde/info`

```json
{"program": "LokalneAI", "usluga": "cde", "wersja": "0.1.0", "kontrakt": 2, "port": 11437,
 "model": "qwen3.5:9b-q4_K_M", "umiejetnosci": ["cde"], "w_toku": 0, "limit_rownoleglych": 4}
```

- `model`: model, którym obsługa naprawdę policzy pytanie bez pola `model` (sprawdzony z listą modeli komputera, który
  liczy); `null`, gdy nie ma czym liczyć albo komputer liczący nie odpowiada.
- `wersja`: wersja programu okna.
- Z parametrem `?wyzwanie=<nc>` dochodzą `wyzwanie` i `podpis`. Złe `nc` → 400 `zle_zapytanie`; okno bez klucza → 403.

### `POST /lokalneai/cde/pytanie` — treść po odszyfrowaniu

```json
{
  "pytanie": "Ile godzin przepracowałem w 2025 roku?",
  "polaczenie": {"host": "serwer", "port": 5432, "baza": "cde", "uzytkownik": "login", "haslo": "…"},
  "osoba": "uuid osoby pytającego (people.person.id) albo null",
  "historia": [{"rola": "user", "tresc": "…"}, {"rola": "assistant", "tresc": "…"}],
  "model": "qwen3.5:9b-q4_K_M",
  "pytajacy": "login (etykieta do kolejki i podglądu)",
  "limit_czasu_s": 300
}
```

- **Wymagane:** `pytanie` (1–4000 znaków po obcięciu spacji) i `polaczenie` z pięcioma polami. `port` jest liczbą
  1–65535, pozostałe pola to niepusty tekst. `host` to jeden serwer: bez `,`, `/`, `\` i białych znaków (lista hostów
  i gniazda są odrzucane).
- `osoba`: wartość zmiennej `{{ja}}` w SQL modelu. Brak, `null` albo same zera: Amadeusz podstawia
  `00000000-0000-0000-0000-000000000000` i dopisuje modelowi, że pytający nie ma osoby w bazie. Pytania o „moje
  godziny” dają wtedy odpowiedź „brak danych”. Inna wartość niż UUID — 400.
- `historia`: nieobowiązkowa. Wiadomości `user` i `assistant` tej rozmowy, najwyżej 20, razem do 20 000 znaków.
- `model`: nieobowiązkowy, tylko model lokalny z listy komputera, który liczy. Brak — model z sekcji „Obsługa CDE”,
  a gdy tam „ten sam co w oknie” — model okna (jeśli lokalny).
- `pytajacy`: nieobowiązkowy, etykieta do kolejki („CDE: login”) i podglądu, najwyżej 60 znaków.
- `limit_czasu_s`: nieobowiązkowy, domyślnie 300, najwyżej 900. Liczy się od odszyfrowania pytania, razem z czekaniem
  w kolejce.

Inne pola są pomijane.

Odpowiedź `200` (po odszyfrowaniu):

```json
{
  "rodzaj": "odpowiedz",
  "tekst": "W 2025 roku przepracowałeś … h.",
  "liczby_sprawdzone": true,
  "ostrzezenia": [],
  "wywolania": [{"narzedzie": "zapytanie_sql", "ok": true, "cel": "…", "sql": "SELECT …", "wiersze": 1, "blad": null}],
  "historia": [{"rola": "user", "tresc": "…"}, {"rola": "assistant", "tresc": "…"}],
  "model": "qwen3.5:9b-q4_K_M", "liczyl": "PC-SERWER", "czas_s": 14.2, "tokeny_wejscie": 6100, "tokeny_wyjscie": 180
}
```

- `rodzaj`: `odpowiedz` (gotowa odpowiedź), `pytanie` (model dopytuje — następne pytanie wysyłasz z `historia`
  z tej odpowiedzi) albo `blad` (model nie dał rady: limit kroków, pusta odpowiedź; `tekst` mówi po polsku, co się stało).
- `liczby_sprawdzone` — liczone tylko z tej tury:
  - `null`: to nie odpowiedź albo w odpowiedzi nie ma żadnej liczby;
  - `false`: w tej turze nie było ani jednego udanego zapytania SQL, albo któraś liczba odpowiedzi nie występuje
    w wynikach wywołań tej tury ani w treści bieżącego pytania;
  - `true`: było udane zapytanie SQL, a każda liczba odpowiedzi jest w wynikach wywołań tej tury albo w treści
    bieżącego pytania (np. numer projektu, rok).
  Liczby z `historia` się nie liczą. Porównanie jak w strażniku liczb: liczby całkowite 0–31 są pomijane (dni, miesiące,
  „2 projekty”), a liczba z odpowiedzi jest zaokrąglana do jej miejsc po przecinku.
- `wywolania`: co model wykonał, **bez danych z wyników**. Dla `zapytanie_sql`: `cel`, `sql` (zawsze z `{{ja}}` zamiast
  identyfikatora osoby, także zerowego), `wiersze` (liczba wierszy ze stopki wyniku; przy uciętym wyniku — ile pokazano
  modelowi) i `blad` (komunikat błędu, najwyżej 500 znaków, bez hasła). Dla narzędzi wbudowanych (`kalkulator`,
  `szukaj_wiedzy`) `cel`, `sql` i `wiersze` są `null`.
- `historia`: historia wejściowa i ta wymiana: pytanie i `tekst` odpowiedzi, bez wyników narzędzi. Gdy przekroczyłaby
  20 wiadomości albo 20 000 znaków, najstarsze wiadomości odpadają, więc zawsze da się ją odesłać.
- `liczyl`: komputer główny z „Gdzie liczyć” (ten albo inny); `null`, gdy brama okna nie działa (wtedy okno nie wie,
  kto liczy). Gdy brama policzyła na wolnym zapasowym komputerze, `liczyl` nadal podaje główny — kto naprawdę liczył,
  widać w kolejce okna („na <komputer>”). `tokeny_*` to suma wszystkich kroków modelu w tej turze.

Błędy mają postać `{"blad": "<zdanie po polsku dla człowieka>", "kod": "<kod>"}` — po odszyfrowaniu pytania zaszyfrowaną:

| HTTP | `kod` | Kiedy | Szyfrowane |
|---|---|---|---|
| 400 | `zle_zapytanie` | zły `Content-Type`, za duże ciało, brak pola `szyfr`, złe `wyzwanie` w `/info` | nie |
| 400 | `zle_zapytanie` | brak pola, zły typ, za długie pytanie albo historia, zły `host`, nieznany model albo model w chmurze | tak |
| 403 | `zabronione` | nagłówek `Origin`, brak `X-LokalneAI-Program`, obcy `Host`, brak/złe/zużyte/przeterminowane wyzwanie, nie da się odszyfrować, okno bez klucza | nie |
| 404 | `nie_ma` | inna ścieżka albo metoda | nie |
| 422 | `baza_odmowa` | nie udało się połączyć z bazą tymi poświadczeniami; sprawdzane **przed** modelem (`SELECT current_user` w READ ONLY). Komunikat rozróżnia złe hasło, rolę bez logowania, brak bazy albo praw. Bez hasła | tak |
| 503 | `baza_niedostepna` | serwer bazy nie odpowiada (adres, sieć, wyłączony, zimny start) — po jednym ponowieniu; sprawdzane **przed** modelem. Osobny kod, żeby CDE nie kazało pytającemu zmieniać hasła, gdy baza tylko chwilowo milczy | tak |
| 429 | `zajete` | za dużo pytań naraz | tak |
| 503 | `model_niedostepny` | Ollama, brama albo komputer liczący nie odpowiada albo odrzuca zapytanie (np. za duży kontekst); brak modelu do obsługi CDE; ustawienia okna kierują liczenie poza sieć biura (sprawdzane przed bazą); wejście wyłączone w trakcie pytania | tak |
| 504 | `limit_czasu` | przekroczony `limit_czasu_s` | tak |
| 500 | `blad_wewnetrzny` | reszta, bez szczegółów (np. brak umiejętności `cde` w instalacji albo wyłączona przez policjanta od gita) | tak |

Kolejność sprawdzeń: nagłówki (403), ścieżka (404), `Content-Type` i ciało (400 jawnie), wyzwanie i odszyfrowanie
(403), treść pytania (400), limit równoległych (429), model (400 albo 503), komputer liczący w sieci biura (503), baza
(422), model liczy (200, 503, 504). Gdy CDE się rozłączy, Amadeusz przerywa pytanie i zwalnia miejsce w kolejce.

### Próba ręczna

Szyfrowania nie da się zrobić samym `curl`. Opis wejścia działa bez klucza:

```powershell
curl.exe -s -H "X-LokalneAI-Program: CDE" http://127.0.0.1:11437/lokalneai/cde/info
curl.exe -s -H "X-LokalneAI-Program: CDE" "http://127.0.0.1:11437/lokalneai/cde/info?wyzwanie=00112233445566778899aabbccddeeff"
```

Pytanie zadaje strona CDE albo krótki skrypt w Pythonie z biblioteką `cryptography` (`AESGCM`, `hmac`), według
przebiegu wyżej. Bez nagłówka `X-LokalneAI-Program` albo z `-H "Origin: http://x"` wejście odpowiada 403.

## Kontrola bez klikania

Do prób i nocnego testu ze stroną CDE, bez ruszania ustawień użytkownika i bez okna zapory:

```powershell
.\LokalneAI.App\bin\Debug\net10.0-windows\LokalneAI.exe --cde 11447 --klucz-cde <klucz> --czas 3600 --wynik C:\proba\wynik `
    --model qwen3.5:9b-q4_K_M --ustawienia C:\proba\ustawienia.json --klucze C:\proba\klucze.json
```

- Okno otwiera się poza ekranem i włącza wejście CDE na porcie z `--cde` (tylko `127.0.0.1`; `0` = dowolny wolny port,
  adres jest w `cde.json`). Brama kontroli bierze wolny port, więc nie zajmuje portu otwartego okna (11435), a liczy
  w Ollamie tego komputera.
- `--klucz-cde`: klucz parowania tylko na to uruchomienie (ten sam wpisz po stronie CDE w `CDE_AMADEUSZ_KLUCZ`). Bez
  niego kontrola używa klucza zapisanego w `--klucze`; kontrola nigdy nie tworzy ani nie zapisuje klucza.
- Zaraz po starcie zapisuje `cde.json` w folderze `--wynik`: `adres` (`null` = wejście nie wystartowało, wtedy kod
  wyjścia 1: zły port, np. `--cde abc`, port zajęty albo brak klucza), `stan`, `brama`, `pid`, oraz `okno.png`
  z rozwiniętą sekcją „Obsługa CDE”. Klucza w tych plikach nie ma.
- Czeka na pytania przez `--czas` sekund, a bez `--czas` — do zabicia procesu (`taskkill /PID <pid>`). Na końcu dopisuje
  `obsluzone` i odświeża `okno.png`.
- `--ustawienia` i `--klucze` wskazują pliki próby (mogą nie istnieć). Kontrola i tak niczego nie zapisuje.

Kod: `LokalneAI.Gateway\CdeServer.cs` (wejście, kontrakt, sesja), `CdePairing.cs` (klucz, podpis, szyfrowanie,
wyzwania), `CdeQuestion.cs` (sprawdzanie pytania), `CdeBackend.cs` (brama okna i PostgreSQL), `CdeService.cs`
(ustawienia, połączenie, zdarzenia); okno — `LokalneAI.App\CdeServiceViewModel.cs`. Testy bez Ollamy i bazy:
`LokalneAI.Core.Tests\CdeServerTests.cs`.

## Gdy coś nie działa

| Objaw | Co sprawdzić |
|---|---|
| „Obsługa CDE nie wystartowała na porcie 11437” | port zajęty przez inny program; zmień port w sekcji i w `CDE_AMADEUSZ_URL` |
| CDE: „to nie jest sparowany Amadeusz” albo 403 przy każdym pytaniu | różne klucze po obu stronach — skopiuj klucz z sekcji do `CDE_AMADEUSZ_KLUCZ` i uruchom stronę CDE ponownie; po „Wygeneruj nowy” trzeba to zrobić zawsze |
| 403 bez klucza w tle | brak nagłówka `X-LokalneAI-Program`, adres inny niż `127.0.0.1` albo pytanie z przeglądarki |
| 422 „złe hasło albo rola bez hasła” | hasło użytkownika CDE do bazy; rola musi mieć hasło i prawo logowania |
| 422 „nie wpuszcza użytkownika” | rola bez `LOGIN` albo brak wpisu w `pg_hba.conf` dla serwera z CDE |
| 422 „serwer bazy … nie odpowiada” | adres i port bazy, czy PostgreSQL działa, zapora serwera bazy |
| 503 „nie ma modelu” | wybierz w sekcji model, który ma komputer liczący; pobiera go właściciel w Ollamie |
| 503 „w oknie wybrany jest model w chmurze” | wybierz w sekcji model lokalny |
| 503 z przyczyną „kontekst do …” | komputer liczący (Gdzie liczyć) przyjmuje za mały kontekst; jego właściciel ustawia co najmniej 16384 |
| 504 | model długo liczy albo czeka w kolejce; dłuższy `limit_czasu_s`, mocniejszy komputer w „Gdzie liczyć” |
