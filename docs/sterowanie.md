# Jak sterować Amadeuszem i podpinać go do innych narzędzi

Instrukcja dla agentów AI (Claude Code, Cursor, Codex, lokalny model z umiejętnością `amadeusz`) i dla ludzi, którzy
podpinają Amadeusza do swoich programów. Porty i zapora: [porty.md](porty.md). Brama i kolejka: [siec.md](siec.md).
Osadzanie biblioteki w programie .NET: [biblioteki-dla-agentow.md](biblioteki-dla-agentow.md).

## Najpierw pięć faktów

1. **Amadeusz to cztery części:** okno `LokalneAI.exe` (skrót „Amadeusz”), **brama HTTP** w oknie
   (`http://127.0.0.1:11435`), **Ollama** z modelami (`http://127.0.0.1:11434`) i **umiejętności** w folderze `profile\`.
2. **Brama mówi API Ollamy i API zgodnym z OpenAI.** Każdy program, który umie rozmawiać z Ollamą, zadziała z Amadeuszem
   po zmianie portu z 11434 na 11435. Zyskuje kolejkę, liczenie na innych komputerach („Gdzie liczyć”), model „domyślny”
   i liczniki tokenów.
3. **Okna nie da się klikać przez API.** Zakładki Czat i Code obsługuje człowiek. Agent steruje Amadeuszem na cztery
   sposoby: zapytaniami HTTP do bramy, uruchomieniem kontrolnym `--autotest`, biblioteką .NET i plikami umiejętności.
4. **Jedna kopia programu na użytkownika.** Drugie uruchomienie pokazuje okno działającej kopii i się kończy.
   Wyjątek: uruchomienie kontrolne (`--autotest`) działa obok, z własną bramą na wolnym porcie.
5. **Zamknięcie okna (×) chowa je do zasobnika.** Brama działa, dopóki program działa. Wyłącza go dopiero
   „Zakończ Amadeusza” w menu ikony.

## Zasady dla agenta (obowiązują zawsze)

To zasady dla agenta, który steruje Amadeuszem z zewnątrz. Model wewnątrz Amadeusza (zakładka Code, Czat, podagenci) ma własne,
twarde granice w kodzie — strażnik bezpieczeństwa blokuje m.in. zmianę samego Amadeusza, uruchamianie go, furtki sieciowe
i sekrety, także za zgodą użytkownika: [bezpieczenstwo.md](bezpieczenstwo.md).

| Nie rób | Dlaczego / zamiast |
|---|---|
| `POST /api/pull`, `/api/delete`, `/api/create`, `/api/copy`, `/api/push` (także wprost w Ollamie) | pobranie na istniejącym modelu go aktualizuje i zmienia szablon; brama i tak zwraca 404. Stan sprawdzaj przez `GET /api/tags` i `/api/ps` |
| edycja `%APPDATA%\LokalneAI\ustawienia.json`, gdy program działa | okno zapisuje cały plik przy każdej zmianie i nadpisze Twoją. Zakończ program (zasobnik → Zakończ Amadeusza), zmień, uruchom |
| czytanie `klucze.json` i wpisów `Amadeusz:*` w Menedżerze poświadczeń | klucze API i hasła; program sam je odczytuje |
| włączanie udostępniania, „Otwórz port w zaporze…”, `FirewallSetup` | zmienia zaporę i otwiera port w sieci — tylko na prośbę użytkownika; do prób `--udostepnij` |
| „Tak” w oknie odcisku certyfikatu innego komputera, wpisywanie `confirmedFingerprint` albo `gatewayPins` | odcisk porównuje użytkownik z ekranem tamtego komputera — tylko to chroni przed podstawionym komputerem |
| `OLLAMA_HOST` inny niż 127.0.0.1 / localhost | Ollama byłaby dostępna w sieci z pominięciem hasła i szyfrowania; okno ostrzega i nie udostępnia |
| płatne zapytania do modeli w chmurze | tylko za zgodą użytkownika |
| skanowanie dysku `A:` (dane budowy) i zapis do folderu `exchange` mostu Tekli | dane budowy i skrypt na otwartym modelu Tekli |
| wysyłanie na cudzy komputer pytań o dane osobowe (godziny z CDE) | połączenie jest szyfrowane, ale komputer, który liczy, widzi treść zapytania |

## Czy Amadeusz działa

```powershell
Invoke-RestMethod http://127.0.0.1:11435/lokalneai/info
```

Odpowiedź na `127.0.0.1` (przykład z jednego komputera):

```json
{"program":"LokalneAI","komputer":"PC-ODS12","wersja":"0.9.0","port":11435,"udostepnia":true,
 "karta":"NVIDIA GeForce RTX 4060 (8 GB)","temperatura":37,"liczy":1,"czeka":0,"maks_kontekst":16384,
 "szyfrowanie":true,"odcisk":"3F2A9C01…","haslo":true,"pamiec_karty_gb":8,"tokeny_na_s":41.5,"gniazda":1,
 "liczy_od_s":12,"model_domyslny":"qwen3.5:9b","modele":null,"wczytane":["qwen3.5:9b-q4_K_M"]}
```

| Pole | Znaczenie |
|---|---|
| `komputer` | nazwa Windows tego PC |
| `udostepnia` | czy przyjmuje zapytania innych komputerów |
| `karta`, `temperatura`, `pamiec_karty_gb` | karta graficzna, jej temperatura w °C (brak = nie da się odczytać) i pamięć karty w GB (z opisu karty) |
| `liczy`, `czeka`, `liczy_od_s` | ile zapytań teraz liczy, ile czeka w kolejce, od ilu sekund liczy najstarsze z liczonych (0 = nic nie liczy) |
| `gniazda` | ile zapytań naraz liczy Ollama tego komputera (Ustawienia → Udostępnianie → Gniazda; brama starszej wersji = 1) |
| `maks_kontekst` | „Kontekst tego komputera”: największy `num_ctx`, jaki przyjmie od innych komputerów, i stały kontekst modelu „domyślny” |
| `szyfrowanie`, `odcisk`, `haslo` | inne komputery łączą się przez HTTPS (TLS 1.2/1.3); odcisk SHA-256 certyfikatu bramy (gość porównuje go i potwierdza, zanim wyśle zapytanie albo hasło); wpuszcza tylko z hasłem gościa |
| `model_domyslny` | „Model domyślny” tego komputera, którym liczy zapytania z modelem `domyslny`; `null` = dobiera z listy pytającego |
| `modele` | modele, które wolno liczyć innym komputerom; `null` = wszystkie |
| `wczytane` | modele teraz w pamięci karty |
| `tokeny_na_s` | zmierzona szybkość pisania modelu (średnia z ostatnich odpowiedzi); `null` = jeszcze nic nie liczył |

`model_domyslny`, `modele`, `wczytane` i `tokeny_na_s` brama podaje tylko na `127.0.0.1` i innym komputerom z dobrym
hasłem gościa. Komputer z podsieci bez hasła i odpowiedź na „Szukaj w sieci” (UDP 11436) mają w nich `null` — reszta pól
jest widoczna bez hasła (decyzja z 2026-11-26). Gdy zapytanie o opis niesie hasło gościa, odpowiedź ma nagłówek
`X-LokalneAI-Gosc`: `1` = hasło przyjęte, `0` = złe albo przerwa po złych hasłach; złe hasło liczy się do przerwy
(5 złych w 10 minut).

Brak odpowiedzi znaczy, że program nie działa, port jest inny (Ustawienia → Udostępnianie) albo bramę ma inne okno.
Sama Ollama: `Invoke-RestMethod http://127.0.0.1:11434/api/version`.

Uruchomienie: skrót „Amadeusz”, po instalacji `%LOCALAPPDATA%\Programs\LokalneAI\LokalneAI.exe`, w repozytorium
`Amadeusz.exe` albo `LokalneAI.App\bin\Debug\net10.0-windows\LokalneAI.exe`.

## Zapytania przez bramę (HTTP)

### Trasy

| Trasa | Rodzaj | Uwagi |
|---|---|---|
| `GET /lokalneai/info` | opis bramy | pola wyżej |
| `GET /api/tags`, `GET /api/ps`, `GET /api/version`, `POST /api/show`, `GET /v1/models` | odczyt | zawsze od komputera głównego z „Gdzie liczyć” (także gdy zapytanie liczy zapasowy); gdy właściciel ograniczył modele dla innych, gość widzi na listach tylko dozwolone, a `/api/show` innego modelu dostaje 403 |
| `POST /api/chat`, `POST /api/generate` | liczenie, API Ollamy | strumień NDJSON albo `"stream": false`; `options.num_ctx`, `keep_alive`, `think`, `format` działają; model `domyslny` — niżej |
| `POST /api/embed`, `POST /api/embeddings` | liczenie | wektory do wyszukiwania (RAG) |
| `POST /v1/chat/completions`, `/v1/completions`, `/v1/embeddings` | liczenie, API OpenAI | SSE przy `"stream": true`; klucz API dowolny, niepusty |
| każda inna | — | **404**: brama przepuszcza tylko liczenie i odczyt |

Wszystkie zapytania liczące stają w jednej kolejce. Zapytania z tego PC mają pierwszeństwo przed zapytaniami innych
komputerów. Brama nie zapisuje treści. Gdy na liście „Gdzie liczyć” jest kilka zaznaczonych komputerów, zapytanie z tego
PC może policzyć wolny komputer zamiast głównego zajętego długim zadaniem
([siec.md](siec.md#który-komputer-liczy-główny-albo-wolny-zapasowy)); kto policzył, mówi nagłówek odpowiedzi
`X-LokalneAI-Liczyl`. Nazwy pól najwyższego poziomu w zapytaniu liczącym muszą być bez wielkich liter i bez znaków
spoza ASCII (`model`, `messages`, `options`, `keep_alive`), a każde pole — także w `options` — może wystąpić raz; inaczej
400 (Ollama dopasowuje pola bez względu na wielkość liter i przy powtórzeniu bierze ostatnie, więc limity bramy dałyby się
obejść). Zapytanie z **innego komputera** brama dodatkowo przycina: w `options` zostają tylko `temperature`, `top_p`,
`top_k`, `min_p`, `repeat_penalty`, `repeat_last_n`, `presence_penalty`, `frequency_penalty`, `seed`, `stop`, `num_ctx` (do
`maks_kontekst`) i `num_predict` (najwyżej 4096; brak, 0 i wartość ujemna = 4096), a w API zgodnym z OpenAI `max_tokens`
(i `max_completion_tokens`) najwyżej 4096; liczenie trwa najwyżej 10 minut. Programy z tego PC (`127.0.0.1`) tych limitów nie mają.

### Model `domyslny`

Model `domyslny` (także `domyślny`) znaczy „model domyślny komputera, który liczy”. Brama tamtego komputera wstawia
jego „Model domyślny” (Ustawienia → Udostępnianie, pole `model_domyslny` w `/lokalneai/info`) i w API Ollamy (`/api/…`)
ustawia `options.num_ctx` na jego `maks_kontekst` — Ollama nie przeładowuje modelu przy zmianie pytającego. Większy
`num_ctx` w zapytaniu = 400. Komputer bez modelu domyślnego bierze pierwszy zainstalowany model z nagłówka
`X-LokalneAI-Modele` (nazwy od najlepszej, rozdzielone przecinkami, zakodowane jak w adresie; `qwen3.5:9b` pasuje też do
`qwen3.5:9b-q4_K_M` — luźne porównanie jest tylko tu), a bez niego model już wczytany. Model wpisany wprost działa jak
dotąd: dokładnie ta nazwa z Ollamy (równoważne jest tylko `:latest`), dowolny kontekst do limitu.

```powershell
$body = @{ model = "domyslny"; stream = $false; think = $false
    messages = @(@{ role = "user"; content = "Stolica Polski? Jedno słowo." }) } | ConvertTo-Json -Depth 5
$r = Invoke-WebRequest http://127.0.0.1:11435/api/chat -Method Post -ContentType "application/json; charset=utf-8" `
    -Headers @{ "X-LokalneAI-Program" = "PowerShell"; "X-LokalneAI-Modele" = "qwen3.5%3A9b" } `
    -Body ([Text.Encoding]::UTF8.GetBytes($body)) -UseBasicParsing
$r.Headers["X-LokalneAI-Liczyl"]                      # komputer, który policzył
(($r.Content | ConvertFrom-Json).model)               # model, który liczył, np. qwen3.5:9b-q4_K_M
```

### Nagłówki

| Nagłówek | Kto ustawia | Po co |
|---|---|---|
| `X-LokalneAI-Program: <nazwa>` | Twój program (zalecane) | nazwa w kolejce i w zdarzeniach, np. `Tekla`, `Skrypt raportu`; polskie litery kodowane jak w adresie (`%C5%82`) |
| `X-LokalneAI-Komputer: <nazwa PC>` | brama przy „Gdzie liczyć”, zakładka Code przy podagentach | nazwa pytającego komputera w kolejce i licznikach tokenów innego PC (bez niego — adres IP) |
| `X-LokalneAI-Przekazane: 1` | brama przekazująca zapytanie, zakładka Code przy podagentach na „Ten komputer” | „licz tutaj, nie przekazuj dalej” — liczy karta tego PC, bez komputera głównego i zapasowych z „Gdzie liczyć” |
| `X-LokalneAI-Modele: <model>,<model>` | okno (Code: `"modele"` zaznaczonych umiejętności i `qwen3.5:9b`; Czat: `qwen3.5:9b`), Twój program | modele, które pytający woli, od najlepszego (najwyżej 8, zakodowane jak w adresie); brama komputera, który liczy, używa ich tylko dla modelu `domyslny`, gdy nie ma własnego modelu domyślnego; brama przekazująca wysyła je dalej |
| `X-LokalneAI-Liczyl: <komputer>` | brama, w odpowiedzi | nazwa komputera, który policzył zapytanie (zakodowana jak w adresie) — przy kilku komputerach w „Gdzie liczyć” nie zawsze główny |
| `X-LokalneAI-Gosc: 1` / `0` | brama innego komputera, w odpowiedzi na `/lokalneai/info` z hasłem gościa | `1` = hasło przyjęte (opis ze szczegółami), `0` = złe albo przerwa po złych hasłach (opis podstawowy) |
| `Origin` | przeglądarka | **zawsze 403**: strona internetowa nie użyje modelu; brama jest dla programów, nie dla JavaScriptu w przeglądarce |
| `X-LokalneAI-Haslo: <hasło>` | brama i zakładka Code przy „Gdzie liczyć” i podagentach | hasło gościa komputera, który liczy (zakodowane jak w adresie); tylko po HTTPS; brama-gospodarz nie przekazuje go dalej |
| `Authorization` | klient OpenAI | z tego PC (`127.0.0.1`) idzie dalej do Ollamy bez sprawdzania; z innego komputera `Bearer <hasło gościa>` (klucz API = hasło) albo `Basic` (login dowolny) zastępuje `X-LokalneAI-Haslo` i nie idzie dalej |

### PowerShell (sprawdzone na żywo)

```powershell
$body = @{
    model = "qwen3.5:4b-q4_K_M"; stream = $false; think = $false; keep_alive = "5m"
    options = @{ num_ctx = 8192 }
    messages = @(@{ role = "user"; content = "Stolica Polski? Jedno słowo." })
} | ConvertTo-Json -Depth 5
$r = Invoke-RestMethod http://127.0.0.1:11435/api/chat -Method Post -ContentType "application/json; charset=utf-8" `
    -Headers @{ "X-LokalneAI-Program" = "PowerShell" } -Body ([Text.Encoding]::UTF8.GetBytes($body))
$r.message.content          # Warszawa
$r.prompt_eval_count        # tokeny przeczytane (cały prompt)
$r.eval_count               # tokeny napisane
```

`-Body` jako bajty UTF-8, bo Windows PowerShell 5.1 inaczej psuje polskie litery.

### curl i Python (bez dodatkowych paczek)

```powershell
curl.exe -s http://127.0.0.1:11435/api/chat -H "X-LokalneAI-Program: curl" -d '{\"model\":\"qwen3.5:4b-q4_K_M\",\"stream\":false,\"think\":false,\"messages\":[{\"role\":\"user\",\"content\":\"2+2?\"}]}'
```

```python
import json, urllib.request
req = urllib.request.Request("http://127.0.0.1:11435/api/chat",
    data=json.dumps({"model": "qwen3.5:4b-q4_K_M", "stream": False, "think": False,
                     "options": {"num_ctx": 8192},
                     "messages": [{"role": "user", "content": "Stolica Polski?"}]}).encode("utf-8"),
    headers={"Content-Type": "application/json", "X-LokalneAI-Program": "Python"})
print(json.load(urllib.request.urlopen(req))["message"]["content"])
```

### API zgodne z OpenAI

```python
from openai import OpenAI          # pip install openai
client = OpenAI(base_url="http://127.0.0.1:11435/v1", api_key="ollama",
                default_headers={"X-LokalneAI-Program": "Mój skrypt"})
r = client.chat.completions.create(model="qwen3.5:4b-q4_K_M", reasoning_effort="none",
                                   messages=[{"role": "user", "content": "Stolica Niemiec?"}])
print(r.choices[0].message.content, r.usage)
```

Dwie pułapki API OpenAI, obie sprawdzone na żywo:

- **Myślenie.** Qwen3.5 (i inne modele z myśleniem) bez `reasoning_effort: "none"` wydaje tokeny na „myślenie”.
  Przy małym `max_tokens` treść wraca **pusta**. W API Ollamy to samo robi `"think": false`.
- **Kontekst.** API OpenAI nie ma `num_ctx`, więc Ollama bierze swój domyślny kontekst (na tym PC 4096 tokenów,
  zmienna `OLLAMA_CONTEXT_LENGTH`). **Dłuższy prompt Ollama obcina po cichu.** Do długich promptów używaj
  `/api/chat` z `options.num_ctx`.

### Kody błędów bramy

Treść błędu to zawsze JSON `{"error":"…"}` po polsku.

| Kod | Kiedy |
|---|---|
| 400 | zapytanie nie jest obiektem JSON; nazwa pola z wielką literą albo znakiem spoza ASCII, pole podwójnie (także w `options`); inny komputer chce kontekstu większego niż `maks_kontekst`; model `domyslny` z `num_ctx` większym niż `maks_kontekst`; komputer, który liczy, nie ma modelu domyślnego ani żadnego modelu z `X-LokalneAI-Modele` (albo jego model domyślny nie jest zainstalowany); inny komputer prosi o model spoza „Modeli, które wolno liczyć innym komputerom” |
| 401 | inny komputer bez hasła gościa albo ze złym (nagłówek `WWW-Authenticate: Bearer`) |
| 403 | nagłówek `Origin` (przeglądarka); komputer nie udostępnia albo nie ma hasła dla gości; pytający spoza podsieci; inny komputer zwykłym HTTP zamiast HTTPS; model `…-cloud` (chmura Ollamy jest wyłączona); gość pyta `/api/show` o model spoza dozwolonych |
| 404 | trasa spoza listy (pobieranie, usuwanie, tworzenie modeli) |
| 413 | zapytanie większe niż 16 MB |
| 502 | brak połączenia z Ollamą albo z bramą innego komputera (treść mówi, co sprawdzić) |
| 429 | 5 złych haseł gościa z jednego adresu w 10 minut — 10 minut przerwy |
| 503 | kolejka innych komputerów pełna (8 czekających); właściciel odrzucił albo przerwał zapytanie; zapytanie innego komputera liczyło się dłużej niż 10 minut (limit czasu dla gości) |

## Podpinanie innych narzędzi

| Narzędzie | Co ustawić |
|---|---|
| program z polem „adres Ollamy” / „Ollama base URL” (np. Open WebUI: `OLLAMA_BASE_URL`, Continue w VS Code: `apiBase` dostawcy `ollama`) | `http://127.0.0.1:11435` |
| biblioteka `ollama` w Pythonie | `ollama.Client(host="http://127.0.0.1:11435", headers={"X-LokalneAI-Program": "…"})` |
| LangChain | `ChatOllama(base_url="http://127.0.0.1:11435", model="…")` |
| klient OpenAI (SDK, aplikacje z polem „OpenAI-compatible base URL”) | `http://127.0.0.1:11435/v1`, klucz dowolny niepusty (np. `ollama`) |
| program .NET | `OllamaLlmClient` z `LocalGateway.ChooseUrl()` ([biblioteki-dla-agentow.md](biblioteki-dla-agentow.md)) |
| inny komputer w biurze | najprościej przez bramę tego PC („Gdzie liczyć”) — program dalej łączy się z `http://127.0.0.1:11435`. Wprost: `https://NAZWA-PC:11435` (certyfikat samopodpisany — program musi go przyjąć, najlepiej po odcisku z `/lokalneai/info` porównanym z Ustawieniami tamtego PC) z hasłem gościa w `X-LokalneAI-Haslo` albo jako klucz API (`Authorization: Bearer`); tamten PC musi udostępniać i być w tej samej podsieci |

Czego się nie da:

- **Pobieranie modelu z narzędzia** (przycisk „Pull” w Open WebUI itp.) dostaje 404. Model pobiera się w Ollamie na
  komputerze, który liczy (`ollama pull <tag>` albo instalator Amadeusza).
- **Aplikacja w przeglądarce, która woła model z JavaScriptu**, dostaje 403. Działają tylko programy i serwery, które wołają
  bramę po swojej stronie.
- **Klienci API Anthropic** (Claude Code, `/v1/messages`): brama nie ma tej trasy (404). Nowa trasa to zmiana
  w `GatewayServer.Routes` (zasada 9 w [AGENTS.md](../AGENTS.md)).
- **Wywołania narzędzi przez API OpenAI** przechodzą do Ollamy bez zmian. Czy działają, zależy od modelu, nie od bramy.

Nazwy modeli bierz dokładnie z `GET /api/tags` (np. `qwen3.5:9b-q4_K_M`,
`SpeakLeash/bielik-11b-v3.0-instruct:Q4_K_M`) albo użyj `domyslny`. Lista to modele komputera głównego z „Gdzie liczyć”.
Zapytanie z nazwą wprost może policzyć zapasowy komputer tylko wtedy, gdy ma dokładnie ten model; inaczej czeka na
głównego.

## Kontrola bez klikania (`--autotest`)

Uruchomienie kontrolne otwiera okno poza ekranem, bez fokusu, robi zadanie, zapisuje zrzut i wynik, po czym się zamyka.
Nie zapisuje ustawień, historii, kluczy ani liczników tokenów użytkownika. Działa obok otwartego okna, z własną bramą
na wolnym porcie. Tak agent może **zadać polecenie umiejętności** (zakładka Code) i przeczytać wynik.

```powershell
$exe = "$env:LOCALAPPDATA\Programs\LokalneAI\LokalneAI.exe"     # albo LokalneAI.App\bin\Debug\net10.0-windows\LokalneAI.exe
& $exe --autotest "jaki Wy ma IPE 200?" --harness tablice --model qwen3.5:9b-q4_K_M --wynik C:\Temp\amadeusz | Out-Null
Get-Content C:\Temp\amadeusz\harness.json -Encoding UTF8
```

`| Out-Null` w PowerShellu czeka na koniec programu okienkowego. Kod wyjścia jest w `$LASTEXITCODE`.

| Przełącznik | Znaczenie |
|---|---|
| `--autotest "<pytanie>"` | pytanie do Czatu; kilka pytań rozdziela `\|\|`; `-` = sam zrzut okna po starcie |
| `--wynik <folder>` | gdzie zapisać wyniki (domyślnie `%TEMP%\LokalneAI-autotest`) |
| `--harness <umiejętność>[+<umiejętność>…]` | zamiast Czatu: zakładka Code z tymi umiejętnościami, np. `tekla+pliki`; polecenia z `--autotest` po kolei (rozdziela `\|\|`) |
| `--model <tag>` | model (nazwa z `/api/tags`) |
| `--url <adres>` | inny adres Ollamy |
| `--foldery "C:\a;C:\b"` | dozwolone foldery umiejętności `pliki`, `komputer`, `office`, `ocr`, `rfem`; bez tego pusty `%TEMP%\LokalneAI_kontrola` (kontrola sama zatwierdza zwykłe zmiany! „zawsze pytaj” strażnika — instalacje, rejestr, zamykanie programów — odrzuca) |
| `--rozmowy <folder>` | zapisuj rozmowy Code jak w oknie, w `<folder>\.amadeusz\` |
| `--polaczenie <plik.json>`, `--ja <person_id>` | baza dla umiejętności `cde` (tylko odczyt) |
| `--zakladka czat\|code\|whiteboard\|ustawienia\|kolejka` | zakładka na zrzucie; `kolejka` = Ustawienia z rozwiniętą kolejką i licznikami tokenów; `--rozwin` = `ustawienia`; `whiteboard` = kontrola tablicy (niżej) |
| `--cel <komputer>[,<komputer>…]` | licz na innym komputerze (tylko to uruchomienie; HTTPS, odciski certyfikatów tylko w pamięci). Kilka adresów po przecinku: pierwszy to komputer główny, pozostałe — zapasowe na to uruchomienie (wolny liczy zamiast zajętego głównego). Brama kontroli nie sięga do komputerów z ustawień użytkownika i nie bierze „tego komputera” jako zapasowego |
| `--udostepnij` | brama przyjmuje „inne komputery”, ale tylko na `127.0.0.1`: HTTPS na porcie `--port` + 1 (przy wolnym porcie — dowolny; próba bez otwierania portu w sieci) |
| `--haslo <hasło>` | hasło gościa w kontroli, tylko w pamięci: na tej bramie (z `--udostepnij`) i do bram z `--cel` (to samo dla wszystkich); bez niego `--udostepnij` losuje hasło |
| `--port <n>` | port bramy kontroli |
| `--ustawienia <plik>`, `--klucze <plik>` | ustawienia i klucze API z innych plików |
| `--cde <port> --klucz-cde <klucz> [--czas <s>]` | kontrola obsługi CDE: wejście CDE na tym porcie (tylko `127.0.0.1`, `0` = dowolny wolny) z kluczem parowania tylko na to uruchomienie; `cde.json` (adres, stan, liczba pytań — bez treści i klucza) i `okno.png` z sekcją „Obsługa CDE”; czeka na pytania do zabicia procesu albo `--czas` sekund. Bez `--cde` kontrola nie włącza wejścia CDE, nawet gdy jest włączone w ustawieniach ([obsluga-cde.md](obsluga-cde.md#kontrola-bez-klikania)) |

Polecenia specjalne w `--autotest` przy `--harness` (wpisywane jak polecenia, rozdzielane `||`):

| Polecenie | Co robi |
|---|---|
| `#tokeny` | włącza „Pokaż tokeny i czasy” (liczby w polu `metryki` wpisów) |
| `#profil:<Nazwa>` | wybiera profil (zestaw umiejętności) z listy, np. `#profil:Biuro` |
| `#wznow` | otwiera najnowszą rozmowę z `--rozmowy` i pisze dalej |
| `#zgoda` | nie zatwierdza sam: robi zrzut pytania o zgodę (`zgoda.png`) i klika „Tak” |
| `#lista` | zrzut listy umiejętności (`umiejetnosci.png`) |
| `#zrodla` | zrzut okna „Źródła wiedzy” (`zrodla.png`) |

Przy Czacie (bez `--harness`) `#ikona` zapisuje podgląd ikony w zasobniku (`ikona.png`).

Przy `--zakladka whiteboard` (tablica) polecenia z `--autotest` idą po kolei przez „Zatwierdź”, a specjalne to:

| Polecenie | Co robi |
|---|---|
| `#demo` | kładzie przykładowy szkic użytkownika: belka z podporami, strzałka z siłą, odręczna pętla piórem, dwa teksty |
| `#obraz:<plik.png>` | szkic z `#demo` i obraz z pliku obok (jak wklejony; OCR w tle) |
| `#capture` | sprawdza Capture: ramka 360×240 w lewym górnym rogu ekranu na chwilę, zrzut jej wnętrza na tablicę |

```powershell
& $exe --autotest "#demo||zaznacz, gdzie jest największy moment" --zakladka whiteboard --model gemma4:12b --wynik C:\Temp\tablica | Out-Null
```

| Plik wyniku | Zawartość |
|---|---|
| `okno.png`, `lista.png` | zrzut okna i rozwiniętej listy modeli (Czat) |
| `wynik.json` | Czat: `pytanie`, `odpowiedz`, `statystyki`, `blad`, `tokenyNaSekunde`, `udzialGpu`, `ollama`, `karta`, `liczy`, `model`, `modele`, `kolejka`, `brama`, `gdzie`, `baner`, `status`, `umiejetnosci` (lista; własne z dopiskiem „(własna)”), `policjant` (`znaleziska` — ścieżki plików gita w folderach Amadeusza, `wylaczone` — umiejętności przez to niewczytane, `uwagi`; w kontroli okienka ostrzeżenia nie ma) |
| `harness.png` | zrzut zakładki Code |
| `harness.json` | Code: `profil`, `policjant` (ścieżki plików gita, zwykle pusta lista), `liczy`, `kontekst`, `rozmowa`, `wpisy[]` z polami `rodzaj` (User, Call, Answer, Question, Warning, Error, Info, Confirm, Step, Agent), `tekst`, `szczegoly`, `ok`, `metryki` |
| `whiteboard.png`, `tablica.png` | zrzut zakładki Whiteboard i sama tablica (obie warstwy), jak dla modelu |
| `whiteboard.json` | tablica: `opis` (to, co model dostaje z poleceniem), `rysunkiAmadeusza`, `wpisy[]` jak w `harness.json` |
| `wyjatek.txt` | gdy program się wysypał |

Kody wyjścia: **0** — odpowiedź, **1** — błąd w odpowiedzi (Czat) albo wpis `Error` (Code), **2** — wyjątek kontroli
(opis w `wyjatek.txt`), **3** — nieoczekiwany błąd okna (opis w `%LOCALAPPDATA%\LokalneAI\bledy.log`).

## Pliki i ustawienia

| Plik | Zawartość | Agent |
|---|---|---|
| `%APPDATA%\LokalneAI\ustawienia.json` | ustawienia okna (JSON, nazwy pól camelCase) | czytaj; zmieniaj tylko przy wyłączonym programie |
| `%APPDATA%\LokalneAI\tokeny.json` | liczniki tokenów bramy (Ustawienia → Kolejka) | czytaj |
| `%APPDATA%\LokalneAI\klucze.json` | klucze API (zaszyfrowane kontem Windows) | nie ruszaj |
| `<folder grupy>\.amadeusz\*.json` | rozmowy zakładki Code (grupa „Niezgrupowane”: `Dokumenty\Amadeusz`) | czytaj |
| `Dokumenty\Amadeusz\Czat\` | rozmowy Czatu | czytaj |
| `%LOCALAPPDATA%\LokalneAI\historia.jsonl` | pytania i odpowiedzi Czatu ze statystykami, JSON w linii | czytaj |
| `%LOCALAPPDATA%\LokalneAI\bledy.log` | nieoczekiwane błędy programu | czytaj przy kłopotach |
| `%LOCALAPPDATA%\LokalneAI\bezpieczenstwo.log` | polecenia modelu zablokowane przez strażnika (JSON w linii) — [bezpieczenstwo.md](bezpieczenstwo.md) | czytaj |
| `<folder programu>\profile\<umiejętność>\` | umiejętności | dodawaj obok, nie kasuj |

Najczęściej potrzebne pola `ustawienia.json`:

| Pole | Znaczenie |
|---|---|
| `ollamaUrl` | adres Ollamy (domyślnie `http://127.0.0.1:11434`) |
| `model`, `modelProvider` | wybrany model (`domyslny` = model „domyślny”); `modelProvider` pusty = Ollama, inaczej `anthropic` / `openai` / `google` |
| `defaultModelMigrated` | jednorazowe przełączenie na model „domyślny” po aktualizacji z 2026-11-26 już zrobione |
| `contextLength` | kontekst czatu |
| `codeContextLength` | kontekst zakładki Code (lista „Kontekst” nad rozmową): 8192, 16384, 32768 albo 0 = jak w Czacie, ale co najmniej 16384 |
| `codeSkillSearch` | pole „Szukaj brakujących umiejętności” w zakładce Code (domyślnie `false`) |
| `computeOn`, `computeOnName` | komputer główny z „Gdzie liczyć”: adres jego bramy i nazwa; `null` = ten komputer |
| `agentMachines` | inne komputery z listy „Gdzie liczyć”: `address`, `name`, `enabled` (pole „licz”: zapasowy dla głównego i komputer dla podagentów), `confirmedFingerprint` (odcisk certyfikatu potwierdzony przez użytkownika; bez niego `enabled` jest zawsze `false`) |
| `machinesConfirmationMigrated` | jednorazowe przeniesienie z 0.9.0 już zrobione: wiersz z odciskiem w `gatewayPins` liczy się jako potwierdzony |
| `agentsUseThisComputer` | „Ten komputer” zaznaczony na liście (liczy zamiast zajętego głównego i dla podagentów) |
| `shareOnLan`, `gatewayPort`, `maxContextForOthers` | udostępnianie, port bramy, „Kontekst tego komputera” (limit dla innych i stały kontekst modelu „domyślny”) |
| `gatewaySlots` | „Gniazda”: 0 = `auto` (1 poniżej 12 GB pamięci karty, 2 od 12 GB, 4 od 24 GB), 1–4 = wprost; program zapisuje `OLLAMA_NUM_PARALLEL` użytkownika |
| `preferredModel` | „Model domyślny” tego komputera; `null` = z listy umiejętności pytającego |
| `allowedModels` | „Modele, które wolno liczyć innym komputerom”; pusta lista = wszystkie |
| `shareOnLanAddresses` | adresy sieci lokalnej przy włączaniu udostępniania; inne po starcie albo w trakcie = udostępnianie wyłączone |
| `gatewayPins` | odciski certyfikatów bram innych komputerów (`host:port` → SHA-256), zapisywane tylko po potwierdzeniu w oknie z pełnym odciskiem (w 0.9.0 — przy pierwszym połączeniu); połączenie z innym albo brakującym odciskiem jest przerywane przed wysłaniem czegokolwiek |
| `ollamaUpdateCheck`, `ollamaUpdateCheckedAt` | sprawdzanie nowych wersji Ollamy raz dziennie (GitHub) i czas ostatniego sprawdzenia |
| `ollamaApprovedVersion`, `ollamaSkippedVersion` | wersja Ollamy, z którą Amadeusz działa sprawdzony (`null` = `OllamaReleases.TestedVersion`); wydanie, o którym nie przypominać |
| `favoriteModels`, `cloudModels` | ulubione modele, modele w chmurze na liście |
| `harnessProfiles`, `workProfiles` | zaznaczone umiejętności zakładki Code, profile (zestawy umiejętności) |
| `showTokens`, `showSteps`, `internetAccess` | przełączniki z okna |

## Umiejętności: dodawanie i sprawdzanie

Umiejętność to folder `profile\<nazwa>\` z `profil.json`, `system.md` i `narzedzia.json`. Format:
[profile.md](profile.md), jak pisać wiedzę: [wiedza-dla-modeli.md](wiedza-dla-modeli.md), szablon:
[szablony/profil](../szablony/profil). Nowa umiejętność pojawia się na liście po ponownym uruchomieniu programu.
Wiedza z repozytoriów: Ustawienia → Umiejętności → Źródła wiedzy… (`zrodla.json`).

Sprawdzanie bez okna (`LokalneAI.Eval`, w repozytorium `dotnet build`, potem `LokalneAI.Eval\bin\Debug\net10.0\LokalneAI.Eval.exe`):

| Polecenie | Co robi |
|---|---|
| `szukaj --profil profile\<nazwa> --fraza "…"` | co dostałby model z `szukaj_wiedzy` (bez modelu) |
| `rozmiar --profil profile\<nazwa> --model <tag>` | ile tokenów zajmuje polecenie systemowe |
| `test --profil profile\<nazwa> --model <tag> --ctx 16384` | zestaw `testy.jsonl` z prawdziwym modelem (Ollama `127.0.0.1:11434` albo `--url`) |
| `wiedza --profil profile\<nazwa>` | aktualizacja wiedzy z `zrodla.json` |

## Gdy coś nie działa

| Objaw | Co sprawdzić |
|---|---|
| `/lokalneai/info` nie odpowiada | czy program działa (ikona w zasobniku); port w Ustawieniach → Udostępnianie; `Get-NetTCPConnection -LocalPort 11435 -State Listen` |
| odpowiada Ollama (11434), a brama nie | brama nie wystartowała (port zajęty — opis w Ustawieniach → Udostępnianie) albo działa w innym oknie |
| 404 przy `/api/pull` | celowo; pobieraj w Ollamie na komputerze, który liczy |
| 403 „ze stron internetowych” | klient wysyła `Origin` (przeglądarka) — wołaj z programu albo serwera |
| pusta odpowiedź przez `/v1/chat/completions` | myślenie modelu: `reasoning_effort: "none"` albo większe `max_tokens` |
| model „zapomina” początek długiego promptu | Ollama obcięła prompt dłuższy niż kontekst; `/api/chat` z `options.num_ctx` |
| zapytanie długo czeka | Ustawienia → Kolejka: liczy coś innego; zapytania tego PC mają pierwszeństwo; zaznacz w „Gdzie liczyć” zapasowy komputer z tym modelem |
| zapytanie policzył inny komputer niż główny | główny był zajęty długim zadaniem albo nie obsłuży zapytania; nazwa w nagłówku `X-LokalneAI-Liczyl`, w kolejce stan „na <komputer>” |
| błędy z innym komputerem | tabela w [siec.md](siec.md#gdy-coś-nie-działa) |
