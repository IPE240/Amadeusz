# Brama: trasy API — co przepuszcza (chat, generate, embed, v1)

Brama `http://127.0.0.1:11435` przepuszcza tylko liczenie i odczyt:
- odczyt (zawsze od komputera głównego): `GET /api/tags` (lista modeli), `GET /api/ps` (załadowane), `GET /api/version`, `POST /api/show`, `GET /v1/models`;
- liczenie API Ollamy: `POST /api/chat`, `POST /api/generate`, `POST /api/embed`, `POST /api/embeddings`;
- liczenie API OpenAI: `POST /v1/chat/completions`, `POST /v1/completions`, `POST /v1/embeddings`;
- opis bramy: `GET /lokalneai/info`.
Każda inna trasa dostaje **404** — także `/api/pull` (pobieranie), `/api/delete`, `/api/create`, `/api/copy`, `/api/push`. Model pobiera się w Ollamie na komputerze, który liczy: `ollama pull <tag>`. Wszystkie zapytania liczące stają w jednej kolejce.

# /lokalneai/info — opis bramy, czy Amadeusz działa

```powershell
Invoke-RestMethod http://127.0.0.1:11435/lokalneai/info
```
Pola: `program` (LokalneAI), `komputer` (nazwa Windows), `wersja`, `port`, `udostepnia` (czy przyjmuje inne komputery), `karta` (karta graficzna), `temperatura` (°C), `pamiec_karty_gb`, `liczy` i `czeka` (kolejka), `liczy_od_s` (od ilu sekund liczy najstarsze), `gniazda` (ile zapytań naraz), `maks_kontekst` („Kontekst tego komputera”: limit num_ctx od innych i stały kontekst modelu „domyślny”, domyślnie 16384), `szyfrowanie`, `odcisk` (SHA-256 certyfikatu bramy), `haslo` (wpuszcza z hasłem gościa). Brak odpowiedzi: program nie działa, port jest inny albo bramę ma inne okno.

# /lokalneai/info: model_domyslny, modele, wczytane, tokeny_na_s — tylko z hasłem gościa, X-LokalneAI-Gosc

Szczegóły: `model_domyslny` („Model domyślny”; null = z listy pytającego), `modele` (wolno liczyć innym; null = wszystkie), `wczytane` (modele w pamięci karty), `tokeny_na_s` (zmierzona szybkość pisania). Brama podaje je tylko na 127.0.0.1 i innym komputerom z dobrym hasłem gościa; bez hasła i w odpowiedzi na „Szukaj w sieci” (UDP) są null, a reszta pól (także temperatura) jest widoczna w podsieci. Gdy inny komputer przysyła hasło, odpowiedź ma nagłówek `X-LokalneAI-Gosc`: 1 = przyjęte, 0 = złe albo przerwa po złych hasłach. Złe hasło liczy się do przerwy (5 złych w 10 min = 10 min przerwy).

# Nagłówki X-LokalneAI-Program, X-LokalneAI-Komputer, X-LokalneAI-Przekazane, Origin

- `X-LokalneAI-Program: <nazwa>` — ustawia Twój program; nazwa w kolejce okna (np. „Skrypt raportu”). Polskie litery kodowane jak w adresie (%C5%82). Bez niego brama bierze User-Agent.
- `X-LokalneAI-Komputer: <nazwa PC>` — ustawia brama przy „Gdzie liczyć” i zakładka Code przy podagentach; nazwa w kolejce i licznikach tokenów innego PC. Bez niego widać adres IP. To podpis, nie hasło.
- `X-LokalneAI-Przekazane: 1` — „licz tutaj, nie przekazuj dalej” (bez pętli i bez wyboru wolnego komputera).
- `Origin` (wysyła każda przeglądarka) — zawsze 403: strona internetowa nie użyje modelu.

# Nagłówki X-LokalneAI-Modele i X-LokalneAI-Liczyl (model domyślny, kto policzył)

- `X-LokalneAI-Modele: qwen3.5%3A9b,bielik` — modele, które pytający woli, od najlepszego (najwyżej 8, rozdzielone przecinkami, kodowane jak w adresie). Okno wysyła: zakładka Code — „modele” z profil.json zaznaczonych umiejętności i qwen3.5:9b; Czat — qwen3.5:9b. Brama komputera, który liczy, używa ich tylko dla modelu `domyslny`, gdy nie ma własnego modelu domyślnego.
- `X-LokalneAI-Liczyl: <komputer>` — w odpowiedzi bramy: kto policzył zapytanie (kodowane jak w adresie). Przy kilku komputerach w „Gdzie liczyć” nie zawsze główny — zajętego zastępuje wolny.
- `X-LokalneAI-Gosc: 1` albo `0` — w odpowiedzi na /lokalneai/info, gdy inny komputer przysłał hasło gościa: przyjęte albo nie.

# Model domyslny w zapytaniu: model „domyślny”, stały num_ctx, nazwa dokładna

`"model": "domyslny"` (także „domyślny”) = model domyślny komputera, który liczy. Jego brama wstawia swój „Model domyślny” i w API Ollamy (/api/…) ustawia `options.num_ctx` = `maks_kontekst`, więc Ollama nie przeładowuje modelu przy zmianie pytającego; większy num_ctx = błąd 400. Bez modelu domyślnego: pierwszy zainstalowany z `X-LokalneAI-Modele` (tylko tu `qwen3.5:9b` pasuje też do `qwen3.5:9b-q4_K_M`), potem model już wczytany. Model wpisany wprost: dokładna nazwa z /api/tags (równoważne tylko `:latest`), kontekst dowolny do limitu. Kto liczył: nagłówek `X-LokalneAI-Liczyl`, model w polu `model` odpowiedzi.

# Hasło gościa w zapytaniu: X-LokalneAI-Haslo, Authorization

- `X-LokalneAI-Haslo: <hasło>` — hasło gościa komputera, który liczy (tylko HTTPS z innego komputera, kodowane jak w adresie). Brama-gospodarz go nie przekazuje dalej.
- `Authorization` — z tego PC (127.0.0.1) przechodzi do Ollamy bez sprawdzania; z innego komputera `Bearer <hasło gościa>` (programy OpenAI: klucz API = hasło) albo `Basic` (login dowolny) zamiast `X-LokalneAI-Haslo`.
- Programy na tym PC hasła nie potrzebują.

# Kody błędów bramy: 400, 401, 403, 404, 413, 429, 502, 503

Błąd to JSON `{"error":"…"}` po polsku.
- 400 — zły JSON albo nazwy pól; za duży num_ctx; brak modelu domyślnego; model spoza dozwolonych dla innych komputerów.
- 401 — inny komputer bez hasła gościa albo ze złym.
- 403 — nagłówek Origin (przeglądarka); komputer nie udostępnia albo nie ma hasła dla gości; pytający spoza podsieci; zwykłe HTTP z sieci; model „-cloud”; gość pyta /api/show o model spoza dozwolonych.
- 404 — trasa spoza listy (pobieranie, usuwanie, tworzenie modeli).
- 413 — zapytanie większe niż 16 MB.
- 429 — 5 złych haseł gościa w 10 min: 10 min przerwy.
- 502 — brak połączenia z Ollamą albo z bramą innego komputera (treść mówi, co sprawdzić).
- 503 — kolejka innych komputerów pełna (8 czekających); właściciel odrzucił albo przerwał zapytanie.

# Błąd 400 z bramy: nazwy pól JSON, num_ctx, model domyślny, dozwolone modele

- „Pole „…” w zapytaniu: nazwy pól pisz małymi literami…” albo „… występuje dwa razy” — nazwy pól bez wielkich liter i znaków spoza ASCII (model, messages, options, keep_alive), każde raz, także w options (Ollama nie patrzy na wielkość liter, więc limity dałyby się obejść).
- „… przyjmuje od innych komputerów kontekst do …” — num_ctx większy niż `maks_kontekst` tamtego komputera.
- „Model domyślny na … liczy ze stałym kontekstem …” — model `domyslny` z num_ctx większym niż `maks_kontekst`.
- „… nie ma ustawionego modelu domyślnego …” albo „… nie jest zainstalowany …” — ustaw „Model domyślny” (Ustawienia → Udostępnianie) albo wybierz model wprost.
- „… liczy innym komputerom tylko modele: …” — model spoza listy dozwolonych; nazwa musi być dokładna.

# Przykład PowerShell: zapytanie do modelu przez bramę (api/chat)

```powershell
$body = @{ model = "qwen3.5:4b-q4_K_M"; stream = $false; think = $false; options = @{ num_ctx = 8192 }
    messages = @(@{ role = "user"; content = "Stolica Polski? Jedno słowo." }) } | ConvertTo-Json -Depth 5
$r = Invoke-RestMethod http://127.0.0.1:11435/api/chat -Method Post -ContentType "application/json; charset=utf-8" `
    -Headers @{ "X-LokalneAI-Program" = "PowerShell" } -Body ([Text.Encoding]::UTF8.GetBytes($body))
$r.message.content; $r.prompt_eval_count; $r.eval_count
```
Body jako bajty UTF-8 — inaczej Windows PowerShell 5.1 psuje polskie litery. `prompt_eval_count` = tokeny przeczytane, `eval_count` = napisane.

# Przykład curl i Python bez paczek (urllib)

```powershell
curl.exe -s http://127.0.0.1:11435/api/chat -H "X-LokalneAI-Program: curl" -d '{\"model\":\"qwen3.5:4b-q4_K_M\",\"stream\":false,\"think\":false,\"messages\":[{\"role\":\"user\",\"content\":\"2+2?\"}]}'
```
```python
import json, urllib.request
req = urllib.request.Request("http://127.0.0.1:11435/api/chat",
    data=json.dumps({"model": "qwen3.5:4b-q4_K_M", "stream": False, "think": False,
                     "messages": [{"role": "user", "content": "Stolica Polski?"}]}).encode("utf-8"),
    headers={"Content-Type": "application/json", "X-LokalneAI-Program": "Python"})
print(json.load(urllib.request.urlopen(req))["message"]["content"])
```

# API zgodne z OpenAI (v1/chat/completions): base_url, klucz, myślenie, kontekst

Adres: `http://127.0.0.1:11435/v1`, klucz API dowolny niepusty (np. `ollama`).
```python
from openai import OpenAI
client = OpenAI(base_url="http://127.0.0.1:11435/v1", api_key="ollama")
r = client.chat.completions.create(model="qwen3.5:4b-q4_K_M", reasoning_effort="none",
    messages=[{"role": "user", "content": "Stolica Niemiec?"}])
```
Pułapki: (1) modele z myśleniem (qwen3.5) bez `reasoning_effort: "none"` zużywają tokeny na myślenie — przy małym `max_tokens` treść jest pusta; (2) API OpenAI nie ma `num_ctx`, Ollama bierze kontekst domyślny (np. 4096) i **dłuższy prompt obcina po cichu** — długie prompty wysyłaj przez `/api/chat` z `options.num_ctx`.

# Myślenie modelu (think) i kontekst (num_ctx) w API Ollamy

- `"think": false` wyłącza „myślenie” modeli takich jak qwen3.5 (inaczej potrafią myśleć minutami). Ollama przyjmuje to pole także dla modeli bez myślenia.
- `"options": {"num_ctx": 16384}` — długość kontekstu. Prompt dłuższy niż kontekst Ollama obcina po cichu. Inny komputer przyjmuje najwyżej tyle, ile ma w `maks_kontekst` (większy = błąd 400, nie obcięcie), a bez num_ctx liczy dokładnie z `maks_kontekst`.
- `"keep_alive": "5m"` — jak długo model zostaje w pamięci karty; zapytaniom innych komputerów właściciel narzuca swoją wartość (5 min).
- Nazwę modelu bierz dokładnie z `GET /api/tags`, np. `qwen3.5:9b-q4_K_M`, `SpeakLeash/bielik-11b-v3.0-instruct:Q4_K_M`, albo użyj `domyslny`.
