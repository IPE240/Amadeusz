# Kolejka i liczenie na innym komputerze (brama LokalneAI)

Okno LokalneAI ma w sobie **bramę**, czyli mały serwer HTTP przed Ollamą. Brama mówi tym samym językiem co Ollama,
więc programy nie muszą nic o niej wiedzieć. Robi trzy rzeczy:

1. **Kolejka.** Zapytania z czatu, zakładki Code, innych programów na tym PC i innych komputerów czekają w jednej
   kolejce przed Ollamą tego komputera. W Ustawieniach widać, kto liczy, kto czeka i od ilu sekund.
2. **Liczenie na innych komputerach.** *Ustawienia → Gdzie liczyć* to jedna lista komputerów: ten komputer i inne
   komputery w biurze (nazwa, np. `PC-ODS12`, albo IP). Jeden z nich jest **główny** i dostaje zapytania w pierwszej
   kolejności; gdy jest zajęty długim zadaniem, zapytanie liczy wolny zaznaczony komputer. Rozmowa zostaje na Twoim PC.
   Brama za każdym razem wysyła komputerowi, który liczy, całe zapytanie razem z kontekstem, a on tylko liczy odpowiedź
   i niczego nie zapisuje.
3. **Udostępnianie.** Przełącznik *Pozwalaj na przeliczanie zapytań z innych komputerów* otwiera bramę dla komputerów
   z tej samej podsieci — tylko szyfrowanym połączeniem (HTTPS) i tylko z **hasłem gościa** tego komputera. Wyłączony
   oznacza, że port słucha tylko na `127.0.0.1` i z sieci nie da się go nawet zobaczyć.

```
 laptop (słaba karta)                         PC-ODS12 (mocna karta)
 ┌──────────────────────────────┐            ┌──────────────────────────────┐
 │ Czat / Code / Tekla / CDE    │            │ okno LokalneAI               │
 │      │ (API Ollamy)          │            │  udostępnia: TAK             │
 │      ▼                       │  HTTPS +   │                              │
 │ brama :11435 (127.0.0.1)     │  hasło,    │  brama :11435 (adres w LAN)  │
 │  „Gdzie liczyć: PC-ODS12”  ──┼─podsieć───►│   kolejka ──► Ollama :11434  │
 │  (rozmowa zostaje tutaj)     │            │   (127.0.0.1)                │
 └──────────────────────────────┘            └──────────────────────────────┘
```

## Jak tego użyć

**U siebie (lista komputerów):** *Ustawienia → Gdzie liczyć* to jedna lista. Pierwszy wiersz to **Ten komputer**, niżej
inne komputery: pole adresu (nazwa albo IP, port tylko wtedy, gdy inny niż 11435; zapis po wyjściu z pola), **Sprawdź**
i ×. **+** pod listą dodaje pusty wiersz, a **Szukaj w sieci** pokazuje komputery z tej podsieci, które udostępniają
model — **Dodaj** dopisuje komputer do listy (zaznaczony, nie główny). Dwie kolumny z lewej:

- **licz** (pole wyboru): na tym komputerze wolno liczyć — zamiast zajętego głównego i dla podagentów zakładki Code.
  Odznaczony komputer zostaje na liście, ale nic do niego nie idzie.
- **główny** (kółko): tu zapytania idą w pierwszej kolejności. Wybór innego komputera najpierw go sprawdza (szyfrowanie,
  odcisk certyfikatu, czy udostępnia) i pyta o jego **hasło gościa**; gdy się nie uda, kółko wraca na poprzedni komputer.
  Głównego nie da się odznaczyć, a usunięcie go z listy (×) robi głównym ten komputer.

Hasło gościa program zapisuje w Menedżerze poświadczeń Windows (*Ustawienia → Menedżer poświadczeń*, typ **Amadeusz**,
adres = tamten komputer; tam też można je wpisać albo zmienić). **Sprawdź** pyta bramę komputera o kartę, model domyślny
(i czy jest wczytany), kontekst, stan (wolny albo zajęty), gniazda, szybkość i liczbę modeli. Gdy głównym jest inny
komputer, lista modeli w nagłówku pokazuje jego modele. Ustawienia sprzed tej listy (przełącznik „Na tym komputerze /
Na innym komputerze w sieci” i osobna lista „Komputery dla podagentów”) program przenosi sam: dawny komputer „Gdzie
liczyć” zostaje wierszem i głównym. W `ustawienia.json`: `computeOn` (komputer główny; `null` = ten komputer),
`agentMachines` (inne komputery z polem `enabled` = „licz”), `agentsUseThisComputer` („Ten komputer” zaznaczony).

**Na mocnym komputerze (udostępnia):**

1. Wpisz **Hasło dla gości** (co najmniej 8 znaków) i kliknij **Zapisz hasło**. Hasło trafia do Menedżera poświadczeń
   Windows; może być to samo, co do pulpitu zdalnego tego komputera. Przekaż je tym, którzy mają tu liczyć.
2. Zaznacz *Pozwalaj na przeliczanie zapytań z innych komputerów*. Bez hasła i bez sieci lokalnej przełącznik się nie włączy.
3. Kliknij **Otwórz port w zaporze…** i zatwierdź okno administratora (UAC). Wystarczy raz.
4. Okno LokalneAI musi być uruchomione, wystarczy zminimalizowane. Zamknięcie okna zamyka bramę.

W tej samej sekcji (*Ustawienia → Udostępnianie tego komputera*) są też:

- **Kontekst tego komputera** (dawniej „Największy kontekst dla innych”; 2048–32768, domyślnie 16384,
  `maxContextForOthers`): największy `num_ctx`, jaki mogą zamówić inne komputery (większy dostaje błąd, nie obcięcie),
  i stały kontekst zapytań z modelem „domyślny” — także własnych.
- **Gniazda** (`auto` albo 1–4, `gatewaySlots`; 0 = `auto`): ile zapytań naraz liczy Ollama tego komputera. `auto` daje
  1 gniazdo poniżej 12 GB pamięci karty, 2 od 12 GB i 4 od 24 GB (`AppSettings.SlotsFor`). Program zapisuje zmienną
  `OLLAMA_NUM_PARALLEL` dla konta użytkownika Windows (bez administratora; jednego gniazda bez ustawionej zmiennej nie
  zapisuje, bo to wartość domyślna Ollamy). Ollama czyta ją przy starcie: zamknij ją (ikona lamy w zasobniku → Quit
  Ollama) i uruchom ponownie — napis pod polem mówi, kiedy to trzeba. Brama wpuszcza do Ollamy tyle zapytań naraz
  (`GatewayOptions.Parallel`) i podaje liczbę gniazd innym komputerom.
- **Model domyślny** (`preferredModel`): tym modelem ten komputer liczy zapytania z modelem „domyślny”, własne i innych
  komputerów (niżej). Pierwsza pozycja, „z listy umiejętności”, znaczy: bez własnego modelu, pierwszy model z listy
  pytającego, jaki tu jest.
- **Modele, które wolno liczyć innym komputerom** (`allowedModels`): pola przy modelach Ollamy tego PC. Wszystkie
  zaznaczone = bez ograniczeń (także modele pobrane później). Model domyślny jest dozwolony zawsze. Gość, który poprosi
  o inny model, dostaje 400. Mniej modeli = mniej przeładowań karty przez cudze zapytania.

**Zmiana adresu wyłącza udostępnianie.** Program zapamiętuje adresy sieci lokalnej, przy których włączono udostępnianie.
Gdy adres się zmieni (inna sieć, nowy adres z DHCP, wyjęty kabel), brama od razu przestaje przyjmować inne komputery,
przełącznik się odznacza, a ikona w zasobniku pokazuje powód. Tak samo po starcie programu z innym adresem. Włącza się
je z powrotem świadomie, tym samym przełącznikiem.

Port to **11435** (TCP), a wyszukiwanie używa **11436** (UDP). Port jest ten sam na wszystkich komputerach.
Zmienia się go w Ustawieniach tylko wtedy, gdy 11435 jest zajęty, i wtedy przy łączeniu trzeba podać `IP:port`.
Wszystkie porty, reguły zapory i połączenia wychodzące: [porty.md](porty.md).

## Który komputer liczy: główny albo wolny zapasowy

Zasada użytkownika (2026-11-26): **zapytania, które się liczy, nic nie przerywa, a nowe zapytanie nie czeka na komputer
zajęty długim zadaniem.** Brama komputera, z którego pytasz, wybiera wolny zaznaczony komputer, który zapytanie obsłuży
(`ComputeRouter.Pick`). Kandydaci: komputer główny, potem ten komputer (gdy główny jest inny, a „Ten komputer” jest
zaznaczony) i pozostałe zaznaczone, w kolejności listy. Kolejność wyboru:

1. główny, gdy jest wolny (ma wolne gniazdo) i obsłuży zapytanie;
2. inny wolny komputer, który ma już ten model w pamięci karty;
3. główny, gdy jest zajęty krótko — liczy krócej niż 5 s (`GatewayOptions.BusyAfterSeconds`) i nikt u niego nie czeka;
   to krócej niż wczytanie modelu gdzie indziej;
4. inny wolny komputer (pierwszy z listy), choćby musiał dopiero wczytać model;
5. wszyscy zajęci — ten z najkrótszą kolejką;
6. nikt nie obsłuży — główny (odpowie własnym błędem).

Komputer **obsłuży** zapytanie, gdy odpowiada i udostępnia (przyjął hasło gościa), ma model (wpisany wprost — dokładnie
tę nazwę z Ollamy, równoważne jest tylko `:latest`, np. `bielik` = `bielik:latest`; model „domyślny” — niżej), model
z kontekstem mieści się w jego karcie z zapasem 40% (część może liczyć procesor; u głównego tego się nie sprawdza;
zapytanie z modelem wprost bez `num_ctx` szacuje się z kontekstem 4096, domyślnym Ollamy) i przyjmuje taki kontekst. Stan
innych komputerów brama bierze z ich `/lokalneai/info` (ważny 2 s) i `/api/tags` (2 min; gdy lista nie przyszła z innego
powodu niż hasło — ponownie po 10 s). Komputer, który odrzucił hasło gościa (401 albo przerwa 429), router pomija przez
5 minut i przez ten czas go nie pyta, żeby nie dokładać złych haseł; zapisanie hasła albo zmiana ustawień zaczyna od nowa.
Gdy tak odpada główny, a nikt inny zapytania nie obsłuży, zostaje krok 6 — główny odpowie błędem hasła.

Odpowiedź ma nagłówek `X-LokalneAI-Liczyl` z nazwą komputera, który ją policzył (zakodowaną jak w adresie). Listy modeli
i stan pamięci (`/api/tags`, `/api/ps`, `/api/show`, `/api/version`, `/v1/models`) zawsze daje komputer główny. W kolejce
zapytanie wysłane gdzie indziej ma stan „na <komputer>, N s”, a zdarzenia okna mówią dlaczego, np. „Czat: PC-ODS12 zajęty
(liczy 1, czeka 0) — liczy PC-ODS07.”

## Model „domyślny”: każdy komputer liczy swoim modelem

Na górze listy modeli w oknie jest pozycja **domyślny**. W zapytaniu to model o nazwie `domyslny` (brama przyjmuje też
`domyślny`), czyli „model domyślny komputera, który liczy”. Brama tego komputera zamienia ją na swój **Model domyślny**
(*Ustawienia → Udostępnianie*, `GatewayOptions.PreferredModel`), a w API Ollamy (`/api/…`) ustawia `num_ctx` na swój
**Kontekst tego komputera** (`GatewayOptions.MaxContextForOthers`). Zawsze ten sam model i ten sam rozmiar, więc Ollama
nie przeładowuje modelu, gdy zmienia się pytający. Zapytanie z większym `num_ctx` dostaje 400 (także z tego PC). Okno
pilnuje tego samo: Czat bierze mniejszy z dwóch kontekstów, a zakładka Code liczy dokładnie z kontekstem komputera
głównego.

Komputer bez własnego modelu domyślnego („z listy umiejętności”) bierze pierwszy zainstalowany model z listy pytającego,
a bez niej model już wczytany do karty. Listę wysyła okno w nagłówku `X-LokalneAI-Modele` (nazwy rozdzielone przecinkami,
zakodowane jak w adresie, najwyżej 8): zakładka Code — `"modele"` z `profil.json` zaznaczonych umiejętności
([profile.md](profile.md)) i na końcu `AppSettings.FallbackModels` (`qwen3.5:9b`); Czat — samo `qwen3.5:9b`. Tylko tu
(model domyślny z ustawienia i z listy `X-LokalneAI-Modele`) nazwy porównuje się luźno: `qwen3.5:9b` pasuje też do
`qwen3.5:9b-q4_K_M`, a `bielik` do `bielik:11b` (`GatewayModels.Same`). Model domyślny ustawiony, ale niezainstalowany,
i brak pasującego modelu dają 400 z opisem, co poprawić.

Po tej aktualizacji (2026-11-26) każda instalacja raz przełącza wybrany model na „domyślny”
(`AppSettings.DefaultModelMigrated`); potem można wrócić do własnego. Model wybrany wprost (np. do porównania modeli)
działa jak dotąd: Ollama dostaje dokładnie tę nazwę (porównanie ścisłe, `GatewayModels.Exact`), kontekst jest dowolny
do limitu komputera, a model może się przeładować.

## Podagenci

Zakładka Code może dzielić pracę na **podagentów**: osobne sesje z własnym modelem, które liczą równolegle, a wynik oddają
agentowi głównemu (narzędzie `zlec_podagentowi`; podagent nie widzi rozmowy — dostaje tylko zadanie). Podagenci liczą na
komputerach zaznaczonych na liście *Ustawienia → Gdzie liczyć* („licz”), także na „Ten komputer” (karta tego PC,
niezależnie od tego, który komputer jest główny). Inne komputery muszą udostępniać model (ich Ustawienia → Udostępnianie).

Na każde zlecenie program sam wybiera komputer (najmniej obciążony: mniej własnych podagentów, krótsza kolejka bramy,
większa karta) i model do jego karty: najpierw model główny rozmowy i preferowane modele profilu (jeśli są na tamtym
komputerze i mieszczą się z zapasem), potem model już załadowany do pamięci, potem największy, który mieści się w karcie
z kontekstem (`ModelChooser`). „Ten komputer” liczy przez bramę okna z nagłówkiem `X-LokalneAI-Przekazane: 1`, więc jego
własna karta, choćby głównym był inny komputer (takie zapytanie brama liczy u siebie, bez wyboru wolnego komputera).
Każdy podagent widać w trakcie na kafelku nad polem polecenia (z przyciskiem **Przerwij**), a po skończeniu jako
rozwijany wpis w rozmowie; Stop przerywa wszystkich.

## Kolejność w kolejce

- Ollama liczy naraz tyle zapytań, ile ma gniazd (*Ustawienia → Udostępnianie → Gniazda*, `OLLAMA_NUM_PARALLEL`; na karcie
  8 GB — jedno). Kolejne czekają w bramie, gdzie je widać, a nie w Ollamie, gdzie byłyby niewidoczne.
- **Zapytania z tego komputera mają pierwszeństwo**, bo właściciel karty nie powinien czekać na cudze zapytania.
  Zapytanie innego komputera, które czeka już ponad 60 s, wraca do zwykłej kolejności przyjścia, więc nie utknie na zawsze.
- Z innych komputerów może czekać najwyżej 8 zapytań naraz. Dziewiąte dostaje „kolejka pełna”.
- Właściciel może **Odrzucić** zapytanie innego komputera. Zapytań z własnego PC się nie odrzuca, bo wystarczy Stop.

Czat pokazuje pod pytaniem „Czeka w kolejce — przed nim: …”, gdy liczy coś innego.

## Gniazda i pamięć podręczna promptu (pomiary)

Pomiar z 2026-11-26: RTX 4060 8 GB, Ollama 0.40.18, `qwen3.5:9b-q4_K_M`, osobna Ollama na 127.0.0.1 (nie ta, z której
korzysta okno).

- **Dwóch pytających na zmianę nie traci pamięci podręcznej promptu.** Jedno gniazdo, prompty A, B, A, B po 2212 tokenów:
  drugie A i drugie B Ollama przeczytała w 0,06 s zamiast 1,2 s. Ollama zachowuje stan bezczynnego gniazda („idle slots
  will be saved to prompt cache”). Wcześniej zakładaliśmy, że zapytanie innego pytającego ją nadpisuje — to nieprawda.
- **Pamięć karty:** 1 gniazdo i 8k — 5,95 GB (88% modelu na karcie), 2 gniazda i 8k — 6,25 GB (84%), 1 gniazdo i 16k —
  6,23 GB (84%), 2 gniazda i 16k — 6,84 GB (76%). Gniazdo dokłada tylko pamięć kontekstu (model jest wczytany raz), ale na
  8 GB drugie gniazdo spycha więcej modelu na procesor. Dlatego `auto` daje jedno gniazdo poniżej 12 GB. Kart od 12 GB
  nie mierzyliśmy.

## Kto ile policzył (tokeny)

Pod kolejką są **liczniki tokenów policzonych na tym komputerze**: wiersz na każdy komputer, który pytał (i „ten komputer”),
z liczbą zapytań, tokenami przeczytanymi przez model (prompt) i napisanymi, sumą i czasem ostatniego zapytania; przy kilku
wierszach także „Razem”. Liczby są dokładne: brama i tak przepuszcza odpowiedź Ollamy, więc czyta z jej końca
`prompt_eval_count` i `eval_count` (API OpenAI: `usage.prompt_tokens` i `completion_tokens`). Prompt liczy się cały, także
część z pamięci podręcznej Ollamy. Zapytanie przekazane dalej („Gdzie liczyć”) liczy komputer, który je policzył, nie ten,
który je wysłał. Sumy zapisują się w `%APPDATA%\LokalneAI\tokeny.json` (przetrwają zamknięcie okna); **Resetuj** zeruje je
i zaczyna liczyć od teraz.

Komputer przedstawia się nazwą Windows w nagłówku `X-LokalneAI-Komputer` — ustawia go brama przy „Gdzie liczyć” i zakładka
Code przy podagentach na innych komputerach. Bez nagłówka (inny program, stara wersja) w kolejce i licznikach stoi adres IP.
Nazwa to podpis, nie uwierzytelnienie — dlatego obok jest zawsze adres.

## Bezpieczeństwo: co jest, czego nie ma

| Ochrona | Jak |
|---|---|
| hasło gościa | każdy komputer ma własne hasło dla gości (Menedżer poświadczeń Windows, wpis `Amadeusz:gatewayguest:<komputer>`); bez hasła brama w ogóle nie udostępnia. Gość wysyła je w nagłówku `X-LokalneAI-Haslo` (programy zgodne z API OpenAI: jako klucz API, `Authorization: Bearer`). Bez hasła albo ze złym — 401; **5 złych haseł z jednego adresu w 10 minut = 10 minut przerwy** (429); złe hasło przy `/lokalneai/info` też się do tego liczy. Bez hasła widać tylko `/` i podstawowy opis z `/lokalneai/info` (niżej) — w podsieci |
| opis bramy bez hasła | komputer z podsieci bez hasła gościa widzi tylko: nazwę, wersję, port, udostępnianie, szyfrowanie i odcisk, kartę z pamięcią w GB i temperaturą, gniazda, kolejkę (liczy, czeka, od ilu sekund liczy) i kontekst. Model domyślny, dozwolone i wczytane modele oraz szybkość (`model_domyslny`, `modele`, `wczytane`, `tokeny_na_s`) brama podaje tylko na 127.0.0.1 albo z dobrym hasłem gościa i nigdy w odpowiedzi na wyszukiwanie UDP — nazwa wczytanego modelu z czasem liczenia mówiłaby każdemu w sieci, kto i kiedy używa AI (decyzja z 2026-11-26). Gdy pytający przysyła hasło, odpowiedź ma nagłówek `X-LokalneAI-Gosc`: `1` = przyjęte, `0` = nie (złe albo przerwa po złych hasłach) |
| hasło a adres | hasło gościa zapisane pod nazwą komputera idzie pod inny jego adres (np. IP) tylko wtedy, gdy oba adresy mają ten sam przypięty certyfikat; komputer, który odrzucił hasło, router pomija przez 5 minut i nie wysyła mu w tym czasie złego hasła z pytaniem o opis bramy |
| szyfrowanie | inne komputery łączą się tylko przez HTTPS (TLS 1.2/1.3). Certyfikat jest samopodpisany (ECDSA P-256, 10 lat), osobny na każdym komputerze, w magazynie certyfikatów użytkownika Windows (`certmgr.msc` → Osobisty → „Amadeusz brama <komputer>”). Gość zapamiętuje odcisk SHA-256 przy pierwszym połączeniu (ustawienia: `gatewayPins`) i potem **odrzuca inny certyfikat, zanim wyśle hasło** — zmianę zatwierdza się świadomie przy wyborze tego komputera jako głównego (kółko „główny”), porównując odcisk z Ustawieniami → Udostępnianie tamtego komputera. Programy z tego PC (`http://127.0.0.1:11435`) łączą się jak dotąd, bez TLS i bez hasła |
| tylko sieć biura | brama słucha HTTPS tylko na adresach kart sieci lokalnej z prywatnym IPv4 (10.x, 172.16–31.x, 192.168.x) — nie na VPN (połączenia PPP, tunele, karty WireGuard, OpenVPN/TAP, FortiClient, AnyConnect, GlobalProtect…), nie na Bluetooth ani na wirtualnych kartach bez bramy domyślnej (Hyper-V, WSL, Docker) — i przyjmuje tylko adresy z ich podsieci, np. `10.0.0.0/24` (`LanAccess.SharingNetworks`); reguła zapory ma `RemoteAddress LocalSubnet` i działa tylko w sieciach prywatnych i domenowych; zmiana adresu wyłącza udostępnianie |
| tylko liczenie | przechodzą `POST /api/chat`, `/api/generate`, `/api/embed`, `/v1/chat/completions` (i embeddingi) oraz odczyt `GET /api/tags`, `/api/ps`, `/api/version`, `POST /api/show`, `GET /v1/models`; **pobieranie, usuwanie, kopiowanie i tworzenie modeli są zablokowane** (404) |
| modele dla gości | gdy właściciel ograniczył „Modele, które wolno liczyć innym komputerom”, gość liczy tylko te modele i model domyślny (nazwa dokładna, równoważne tylko `:latest`); inny model w zapytaniu — 400. `/api/tags`, `/api/ps` i `/v1/models` pokazują gościowi tylko dozwolone modele, a `/api/show` innego modelu dostaje 403 |
| nazwy pól JSON | w zapytaniu liczącym (i w `/api/show` gościa) nazwy pól najwyższego poziomu muszą być bez wielkich liter i bez znaków spoza ASCII (`model`, `messages`, `options`, `keep_alive`), a każde pole — także w `options` — może wystąpić raz; inaczej 400. Ollama dopasowuje pola bez względu na wielkość liter („Model”, „OPTIONS”, nawet „optionſ”) i przy powtórzeniu bierze ostatnie, więc brama czytałaby co innego niż Ollama, a limity gości i blokada modeli z chmury Ollamy dałyby się obejść |
| Ollama nie wychodzi do sieci | Ollama nadal słucha tylko na `127.0.0.1:11434`; z sieci widać jedynie bramę |
| strony internetowe | zapytanie z nagłówkiem `Origin` (każda przeglądarka go wysyła) dostaje 403, więc strona otwarta w przeglądarce nie użyje modelu |
| pamięć karty właściciela | kontekst z innych komputerów jest ograniczony („Kontekst tego komputera”, domyślnie 16 384); za długi dostaje czytelny błąd, nie ciche obcięcie; zapytanie gościa bez `num_ctx` dostaje kontekst tego komputera (w API Ollamy `/api/…`; inaczej ustawienie z pliku modelu obeszłoby limit); `keep_alive` innych zastępuje wartość właściciela (5 min) |
| bez pętli | zapytanie przekazane przez inną bramę (`X-LokalneAI-Przekazane: 1`) nie idzie dalej |
| treści | brama nie zapisuje treści zapytań; w kolejce i w zdarzeniach jest tylko komputer, program, model i czas |

**Czego nie ma (świadomie):**

- **Kont dla każdego gościa.** Hasło jest jedno na komputer-gospodarza, wspólne dla wszystkich, którym je przekazano.
  W kolejce widać adres IP pytającego. Zmiana hasła = nowe hasło trzeba przekazać wszystkim gościom.
- **Tajemnicy przed właścicielem.** Szyfrowanie chroni treść w drodze przez sieć, ale komputer, który liczy, widzi
  zapytanie (model musi je przeczytać). Pytań o dane, których właściciel tamtego PC nie powinien widzieć (np. godziny
  z CDE), nie wysyłaj na cudzy komputer.
- **Odczytu haseł pulpitu zdalnego.** Hasła zapisane przez Podłączanie pulpitu zdalnego (`TERMSRV/…`) Windows chroni
  przed programami — hasło gościa wpisuje się raz w Menedżerze poświadczeń Amadeusza, nawet jeśli jest takie samo.
- **Nazwa komputera jest tylko opisem.** Komputer sam podaje swoją nazwę (`X-LokalneAI-Komputer`) i nie da się jej
  sprawdzić. O dostępie decydują hasło gościa i adres IP z podsieci.

## Programy z biblioteką

```csharp
var llm = new OllamaLlmClient(new OllamaOptions
{
    Url = LocalGateway.ChooseUrl(),   // brama okna LokalneAI, gdy działa; inaczej Ollama na tym PC
    ClientName = "Tekla",             // nazwa w kolejce
    Model = "SpeakLeash/bielik-11b-v3.0-instruct:Q4_K_M",
    ContextLength = 16384,
});
```

Program, który łączy się przez bramę, liczy na komputerach z listy „Gdzie liczyć” (główny albo wolny zaznaczony)
i czeka w tej samej kolejce co czat. Z `Model = "domyslny"` liczy modelem domyślnym komputera, który liczy; modele, które
program woli, podaje się w `Headers` jako `X-LokalneAI-Modele` (wyżej). Gdy okno nie działa, `ChooseUrl()` zwraca `http://127.0.0.1:11434` i program łączy się wprost z Ollamą,
tak jak dotąd. Inne języki (Python i inne) wysyłają zwykłe zapytania API Ollamy na `http://127.0.0.1:11435`
albo API OpenAI na `http://127.0.0.1:11435/v1`, z nagłówkiem `X-LokalneAI-Program`. Trasy, nagłówki, kody błędów,
sprawdzone przykłady (PowerShell, curl, Python, OpenAI SDK) i ustawienia gotowych narzędzi (Open WebUI, Continue,
LangChain): [sterowanie.md](sterowanie.md).

Opis bramy: `GET https://<komputer>:11435/lokalneai/info` zwraca bez hasła, tylko w podsieci, opis podstawowy: nazwę,
kartę z pamięcią, kolejkę, gniazda, kontekst i odcisk certyfikatu (`odcisk`). Z dobrym hasłem gościa (i na 127.0.0.1)
dochodzą model domyślny, dozwolone i wczytane modele oraz szybkość. Pola: [sterowanie.md](sterowanie.md#czy-amadeusz-działa).

## Dlaczego tak, a nie inaczej

- **Dlaczego nie samo `OLLAMA_HOST=0.0.0.0`** ([serwer-modelu.md](serwer-modelu.md)). Ollama nie ma haseł ani
  ograniczeń: każdy w sieci może pobierać i usuwać modele, a błędy w samej Ollamie (np. CVE-2026-7482, wyciek pamięci
  bez logowania) stają się widoczne dla całej sieci. Do tego nie da się tego wyłączyć jednym przełącznikiem bez
  restartu Ollamy, a właściciel nie widzi, kto liczy, i nie ma pierwszeństwa. Brama zostawia Ollamę na `127.0.0.1`.
- **Dlaczego nie SSH.** Wymaga instalacji serwera OpenSSH (administrator) oraz kont i kluczy na każdym PC. Daje
  pełną powłokę zamiast samego liczenia. Kolejki i pierwszeństwa też nie rozwiązuje, bo tylko tuneluje port Ollamy.
- **Dlaczego jeden program, a nie osobny serwer i klient.** Serwerem i tak jest Ollama, osobny proces na każdym PC.
  Brama to cienka warstwa przed nią, a okno i tak działa u tych, którzy mają mocne karty. Gdy w biurze stanie
  komputer tylko do liczenia, wystarczy na nim uruchomić okno z zaznaczonym udostępnianiem; tryb bez okna
  (`--serwer`, autostart) to następny krok.
- **Dlaczego Kestrel (ASP.NET Core).** Nie wymaga praw administratora ani rezerwacji adresu (`netsh http urlacl`),
  jak `HttpListener`, a strumieniowanie odpowiedzi działa od razu. Administrator jest potrzebny tylko raz, do zapory.

Podobnie działają inne programy: LM Studio ma „Serve on Local Network” (otwarty serwer w sieci, opcjonalnie z tokenem)
i LM Link (połączenie przez VPN Tailscale, modele innego komputera widoczne jak lokalne). Szczegóły
w [badania/funkcje-aplikacji.md](badania/funkcje-aplikacji.md).

## Kontrola bez klikania

```powershell
# „inny komputer” na tym samym PC: brama 11445 (HTTP dla siebie) + 11446 (HTTPS dla „gości”), hasło tylko w pamięci
LokalneAI.exe --autotest - --udostepnij --port 11445 --haslo proba-123 --zakladka ustawienia --wynik C:\wynik\b
# czat liczony na tamtej bramie (HTTPS, przypięty certyfikat, to samo hasło)
LokalneAI.exe --autotest "Stolica Polski?" --cel 127.0.0.1:11446 --haslo proba-123 --zakladka ustawienia --wynik C:\wynik\a
# kilka komputerów: pierwszy główny, dalej zapasowe (druga brama z --udostepnij --port 11447)
LokalneAI.exe --autotest "Stolica Polski?" --cel 127.0.0.1:11446,127.0.0.1:11448 --haslo proba-123 --wynik C:\wynik\c
```

W kontroli brama bierze dowolny wolny port (albo `--port`), więc nie zajmuje portu otwartego okna. `--udostepnij`
otwiera port „dla innych komputerów” tylko na `127.0.0.1` (o jeden wyżej niż `--port`, przy wolnym porcie — dowolny)
i nie otwiera niczego w sieci. `--haslo` ustawia hasło gościa po obu stronach bez Menedżera poświadczeń (bez niego
`--udostepnij` losuje hasło, którego nikt nie zna); odciski certyfikatów zostają w pamięci. `--cel a,b,c`: pierwszy adres
to komputer główny, pozostałe — zapasowe na to jedno uruchomienie. Brama kontroli nie sięga do komputerów z ustawień
użytkownika i nie bierze „tego komputera” zamiast zajętego głównego, więc wynik zależy tylko od `--cel`; ma zawsze jedno
gniazdo i nie zmienia `OLLAMA_NUM_PARALLEL`. Testy bramy (`GatewayTests`) robią to samo na dwóch bramach w jednym procesie.

## Gdy coś nie działa

| Objaw | Co sprawdzić |
|---|---|
| „Nie ma połączenia z PC-…” | czy tam działa okno LokalneAI z zaznaczonym udostępnianiem; czy na tamtym PC kliknięto „Otwórz port w zaporze”; czy sieć jest prywatna, a nie publiczna (Ustawienia Windows → Sieć) |
| „Szukaj w sieci” nic nie znajduje, a adres działa | brak reguły UDP 11436 albo komputery są w różnych podsieciach; wpisz adres ręcznie |
| „… przyjmuje tylko z podsieci …” | pytający komputer jest w innej podsieci (np. VPN); brama go nie wpuści |
| „… wpuszcza inne komputery tylko z hasłem gościa” / „Złe hasło gościa …” | wpisz hasło tamtego komputera: *Ustawienia → Menedżer poświadczeń*, typ **Amadeusz**, adres = tamten komputer (wiersz sam sprawdza hasło) |
| „Za dużo błędnych haseł …” | 5 złych haseł w 10 minut; popraw hasło i spróbuj po 10 minutach |
| „Certyfikat … jest inny niż przy pierwszym połączeniu” | tamten komputer ma nowy certyfikat (przeinstalowany Amadeusz albo system) albo ktoś się pod niego podszywa; porównaj odcisk z jego Ustawieniami → Udostępnianie i dopiero wtedy wybierz go jako głównego (kółko „główny”) → „Tak” |
| „Nie udało się nawiązać szyfrowanego połączenia …” | na tamtym komputerze jest Amadeusz starszy niż 0.9 (bez szyfrowania) — zaktualizuj go |
| „Nie udostępniam: ustaw hasło dla gości” | wpisz i zapisz hasło dla gości w *Ustawienia → Udostępnianie* |
| „Udostępnianie wyłączone: … adres sieciowy …” | adres tego komputera się zmienił (inna sieć, DHCP, VPN); jeśli to wciąż sieć biura, włącz udostępnianie ponownie |
| „… nie udostępnia teraz modelu …” | właściciel wyłączył przełącznik |
| „Na komputerze … nie ma modelu …” | wybierz z listy model, który tamten komputer ma (albo „domyślny”); pobiera go właściciel u siebie |
| „… przyjmuje od innych komputerów kontekst do 16384 tokenów …” | zmniejsz kontekst albo poproś właściciela o większy „Kontekst tego komputera”; zakładka Code sama schodzi do kontekstu komputera głównego (`MainViewModel.HarnessContextLength`, kontekst z sondy bramy) |
| „Model domyślny na … liczy ze stałym kontekstem …” | zapytanie z modelem „domyślny” chce większego `num_ctx` niż „Kontekst tego komputera” — zmniejsz kontekst albo wybierz model wprost |
| „… nie ma ustawionego modelu domyślnego ani żadnego z modeli z listy pytającego …” / „Model domyślny komputera … nie jest zainstalowany …” | na komputerze, który liczy, ustaw „Model domyślny” (Ustawienia → Udostępnianie) na model z jego Ollamy albo wybierz model wprost |
| „… liczy innym komputerom tylko modele: …” | właściciel ograniczył „Modele, które wolno liczyć innym komputerom”; wybierz „domyślny” albo model z tej listy pod dokładnie tą nazwą |
| „Pole „…” w zapytaniu: nazwy pól pisz małymi literami …” / „… występuje w zapytaniu dwa razy” | program wysyła pola JSON z wielkimi literami albo podwójnie (także w `options`); popraw zapytanie |
| zapytanie liczy inny komputer niż główny | główny był zajęty długim zadaniem albo nie obsłuży zapytania (model, karta, kontekst) — kto liczył, mówi nagłówek `X-LokalneAI-Liczyl` i stan „na <komputer>” w kolejce |
| „Gniazda: … Zapisałem OLLAMA_NUM_PARALLEL …” | Ollama czyta zmienną przy starcie: ikona lamy w zasobniku → Quit Ollama, potem uruchom ją ponownie |
| „Brama nie wystartowała na porcie 11435” | port zajęty przez inny program; zmień port w Ustawieniach (na wszystkich komputerach) |
