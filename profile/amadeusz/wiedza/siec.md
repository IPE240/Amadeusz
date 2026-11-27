# Gdzie liczyć: lista komputerów, pole licz, komputer główny, liczenie na innym komputerze

**Ustawienia → Gdzie liczyć** to jedna lista komputerów. Pierwszy wiersz to „Ten komputer”, niżej inne: adres (nazwa, np. PC-ODS12, albo IP), **Sprawdź** i ×; „+” dodaje wiersz, **Szukaj w sieci** → **Dodaj** dopisuje znaleziony komputer odznaczony. Pole **licz** = na tym komputerze wolno liczyć (zamiast zajętego głównego i dla podagentów). Kółko **główny** = tu zapytania idą najpierw; wybór go sprawdza i pyta o jego hasło gościa (Menedżer poświadczeń, typ „Amadeusz”). Głównego nie da się odznaczyć. Rozmowa zostaje na Twoim PC: komputer, który liczy, dostaje całe zapytanie i niczego nie zapisuje. Pod listą: „Ostatnio liczył: PC-B — Code, 14:05” (kto policzył, osobno dla każdego programu).

# Potwierdzanie nowego komputera: odcisk certyfikatu, „Tak, odciski są takie same”

Nowy komputer na liście jest odznaczony i nic do niego nie idzie. Zaznaczenie „licz” albo „główny” pokazuje okno: nazwę, którą komputer podał, adres i pełny odcisk certyfikatu. Porównaj go z Ustawieniami → Udostępnianie na tamtym komputerze; domyślnie „Nie”, a dopiero „Tak” zaznacza wiersz i zapisuje odcisk (confirmedFingerprint). Przed potwierdzeniem nie idzie tam ani zapytanie, ani hasło gościa. Zmiana certyfikatu sama odznacza wiersz — zaznacz go znowu i porównaj nowy odcisk. Po aktualizacji z 0.9.0 komputery, z którymi już się łączono (odcisk w gatewayPins), są potwierdzone.

# Który komputer liczy: główny zajęty, wolny zapasowy, X-LokalneAI-Liczyl

Zasada (2026-11-26): tego, co się liczy, nic nie przerywa, a nowe zapytanie nie czeka na komputer zajęty długim zadaniem. Brama Twojego PC wybiera: (1) główny, gdy wolny; (2) inny wolny zaznaczony, który ma już model w pamięci karty; (3) główny zajęty krócej niż 5 s, gdy nikt u niego nie czeka; (4) inny wolny, choćby musiał wczytać model; (5) najkrótsza kolejka; (6) nikt nie obsłuży — główny. Kto policzył: nagłówek odpowiedzi `X-LokalneAI-Liczyl`, a w kolejce stan „na <komputer>”. Listy modeli (/api/tags, /api/ps) daje zawsze główny.

# Kiedy komputer z listy nie liczy: brak modelu, karta, kontekst, odrzucone hasło gościa

Komputer obsłuży zapytanie, gdy: odpowiada i udostępnia; przyjął hasło gościa; ma model — wpisany wprost pod dokładnie tą nazwą z Ollamy (równoważne tylko `:latest`), a „domyślny” pod nazwą z jego ustawień albo z listy pytającego; model z kontekstem mieści się w jego karcie z zapasem 40% (u głównego nie sprawdzane; bez num_ctx szacunek z kontekstem 4096); przyjmuje taki kontekst. Komputer, który odrzucił hasło gościa, jest pomijany przez 5 minut — zapisanie hasła albo zmiana ustawień zaczyna od nowa. Hasło innego komputera: Ustawienia → Menedżer poświadczeń, typ „Amadeusz”.

# Model „domyślny” (domyslny): model domyślny komputera, który liczy, stały kontekst

Pozycja **domyślny** na górze listy modeli (w zapytaniu model `domyslny`) = model domyślny komputera, który liczy. Jego brama wstawia swój „Model domyślny” (Ustawienia → Udostępnianie) i stały „Kontekst tego komputera”, więc Ollama nie przeładowuje modelu przy zmianie pytającego; większy num_ctx = błąd 400. Komputer bez modelu domyślnego bierze pierwszy zainstalowany model z listy pytającego (nagłówek `X-LokalneAI-Modele`: „modele” z profil.json umiejętności i qwen3.5:9b; `qwen3.5:9b` pasuje też do `qwen3.5:9b-q4_K_M`), a bez niej model już wczytany. Po aktualizacji z 2026-11-26 każda instalacja raz przełącza się na „domyślny”. Model wybrany wprost (np. do porównań) działa jak dotąd: dokładna nazwa, kontekst do limitu.

# Udostępnianie tego komputera innym (hasło gości, przełącznik, zapora, limit kontekstu)

Na mocnym komputerze, **Ustawienia → Udostępnianie**: (1) **Wylosuj hasło** (pokazane raz, „Kopiuj”) albo wpisz **Hasło dla gości** (min. 8 znaków) i **Zapisz hasło** — hasło gościa musi być inne niż hasło do Windows i pulpitu zdalnego, bo dostają je koledzy; bez hasła przełącznik się nie włączy; (2) zaznacz „Pozwalaj na przeliczanie zapytań z innych komputerów”; (3) **Otwórz port w zaporze…** i UAC (raz); (4) program musi działać — wystarczy w zasobniku. Brama wpuszcza tylko podsieć, tylko liczenie (bez pobierania i usuwania modeli). „Kontekst tego komputera” (domyślnie 16384) to limit dla innych: większe zapytanie dostaje błąd. Właściciel widzi treść zapytań — nie wysyłaj na cudzy PC danych osobowych (np. godzin z CDE).

# Udostępnianie: Kontekst tego komputera, Gniazda (OLLAMA_NUM_PARALLEL), Model domyślny, dozwolone modele

W Ustawieniach → Udostępnianie: **Kontekst tego komputera** (dawniej „Największy kontekst dla innych”) — limit kontekstu od innych i stały kontekst modelu „domyślny”. **Gniazda** (auto albo 1–4) — ile zapytań naraz liczy Ollama; auto = 1 poniżej 12 GB pamięci karty, 2 od 12 GB, 4 od 24 GB. Program zapisuje zmienną OLLAMA_NUM_PARALLEL; Ollamę trzeba wtedy zamknąć (ikona lamy → Quit Ollama) i uruchomić ponownie. **Model domyślny** — nim ten komputer liczy zapytania z modelem „domyślny”; „z listy umiejętności” = pierwszy z listy pytającego. **Modele, które wolno liczyć innym komputerom** — wszystkie zaznaczone = bez ograniczeń; model domyślny zawsze dozwolony; gość z innym modelem dostaje błąd 400.

# Co inne komputery widzą bez hasła gościa (lokalneai/info, model domyślny, wczytany model)

Komputer z podsieci bez hasła gościa widzi w opisie bramy (`/lokalneai/info`) i w „Szukaj w sieci” tylko: nazwę, wersję, port, udostępnianie, szyfrowanie i odcisk, kartę z pamięcią i temperaturą, gniazda, kolejkę (liczy, czeka, od ilu sekund) i kontekst. Model domyślny, dozwolone i wczytane modele oraz szybkość (`model_domyslny`, `modele`, `wczytane`, `tokeny_na_s`) widać tylko na tym komputerze (127.0.0.1) i z dobrym hasłem gościa — inaczej każdy w sieci wiedziałby, kto i kiedy używa AI (decyzja z 2026-11-26). Złe hasło przy opisie liczy się do przerwy (5 złych w 10 min). Gość widzi i liczy tylko dozwolone modele (/api/show innego — 403), a jego zapytanie bez num_ctx dostaje kontekst tego komputera.

# Hasło gościa, szyfrowanie i zmiana adresu sieciowego

Inne komputery łączą się tylko przez **HTTPS**, TLS 1.2 albo 1.3 (certyfikat samopodpisany tego PC, odcisk w Ustawieniach → Udostępnianie) i tylko z **hasłem gościa**. Gość potwierdza odcisk przed pierwszym połączeniem; inny certyfikat = połączenie przerwane przed wysłaniem hasła („Certyfikat … jest inny”) — zaufaj nowemu tylko po porównaniu odcisku. 5 złych haseł z jednego komputera w 10 min = 10 min przerwy. Brama słucha tylko na kartach sieci lokalnej z prywatnym IPv4, nie przez VPN. **Zmiana adresu sieciowego (inna sieć, DHCP) sama wyłącza udostępnianie** — trzeba je świadomie włączyć ponownie. Hasła innych komputerów: Ustawienia → Menedżer poświadczeń, typ „Amadeusz”; hasło zapisane pod nazwą komputera idzie pod jego inny adres (np. IP) tylko wtedy, gdy oba adresy mają ten sam przypięty certyfikat.

# Limity dla gości i Ollama widoczna w sieci (OLLAMA_HOST, num_predict, 10 minut)

Zapytanie innego komputera: w options zostają tylko temperature, top_p, top_k, min_p, repeat_penalty, repeat_last_n, presence_penalty, frequency_penalty, seed, stop, num_ctx i num_predict (np. num_gpu brama usuwa); odpowiedź najwyżej 4096 tokenów (num_predict, w API OpenAI max_tokens); liczenie najwyżej 10 minut, potem 503 „liczyło się dłużej niż”; najwyżej 64 połączenia naraz. Ollama ma słuchać tylko na 127.0.0.1: gdy zmienna OLLAMA_HOST wskazuje np. 0.0.0.0 albo port Ollamy odpowiada na adresie karty, okno ostrzega „Ollama jest dostępna w sieci z pominięciem Amadeusza…” i nie udostępnia. Usuń OLLAMA_HOST, uruchom Ollamę ponownie i kliknij „Sprawdź ponownie” (Ustawienia → Udostępnianie).

# Kolejka: kto liczy, kto czeka, pierwszeństwo, Odrzuć

**Ustawienia → Kolejka** pokazuje każde zapytanie: kto (ten komputer albo NAZWA-PC z adresem IP), program (Czat, Code: tekla, Podagent 2…), model i stan (czeka / liczy / na <komputer>, sekundy). Ollama liczy naraz tyle zapytań, ile ma gniazd (na karcie 8 GB — jedno), reszta czeka w bramie. Zapytania z tego komputera mają pierwszeństwo; zapytanie innego komputera po 60 s czekania wraca do kolejności przyjścia. Z innych komputerów może czekać najwyżej 8 zapytań (dziewiąte: „kolejka pełna”). **Odrzuć** przerywa zapytanie innego komputera. Czat pokazuje „Czeka w kolejce — przed nim: …”.

# Liczniki tokenów w kolejce: który komputer ile tokenów, Resetuj

Pod kolejką: „Tokeny policzone na tym komputerze” — wiersz na każdy komputer, który pytał (i „ten komputer”): liczba zapytań, ile model przeczytał (prompt) i napisał, suma, ostatnio; przy kilku wierszach „Razem”. Liczby są dokładne, z odpowiedzi Ollamy (prompt_eval_count, eval_count). Zapytanie przekazane przez „Gdzie liczyć” liczy komputer, który je policzył. Sumy zostają po zamknięciu (`%APPDATA%\LokalneAI\tokeny.json`). **Resetuj** zeruje i liczy od teraz.

# Jak komputer się przedstawia: nazwa czy adres IP

Inny komputer widzi w kolejce i licznikach nazwę Windows pytającego PC i jego adres IP, np. „PC-ODS12 (10.0.0.5)”. Nazwę wysyła nagłówek `X-LokalneAI-Komputer`: ustawia go brama przy „Gdzie liczyć” i zakładka Code przy podagentach. Program podpięty wprost do cudzej bramy bez tego nagłówka widnieje jako sam adres IP. Nazwa to podpis, nie uwierzytelnienie — o dostępie decyduje adres z podsieci.

# Podagenci: komputery dla podagentów, zlec_podagentowi, Przerwij

Zakładka Code może zlecać części pracy podagentom (narzędzie `zlec_podagentowi`): osobne sesje z własnym modelem, liczone równolegle; podagent nie widzi rozmowy, dostaje tylko zadanie. Komputery: zaznaczone („licz”) na liście **Ustawienia → Gdzie liczyć**, także „Ten komputer”. Tamte komputery muszą udostępniać model. Program sam wybiera najmniej obciążony komputer i model mieszczący się w jego karcie. W trakcie każdy podagent to kafelek nad polem polecenia z przyciskiem **Przerwij**; potem rozwijany wpis z przebiegiem.

# Gniazda, pamięć karty i pamięć podręczna promptu: pomiar na RTX 4060 8 GB

Pomiar z 2026-11-26 (RTX 4060 8 GB, Ollama 0.40.18, qwen3.5:9b-q4_K_M). Dwóch pytających na zmianę nie traci pamięci podręcznej promptu: Ollama zachowuje stan bezczynnego gniazda, więc powtórzony prompt 2212 tokenów czyta w 0,06 s zamiast 1,2 s, także gdy w międzyczasie liczyła cudzy. Pamięć: 1 gniazdo i 8k — 5,95 GB (88% modelu na karcie), 2 gniazda i 8k — 6,25 GB (84%), 1 gniazdo i 16k — 6,23 GB (84%), 2 gniazda i 16k — 6,84 GB (76%). Gniazdo dokłada tylko pamięć kontekstu, ale na 8 GB drugie spycha więcej modelu na procesor — dlatego „auto” daje 1 gniazdo poniżej 12 GB. Kart od 12 GB nie mierzono.
