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
 │   użytkownika CDE              │ profil cde, SQL tylko do odczytu     │
 │                                ├──► baza CDE (login i hasło z pytania)│
 │                                └──► brama :11435 ──► Ollama / inny PC │
 └───────────────────────────────────────────────────────────────────────┘
```

Obsługa CDE jest częścią okna Amadeusza, jak brama. Nie jest osobnym programem ani wtyczką. Zamknięcie okna zamyka wejście.

## Jak włączyć na serwerze

1. Na serwerze działa okno Amadeusza (wystarczy zminimalizowane) i Ollama z modelem lokalnym.
2. *Ustawienia → Obsługa CDE*: zaznacz **Przyjmuj pytania ze strony CDE na tym komputerze**. Port zostaw **11437**,
   chyba że jest zajęty.
3. *Model do obsługi CDE*: „ten sam co w oknie” albo konkretny model lokalny. Gdy w oknie wybrany jest model w chmurze,
   obsługa CDE i tak liczy lokalnie: modelem domyślnym biura (Bielik 11B), a gdy go nie ma — zwraca błąd 503.
4. Po stronie CDE ustaw `CDE_AMADEUSZ_URL=http://127.0.0.1:11437`.

Stan sekcji pokazuje „Działa na 127.0.0.1:11437”, liczbę obsłużonych pytań i czas ostatniego. Niżej jest lista
ostatnich pytań: czas, pytający, model, wynik, czas trwania. Treści pytań i odpowiedzi tam nie ma.
Zmiana przełącznika, portu albo modelu działa od razu, bez ponownego uruchamiania okna.

Gdzie liczy model, decyduje okno (*Ustawienia → Gdzie liczyć*). Pytania z CDE czekają w tej samej kolejce co czat,
widać je jako „CDE: <pytający>”. Strona CDE o tym nie wie.

## Co wolno, czego nie

| Zasada | Jak |
|---|---|
| tylko ten komputer | gniazdo słucha na `127.0.0.1` (nie na wszystkich kartach z filtrem adresów). Z sieci portu nie widać, okno zapory się nie pojawia. Przełącznik „udostępniaj” bramy go nie dotyczy |
| bez przeglądarek | zapytanie z nagłówkiem `Origin` dostaje 403; nagłówek `Host` musi być `127.0.0.1`, `localhost` albo `[::1]` (ochrona przed podmianą DNS) |
| tylko programy | każde zapytanie musi mieć nagłówek `X-LokalneAI-Program` (np. `CDE`), a POST — `Content-Type: application/json` |
| tylko umiejętność `cde` | profil `cde` z folderu profili programu, wczytywany przy każdym pytaniu. Profil z poleceniem zmieniającym dane albo z poleceniem innym niż SQL jest odrzucany (500). Umiejętności działające na komputerze (`pliki`, `komputer`, `office`, `tekla`) — nigdy |
| tylko odczyt bazy | `PostgresReadOnlyExecutor`: transakcja READ ONLY, limit czasu zapytania, zawsze ROLLBACK, strażnik `SqlGuard` i lista zabronionych relacji profilu. Zgoda na zmiany zawsze „nie” |
| bez własnych uprawnień | Amadeusz łączy się loginem i hasłem użytkownika zalogowanego do CDE, przysłanymi w pytaniu. Ma dokładnie te prawa, co ten użytkownik |
| tylko model lokalny | model z listy komputera, który liczy (Ollama przez bramę okna). Model w chmurze i modele „-cloud” Ollamy — nigdy, nawet gdy są wybrane w oknie. Internet dla modelu wyłączony |
| bez pamięci | rozmowa jest bezstanowa: historia wraca w odpowiedzi, a CDE odsyła ją z następnym pytaniem. Połączenia z bazą bez puli, więc po pytaniu nie zostaje otwarte połączenie z hasłem |
| bez śladów | hasło, treść pytania, SQL, wyniki i identyfikator osoby nie trafiają do ustawień, `historia.jsonl`, `bledy.log`, zdarzeń bramy ani konsoli. Błąd wewnętrzny zwraca tylko typ wyjątku. Komunikat bazy może mieć login i adres serwera, hasła — nigdy |
| limity | najwyżej 4 pytania naraz (429), limit czasu pytania 300 s, najwyżej 900 s (504), ciało zapytania do 256 KB |

Hasło idzie zwykłym HTTP, dlatego strona CDE odmawia adresu innego niż pętla zwrotna, a Amadeusz nie słucha w sieci.

## Kontrakt HTTP (wersja 1)

Adres: `http://127.0.0.1:11437`. Odpowiedzi to JSON w UTF-8.

### `GET /lokalneai/cde/info`

```json
{"program": "LokalneAI", "usluga": "cde", "wersja": "0.1.0", "port": 11437,
 "model": "qwen3.5:9b-q4_K_M", "umiejetnosci": ["cde"], "w_toku": 0, "limit_rownoleglych": 4}
```

`model` to model, którym liczy pytanie bez pola `model` (z sekcji albo z okna). `wersja` to wersja programu okna.

### `POST /lokalneai/cde/pytanie`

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
  1–65535, pozostałe pola to niepusty tekst.
- `osoba`: wartość zmiennej `{{ja}}` w SQL modelu. Brak, `null` albo same zera: Amadeusz podstawia
  `00000000-0000-0000-0000-000000000000` i dopisuje modelowi, że pytający nie ma osoby w bazie. Pytania o „moje
  godziny” dają wtedy odpowiedź „brak danych”. Inna wartość niż UUID — 400.
- `historia`: nieobowiązkowa. Wiadomości `user` i `assistant` tej rozmowy, najwyżej 20, razem do 20 000 znaków.
- `model`: nieobowiązkowy, tylko model lokalny z listy komputera, który liczy. Brak — model z sekcji „Obsługa CDE”,
  a gdy tam „ten sam co w oknie” — model okna (jeśli lokalny).
- `pytajacy`: nieobowiązkowy, etykieta do kolejki („CDE: login”) i podglądu, najwyżej 60 znaków.
- `limit_czasu_s`: nieobowiązkowy, domyślnie 300, najwyżej 900. Liczy się od przyjęcia pytania, razem z czekaniem
  w kolejce.

Inne pola są pomijane.

Odpowiedź `200`:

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
  z tej odpowiedzi) albo `blad` (model nie dał rady, np. limit kroków; `tekst` mówi po polsku, co się stało).
- `liczby_sprawdzone`: czy liczby z odpowiedzi są w wynikach z bazy. `null`, gdy to nie odpowiedź albo w odpowiedzi
  nie ma żadnej liczby. Strażnik liczb pomija liczby całkowite 0–31 (dni, miesiące, „2 projekty”).
- `wywolania`: co model wykonał, **bez danych z wyników**. Dla `zapytanie_sql`: `cel`, `sql` (z `{{ja}}` zamiast
  identyfikatora osoby), `wiersze` (liczba wierszy, przy uciętym wyniku — ile pokazano modelowi) i `blad` (komunikat
  błędu, najwyżej 500 znaków). Dla narzędzi wbudowanych (`kalkulator`, `szukaj_wiedzy`) `cel`, `sql` i `wiersze` są `null`.
- `historia`: historia wejściowa i ta wymiana: pytanie i `tekst` odpowiedzi, bez wyników narzędzi. Gdy przekroczyłaby
  20 wiadomości albo 20 000 znaków, najstarsze wiadomości odpadają, więc zawsze da się ją odesłać.
- `liczyl`: komputer, który liczył (ten albo wybrany w „Gdzie liczyć”). `tokeny_*` to suma wszystkich kroków modelu
  w tej turze.

Błędy mają zawsze postać `{"blad": "<zdanie po polsku dla człowieka>", "kod": "<kod>"}`:

| HTTP | `kod` | Kiedy |
|---|---|---|
| 400 | `zle_zapytanie` | brak pola, zły typ, za długie pytanie albo historia, zły `Content-Type`, za duże ciało, nieznany model albo model w chmurze |
| 403 | `zabronione` | nagłówek `Origin`, brak `X-LokalneAI-Program`, obcy nagłówek `Host` |
| 404 | `nie_ma` | inna ścieżka albo metoda |
| 422 | `baza_odmowa` | nie udało się połączyć z bazą tymi poświadczeniami; sprawdzane **przed** modelem (`SELECT current_user` w READ ONLY). Komunikat rozróżnia złe hasło, rolę bez logowania, brak bazy albo praw i serwer, który nie odpowiada. Bez hasła |
| 429 | `zajete` | za dużo pytań naraz |
| 503 | `model_niedostepny` | Ollama, brama albo komputer liczący nie odpowiada; brak modelu do obsługi CDE |
| 504 | `limit_czasu` | przekroczony `limit_czasu_s` |
| 500 | `blad_wewnetrzny` | reszta, bez szczegółów (np. brak profilu `cde`) |

Kolejność sprawdzeń: nagłówki (403), ścieżka (404), treść zapytania (400), limit równoległych (429), model (400 albo 503),
baza (422), model liczy (200, 503, 504). Gdy CDE się rozłączy, Amadeusz przerywa pytanie i zwalnia miejsce w kolejce.

### Próba `curl`

Na serwerze, w PowerShellu (dane bazy są przykładem):

```powershell
curl.exe -s -H "X-LokalneAI-Program: CDE" http://127.0.0.1:11437/lokalneai/cde/info
'{"pytanie":"Ile projektów jest w fazie R?","polaczenie":{"host":"serwer","port":5432,"baza":"cde","uzytkownik":"login","haslo":"WPISZ"},"pytajacy":"proba"}' |
  Set-Content -Encoding utf8 $env:TEMP\pytanie.json
curl.exe -s -H "X-LokalneAI-Program: CDE" -H "Content-Type: application/json" --data-binary "@$env:TEMP\pytanie.json" http://127.0.0.1:11437/lokalneai/cde/pytanie
Remove-Item $env:TEMP\pytanie.json
```

Plik z hasłem usuń od razu po próbie. Bez nagłówka `X-LokalneAI-Program` albo z `-H "Origin: http://x"` wejście
odpowiada 403.

## Kontrola bez klikania

Do prób i nocnego testu ze stroną CDE, bez ruszania ustawień użytkownika i bez okna zapory:

```powershell
.\LokalneAI.App\bin\Debug\net10.0-windows\LokalneAI.exe --cde 11447 --czas 3600 --wynik C:\proba\wynik `
    --model qwen3.5:9b-q4_K_M --ustawienia C:\proba\ustawienia.json --klucze C:\proba\klucze.json
```

- Okno otwiera się poza ekranem i włącza wejście CDE na porcie z `--cde` (tylko `127.0.0.1`). Brama kontroli bierze
  wolny port, więc nie zajmuje portu otwartego okna (11435), a liczy w Ollamie tego komputera.
- Zaraz po starcie zapisuje `cde.json` w folderze `--wynik`: `adres` (null = wejście nie wystartowało, wtedy kod
  wyjścia 1), `stan`, `brama`, `pid`. Na końcu dopisuje `obsluzone` i zrzut okna `okno.png`.
- Czeka na pytania przez `--czas` sekund, a bez `--czas` — do zabicia procesu (`taskkill /PID <pid>`).
- `--ustawienia` i `--klucze` wskazują pliki próby (mogą nie istnieć). Kontrola i tak niczego nie zapisuje do ustawień.

Kod: `LokalneAI.Gateway\CdeServer.cs` (wejście, kontrakt, sesja), `CdeQuestion.cs` (sprawdzanie zapytania),
`CdeBackend.cs` (brama okna i PostgreSQL), `CdeService.cs` (ustawienia, połączenie, zdarzenia); okno —
`LokalneAI.App\CdeServiceViewModel.cs`. Testy bez Ollamy i bazy: `LokalneAI.Core.Tests\CdeServerTests.cs`.

## Gdy coś nie działa

| Objaw | Co sprawdzić |
|---|---|
| „Obsługa CDE nie wystartowała na porcie 11437” | port zajęty przez inny program; zmień port w sekcji i w `CDE_AMADEUSZ_URL` |
| 403 przy każdym pytaniu | brak nagłówka `X-LokalneAI-Program`, adres inny niż `127.0.0.1` albo pytanie z przeglądarki |
| 422 „złe hasło albo rola bez hasła” | hasło użytkownika CDE do bazy; rola musi mieć hasło i prawo logowania |
| 422 „nie wpuszcza użytkownika” | rola bez `LOGIN` albo brak wpisu w `pg_hba.conf` dla serwera z CDE |
| 422 „serwer bazy … nie odpowiada” | adres i port bazy, czy PostgreSQL działa, zapora serwera bazy |
| 503 „nie ma modelu” | wybierz w sekcji model, który ma komputer liczący; pobiera go właściciel w Ollamie |
| 503 „w oknie wybrany jest model w chmurze” | wybierz w sekcji model lokalny |
| 504 | model długo liczy albo czeka w kolejce; dłuższy `limit_czasu_s`, mocniejszy komputer w „Gdzie liczyć” |
