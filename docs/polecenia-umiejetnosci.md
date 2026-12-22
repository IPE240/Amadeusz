# Polecenia umiejętności (dokumentacja generowana)

> **Plik generowany — nie edytuj go ręcznie.** Źródło: foldery `profile\<umiejętność>\` (`profil.json`, `narzedzia.json`).
> Po zmianie umiejętności odtwórz go w repozytorium: `dotnet run --project LokalneAI.Eval -- polecenia`. Test `PoleceniaUmiejetnosciTests`
> porównuje ten plik z umiejętnościami i nie przechodzi, gdy jest nieaktualny.

Spis dla programisty wtyczki ([wtyczki.md](wtyczki.md)): jakie polecenia model może wywołać w każdej umiejętności, z jakimi
parametrami, i co umiejętność pozwala (chmura, internet). **Polecenia gospodarza** wykonuje program, który osadza bibliotekę
(wykonawca `IToolExecutor`) — biblioteka tylko sprawdza argumenty ze schematem i przepuszcza wywołanie przez strażnika
bezpieczeństwa. **Narzędzia wbudowane** wykonuje sama biblioteka. Format plików umiejętności: [profile.md](profile.md).

- **Zmienia** — pole `zmienia_model`: sesja woła `SessionOptions.ConfirmMutation` przed każdym wywołaniem. Wykonawca, który
  implementuje `IConfirmingExecutor` (pliki i PowerShell, Office, OCR i PDF), ocenia każde wywołanie sam po argumentach — wtedy
  to pole się nie liczy. Program bez okna zgody odmawia każdej zmiany (`ConfirmMutation` zwraca `false`).
- **Kończy turę** — pole `konczy_ture`: w trybie `zakonczenie: mieszane` udane wywołanie kończy turę bez kolejnego kroku modelu.
- **chmura** — dostawcy w chmurze, którym wolno wysłać rozmowę z tą umiejętnością; bez pola — tylko modele lokalne.
  Kilka umiejętności naraz = część wspólna (`HarnessProfile.Combine`).
- **narzedzia_sql** — polecenia, których argument `sql` przechodzi dodatkowo przez `SqlGuard` i reguły SQL umiejętności;
  wykonuje je `PostgresReadOnlyExecutor` (transakcja READ ONLY).

## Spis

| Umiejętność | Polecenia gospodarza | Wbudowane | chmura | internet |
|---|---|---|---|---|
| [amadeusz](#amadeusz) | 5 | `szukaj_wiedzy` | `anthropic` | nie |
| [cde](#cde) | 1 | `kalkulator`, `szukaj_wiedzy` | `anthropic` | nie |
| [cfd](#cfd) | 9 | `szukaj_wiedzy` | — (tylko modele lokalne) | nie |
| [cs_ifc](#cs_ifc) | 0 | `szukaj_wiedzy`, `kalkulator` | — (tylko modele lokalne) | tak |
| [cs_konstrukcja](#cs_konstrukcja) | 0 | `szukaj_wiedzy`, `kalkulator` | — (tylko modele lokalne) | nie |
| [cs_polaczenia](#cs_polaczenia) | 0 | `szukaj_wiedzy`, `kalkulator` | — (tylko modele lokalne) | nie |
| [cs_program](#cs_program) | 0 | `szukaj_wiedzy`, `kalkulator` | — (tylko modele lokalne) | nie |
| [cs_robot](#cs_robot) | 0 | `szukaj_wiedzy`, `kalkulator` | — (tylko modele lokalne) | tak |
| [cs_rysunki](#cs_rysunki) | 0 | `szukaj_wiedzy`, `kalkulator` | — (tylko modele lokalne) | nie |
| [cs_statyka](#cs_statyka) | 0 | `szukaj_wiedzy`, `kalkulator` | — (tylko modele lokalne) | nie |
| [czytanie](#czytanie) | 3 | — | `anthropic`, `openai`, `google` | tak |
| [formatowanie](#formatowanie) | 0 | — | `anthropic`, `openai`, `google` | tak |
| [komputer](#komputer) | 11 | `szukaj_wiedzy` | `anthropic`, `openai`, `google` | tak |
| [mkk](#mkk) | 0 | `szukaj_wiedzy`, `kalkulator` | — (tylko modele lokalne) | tak |
| [ocr](#ocr) | 7 | `szukaj_wiedzy` | — (tylko modele lokalne) | nie |
| [office](#office) | 20 | `szukaj_wiedzy` | — (tylko modele lokalne) | nie |
| [pliki](#pliki) | 6 | — | `anthropic`, `openai`, `google` | tak |
| [rfem](#rfem) | 16 | `szukaj_wiedzy`, `kalkulator` | — (tylko modele lokalne) | tak |
| [tablice](#tablice) | 0 | `szukaj_wiedzy`, `kalkulator` | — (tylko modele lokalne) | nie |
| [tekla](#tekla) | 23 | `szukaj_wiedzy` | `anthropic`, `openai`, `google` | tak |
| [tlumaczenie](#tlumaczenie) | 0 | `szukaj_wiedzy` | — (tylko modele lokalne) | nie |
| [transmittalmaster](#transmittalmaster) | 4 | `szukaj_wiedzy` | — (tylko modele lokalne) | nie |
| [whiteboard](#whiteboard) (ukryta) | 2 | `kalkulator` | `anthropic`, `openai`, `google` | nie |

## Narzędzia wbudowane

Wykonuje je biblioteka (`BuiltInTools`); program-gospodarz ich nie obsługuje. Umiejętność włącza `szukaj_wiedzy`
i `kalkulator` polem `narzedzia_wbudowane`; pozostałe dokłada sesja według opcji gospodarza.

| Narzędzie | Opis | Parametry | Kiedy model je ma |
|---|---|---|---|
| `szukaj_wiedzy` | Szuka w notatkach z wiedzą profilu, gdy nie znasz pojęcia, zasady albo nazwy. Zwraca najlepsze fragmenty (domyślnie 3; „ile” do 8, gdy porównujesz kilka pozycji naraz). | `fraza` (`string`, wymagany) — kilka słów kluczowych po polsku<br>`ile` (`integer`) — ile fragmentów zwrócić: domyślnie 3, najwyżej 8 (więcej przy porównaniu albo zestawieniu kilku pozycji) | `narzedzia_wbudowane` w `profil.json` |
| `kalkulator` | Dokładnie liczy wyrażenie. Używaj do KAŻDEGO rachunku, którego nie zrobiła baza (nigdy nie licz w pamięci). | `wyrazenie` (`string`, wymagany) — np. (7,5+8+6,5)/3 albo suma(7,5; 8; 6,5) albo zaokraglij(845/8; 2) | `narzedzia_wbudowane` w `profil.json` |
| `szukaj_w_internecie` | Szuka w internecie (aktualne informacje, normy, producenci, ceny, dokumentacja programów). Zwraca tytuły, adresy i krótkie opisy stron. | `fraza` (`string`, wymagany) — kilka słów, jak w wyszukiwarce | `"internet": true` w `profil.json`, `HarnessProfile.WithInternet()` i `SessionOptions.Web` |
| `czytaj_strone` | Czyta stronę internetową jako tekst (adres z wyników wyszukiwania albo od użytkownika). Długie strony w częściach: od_znaku. | `adres` (`string`, wymagany) — pełny adres https://…<br>`od_znaku` (`integer`) — od którego znaku czytać (domyślnie 0) | jak wyżej |
| `zlec_podagentowi` | Zleca część pracy podagentowi: osobnemu asystentowi z własnym modelem (zwykle na innym komputerze), który nie widzi tej rozmowy. Kilka zleceń w jednym kroku liczy się równolegle. Wynik wraca jak z narzędzia. | `zadanie` (`string`, wymagany) — samodzielny opis: co zrobić, gdzie (ścieżki, numery), co i w jakiej postaci oddać<br>`umiejetnosci` (`string`) — umiejętności podagenta po przecinku (z listy w sekcji Podagenci); puste = program dobierze<br>`kontekst` (`string`) — dane do zadania (fragmenty wyników, listy, liczby); puste = brak | `SessionOptions.SubAgents` (gospodarz podagentów) |
| `znajdz_umiejetnosc` | Wyszukiwarka w niewłączonych umiejętnościach Amadeusza (karty, wiedza, polecenia), jak Google: zwraca krótkie fragmenty z numerami i umiejętności z pasującymi poleceniami. Niczego nie włącza. | `zadanie` (`string`, wymagany) — kilka słów kluczowych, np. Wx IPE 200, lista plików w folderze, pręty modelu RFEM, mail w Outlooku | `SessionOptions.SkillCatalog` (katalog niewłączonych umiejętności) |
| `wlacz_umiejetnosci` | Prosi użytkownika (przycisk w rozmowie) o włączenie umiejętności znalezionych przez znajdz_umiejetnosc. Po zgodzie program je włącza i sam ponawia polecenie użytkownika. | `umiejetnosci` (`string`, wymagany) — nazwy po przecinku, dokładnie z wyniku znajdz_umiejetnosc<br>`powod` (`string`, wymagany) — jedno zdanie dla użytkownika: czego brakuje i co ta umiejętność da | jak wyżej |
| `czytaj_z_umiejetnosci` | Czyta cały fragment niewłączonej umiejętności z wyniku znajdz_umiejetnosc (np. wiersz tablic, zasadę, opis polecenia) — bez włączania umiejętności. | `fragment` (`string`, wymagany) — numer z nawiasu w wyniku znajdz_umiejetnosc, np. tablice#12 | jak wyżej |
| `wylacz_umiejetnosci` | Wyłącza umiejętności dołączone w tej rozmowie, gdy nie są już potrzebne (zwalnia kontekst; od następnego polecenia). Bez pytania użytkownika. | `umiejetnosci` (`string`, wymagany) — nazwy po przecinku, z listy dołączonych<br>`powod` (`string`) — jedno zdanie: dlaczego już niepotrzebne | `SessionOptions.SkillCatalog` implementujący `ISkillRemoval` |

## amadeusz

Sam Amadeusz (LokalneAI): obsługa okna i ustawień, porty i zapora, brama HTTP (API Ollamy i OpenAI), podpinanie innych programów i skryptów, liczenie na innym komputerze, kontrola bez klikania (--autotest), pliki ustawień, umiejętności i instalacja. Model szuka w wiedzy, czyta stan, ustawienia (bez danych logowania), listę umiejętności i dzienniki Amadeusza i przełącza umiejętności albo profil (za zgodą). Ustawień, plików ani programu nie zmienia. Dane Amadeusza nie idą do Gemini ani GPT: tylko modele lokalne i Claude.

Folder: [profile/amadeusz](../profile/amadeusz).

| Ustawienie | Wartość |
|---|---|
| `chmura` | `anthropic` |
| `internet` | nie |
| `modele` | `qwen3.5:9b` |
| `zakonczenie` | `model` |
| `max_krokow` | 8 |
| `narzedzia_wbudowane` | `szukaj_wiedzy` |
| `narzedzia_sql` | — |

| Polecenie | Opis | Parametry | Zmienia | Kończy turę |
|---|---|---|---|---|
| `stan_amadeusza` | Stan Amadeusza teraz: wersja, model i gdzie liczy, brama (port, udostępnianie w sieci), internet, zaznaczone umiejętności i profil, uprawnienia zakładki Code, dozwolone foldery i folder bieżący, komputery zaznaczone w „Gdzie liczyć”, modele na liście. Tylko odczyt. | — | nie | nie |
| `ustawienia_amadeusza` | Ustawienia Amadeusza (pola z ustawienia.json, bez danych logowania), wszystkie albo wybrane. Tylko odczyt — zmienia je użytkownik w oknie Ustawień. | `pola` (`string`) — nazwy pól po przecinku, np. gatewayPort, shareOnLan, computeOn; puste = wszystkie | nie | nie |
| `umiejetnosci_amadeusza` | Bez nazwy: lista umiejętności (opis, czy zaznaczona, czy ma polecenia, internet, chmura) i profili (zestawów umiejętności). Z nazwą: szczegóły jednej umiejętności — opis, polecenia, zasady. Tylko odczyt. | `nazwa` (`string`) — nazwa umiejętności, np. tekla; puste = lista wszystkich | nie | nie |
| `dziennik_amadeusza` | Ostatnie linie dziennika Amadeusza: bledy (błędy programu) albo bezpieczenstwo (blokady strażnika). Tylko odczyt. | `dziennik` (`string`, wymagany, jedna z: `bledy`, `bezpieczenstwo`)<br>`linie` (`integer`) — ile ostatnich linii, 1–100; domyślnie 20 | nie | nie |
| `wybierz_umiejetnosci` | Przełącza umiejętności w zakładce Code (jak zaznaczenie na liście nad rozmową) albo wybiera profil (zestaw umiejętności). Zmiana działa od następnego polecenia użytkownika; rozmowa trwa dalej. | `umiejetnosci` (`string`) — nazwy po przecinku, np. tekla, pliki<br>`tryb` (`string`, jedna z: `ustaw`, `dodaj`, `usun`) — ustaw = dokładnie te (domyślnie), dodaj = dołącz do zaznaczonych, usun = odznacz<br>`profil` (`string`) — nazwa profilu z listy, np. Biuro — zamiast umiejętności | tak | nie |

## cde

Pytania o dane biura w bazie CDE (godziny, projekty, tony stali). Model pisze SQL tylko do odczytu, liczy baza.

Folder: [profile/cde](../profile/cde).

| Ustawienie | Wartość |
|---|---|
| `chmura` | `anthropic` |
| `internet` | nie |
| `modele` | `qwen3.5:9b` |
| `zakonczenie` | `model` |
| `max_krokow` | 12 |
| `narzedzia_wbudowane` | `kalkulator`, `szukaj_wiedzy` |
| `narzedzia_sql` | `zapytanie_sql` |
| `sql_zabronione` | `timesheet.entry`, `timesheet.overlap_mark`, `people.`, `org.`, `change.`, `audit.`, `agent.`, `crm.party_alias`, `ingest.raw_row`, `szpieg2.`, `fin.`, `pg_catalog.pg_authid`, `pg_shadow`, `author_raw`, `checker_raw`, `text_md` |
| `sql_reguly` | `v_my_hours` wymaga `{{ja}}` |
| `sprawdzaj_liczby` | tak |
| `poswiadczenie` | `cde` (nazwa wpisu PostgreSQL w Menedżerze poświadczeń okna Amadeusza) |

| Polecenie | Opis | Parametry | Zmienia | Kończy turę |
|---|---|---|---|---|
| `zapytanie_sql` | Wykonuje jedno zapytanie SELECT (PostgreSQL 15) w bazie CDE biura ODS, tylko do odczytu, i zwraca wiersze. Wszystkie rachunki (SUM, COUNT, ROUND, AVG) wykonuj w SQL, nigdy w pamięci. Używaj tylko relacji z karty bazy i zawsze aliasów tabel. Godziny osoby tylko z timesheet.v_my_hours z filtrem person_id = '{{ja}}'. Przy listach dodawaj ORDER BY i LIMIT. | `sql` (`string`, wymagany) — jedno zapytanie SELECT (PostgreSQL 15)<br>`cel` (`string`, wymagany) — po co to zapytanie, jednym zdaniem | nie | nie |

## cfd

Wiatr z RWIND (CFD): prowadzi krok po kroku od folderu z wynikami RWIND i modelem RFEM 6 do podglądu 3D ciśnień w jednym pliku HTML (Edge, Chrome, bez internetu). Potem liczby dla powierzchni, największe ssanie i docisk, tabela do Excela i siły na sektory. Polecenia wykonuje skrypt C:\ODS\cfd_prezentacja\amadeusz.py (Python).

Folder: [profile/cfd](../profile/cfd).

| Ustawienie | Wartość |
|---|---|
| `chmura` | — (tylko modele lokalne) |
| `internet` | nie |
| `modele` | `qwen3.5:9b` |
| `zakonczenie` | `model` |
| `max_krokow` | 8 |
| `narzedzia_wbudowane` | `szukaj_wiedzy` |
| `narzedzia_sql` | — |

| Polecenie | Opis | Parametry | Zmienia | Kończy turę |
|---|---|---|---|---|
| `cfd_wybierz_folder` | Otwiera okno wyboru folderu, w którym użytkownik wskazuje folder z wynikami RWIND i modelem RFEM. Użyj, gdy użytkownik nie podał ścieżki. Czeka, aż użytkownik wybierze. | — | nie | nie |
| `cfd_wybierz_plik` | Otwiera okno wyboru pliku: model RFEM 6 (.rf6 albo tablice .xlsx) albo plik podziału na sektory (.json). | `rodzaj` (`string`, wymagany, jedna z: `model`, `sektory`) — model = plik modelu RFEM, sektory = plik podziału na sektory | nie | nie |
| `cfd_sprawdz` | Sprawdza folder: jakie są wyniki RWIND (także w pliku projektu .rws3) i model RFEM, czy do siebie pasują (sam poprawia obrót, przesunięcie, jednostki), ile potrwa budowa podglądu. Gdy modelu nie ma albo nie pasuje, mówi, o co zapytać. Pierwsze polecenie po poznaniu folderu. | `folder` (`string`, wymagany) — pełna ścieżka folderu z wynikami RWIND (podfoldery też są przeszukiwane)<br>`model` (`string`) — pełna ścieżka pliku .rf6 albo .xlsx, tylko gdy wynik o nią prosi albo użytkownik ją podał | nie | nie |
| `cfd_zbuduj_podglad` | Buduje podgląd 3D ciśnień (plik HTML w Dokumenty\CFD_wyniki) i otwiera go w przeglądarce. Wołaj po cfd_sprawdz i zgodzie użytkownika, z folder i model z wyniku cfd_sprawdz. | `folder` (`string`, wymagany) — folder z wynikami RWIND<br>`model` (`string`) — plik modelu z wyniku cfd_sprawdz<br>`tytul` (`string`) — tytuł strony, tylko gdy użytkownik go poda<br>`wiatr` (`array<integer>`) — kierunki wiatru w stopniach, tylko gdy użytkownik chce wybrane, np. [90]<br>`sektory` (`string`) — pełna ścieżka gotowego pliku podziału na sektory (.json) od użytkownika<br>`sektory_z_wzoru` (`boolean`) — true = użyj sektorów zapisanych przez cfd_sektor albo wzoru z cfd_sektory_wzor (zapisane sektory i tak dołączają się same)<br>`bez_modelu` (`boolean`) — true = podgląd bez modelu RFEM, gdy wynik tak proponuje i użytkownik się zgodził (wtedy bez model) | nie | nie |
| `cfd_otworz` | Otwiera jeszcze raz ostatnio zbudowany podgląd 3D w przeglądarce. | — | nie | nie |
| `cfd_cisnienie` | Liczby ciśnienia wiatru z RWIND: dla podanych powierzchni RFEM, największe ssanie i docisk albo tabela wszystkich powierzchni do Excela. | `folder` (`string`, wymagany) — folder z wynikami RWIND<br>`model` (`string`) — plik modelu z wyniku cfd_sprawdz<br>`co` (`string`, wymagany, jedna z: `powierzchnie`, `najwieksze`, `wszystkie`) — powierzchnie = podane numery, najwieksze = największe ssanie i docisk, wszystkie = tabela Excel<br>`powierzchnie` (`string`) — numery powierzchni RFEM, np. "1787" albo "1787 1790-1795"<br>`wiatr` (`array<integer>`) — tylko te kierunki wiatru w stopniach, np. [225]<br>`bez_modelu` (`boolean`) — true = bez modelu RFEM, gdy podgląd zbudowano z bez_modelu=true | nie | nie |
| `cfd_sektor` | Zapisuje sektor (selekcję, grupę) z podanych przez użytkownika numerów powierzchni pod nazwą, np. dach = 1, 2, 7, 15. Ten sam numer w nowym sektorze jest przenoszony ze starego. usun=true usuwa sektor; bez nazwy i numerów pokazuje sektory projektu. Podgląd 3D pokazuje sektory, pozwala je włączać i wyłączać i liczy siły Fx, Fy, Fz. | `folder` (`string`, wymagany) — folder z wynikami RWIND<br>`model` (`string`) — plik modelu z wyniku cfd_sprawdz<br>`nazwa` (`string`) — nazwa sektora od użytkownika, np. dach<br>`powierzchnie` (`string`) — numery powierzchni od użytkownika, np. "1,2,7,15" albo "20-35"<br>`usun` (`boolean`) — true = usuń sektor o tej nazwie<br>`bez_modelu` (`boolean`) — true = bez modelu RFEM, gdy podgląd zbudowano z bez_modelu=true | nie | nie |
| `cfd_sektory_wzor` | Przygotowuje wzór podziału na sektory liniami cięcia (z wymiarami modelu) i otwiera go w Notatniku. Tylko gdy użytkownik chce dzielić liniami, a nie numerami powierzchni (numery: cfd_sektor). | `folder` (`string`, wymagany) — folder z wynikami RWIND<br>`model` (`string`) — plik modelu z wyniku cfd_sprawdz | nie | nie |
| `cfd_instaluj` | Instaluje brakujące biblioteki Pythona (numpy, openpyxl, olefile) potrzebne do liczenia. Tylko gdy wynik o to prosi i użytkownik się zgodził. | — | tak | nie |

## cs_ifc

IFC w CS-check: import z Tekli, Advance Steel i Revita, geometria (bliźniak analityczny pręta i blachy, CSG-first, IfcOpenShell i web-ifc), jednostki (IFC w mm, programy obliczeniowe w m), psety eksportu wzbogaconego IFC, katalog i nazwy profili, dopisywanie psetów, ocena IFC z BUDOWY. Model szuka w dokumentacji z repozytorium CS i odpowiada; nie wykonuje poleceń.

Folder: [profile/cs_ifc](../profile/cs_ifc).

| Ustawienie | Wartość |
|---|---|
| `chmura` | — (tylko modele lokalne) |
| `internet` | tak |
| `modele` | `qwen3.5:9b` |
| `zakonczenie` | `model` |
| `max_krokow` | 8 |
| `narzedzia_wbudowane` | `szukaj_wiedzy`, `kalkulator` |
| `narzedzia_sql` | — |

Bez poleceń gospodarza: sama wiedza i zasady (narzędzia wbudowane wyżej).

## cs_konstrukcja

Rozumienie konstrukcji w CS-check: klasyfikacja elementów (klasa_p1..p4, rola pręta w zespole, typ zespołu: słup, belka, rygiel, kratownica, stężenia, balustrada, drabina, krata), podobieństwo i wzorce, zespoły montażowe i element wiodący, osie i poziomy konstrukcyjne, płaszczyzny i połacie, obiekty i segmenty dylatacyjne, interpretacja wyników. Model szuka w dokumentacji z repozytorium CS i odpowiada; nie wykonuje poleceń.

Folder: [profile/cs_konstrukcja](../profile/cs_konstrukcja).

| Ustawienie | Wartość |
|---|---|
| `chmura` | — (tylko modele lokalne) |
| `internet` | nie |
| `modele` | `qwen3.5:9b` |
| `zakonczenie` | `model` |
| `max_krokow` | 8 |
| `narzedzia_wbudowane` | `szukaj_wiedzy`, `kalkulator` |
| `narzedzia_sql` | — |

Bez poleceń gospodarza: sama wiedza i zasady (narzędzia wbudowane wyżej).

## cs_polaczenia

Połączenia w CS-check: śruby, otwory i zestawy śrubowe, strefy i typy połączeń (doczołowe, zakładkowe, skośne), zestawy końców prętów, wspólne krawędzie i przewidywanie spoin (grubość 0,5 cieńszej ścianki), spoiny rzeczywiste ze źródeł (model, rysunki, uwagi ogólne), sztywność połączeń doczołowych i zakładkowych, katalog połączeń, IDEA StatiCa (REST API, siły z RFEM, dopasowanie węzłów). Model szuka w dokumentacji z repozytorium CS i odpowiada; nie wykonuje poleceń.

Folder: [profile/cs_polaczenia](../profile/cs_polaczenia).

| Ustawienie | Wartość |
|---|---|
| `chmura` | — (tylko modele lokalne) |
| `internet` | nie |
| `modele` | `qwen3.5:9b` |
| `zakonczenie` | `model` |
| `max_krokow` | 8 |
| `narzedzia_wbudowane` | `szukaj_wiedzy`, `kalkulator` |
| `narzedzia_sql` | — |

Bez poleceń gospodarza: sama wiedza i zasady (narzędzia wbudowane wyżej).

## cs_program

Obsługa programu CS-check (Check Structures): instalacja i uruchomienie, viewer 3D i toolkit, teczki projektów i wersje, serwisy obliczeniowe, eksporty, paczki .csx, koszty, dziennik, okno agenta, co CS już umie (ponad 130 narzędzi w tools/). Model szuka w dokumentacji z repozytorium CS i odpowiada; nie wykonuje poleceń.

Folder: [profile/cs_program](../profile/cs_program).

| Ustawienie | Wartość |
|---|---|
| `chmura` | — (tylko modele lokalne) |
| `internet` | nie |
| `modele` | `qwen3.5:9b` |
| `zakonczenie` | `model` |
| `max_krokow` | 8 |
| `narzedzia_wbudowane` | `szukaj_wiedzy`, `kalkulator` |
| `narzedzia_sql` | — |

Bez poleceń gospodarza: sama wiedza i zasady (narzędzia wbudowane wyżej).

## cs_robot

Autodesk Robot w CS-check: sterowanie Robotem przez COM z Pythona (pywin32, jednostki SI, katalog przekrojów, osie lokalne GetLocalMtx, podpory i zwolnienia, kombinacje, panele, obciążenia), odczyt modelu z Robota do CS (robot_pull), wytężenie z wymiarowania na modelu IFC (robot_wytezenie, dopasuj_model_obliczeniowy), siły do magazynu wyników (robot_sily), most MES → Robot w toolkicie, przeniesienie modelu RFEM 6 → Robot. Model szuka w dokumentacji z repozytorium CS i odpowiada; nie wykonuje poleceń.

Folder: [profile/cs_robot](../profile/cs_robot).

| Ustawienie | Wartość |
|---|---|
| `chmura` | — (tylko modele lokalne) |
| `internet` | tak |
| `modele` | `qwen3.5:9b` |
| `zakonczenie` | `model` |
| `max_krokow` | 8 |
| `narzedzia_wbudowane` | `szukaj_wiedzy`, `kalkulator` |
| `narzedzia_sql` | — |

Bez poleceń gospodarza: sama wiedza i zasady (narzędzia wbudowane wyżej).

## cs_rysunki

Rysunki w CS-check: Układy (rysunki montażowe płaszczyzn: elewacje osi X/Y, rzuty poziomów Z, szkice piórem, wykresy sił na osiach), arkusze zespołów (assembly) z wymiarami i opisami, rysunki części (part) i pliki NC DSTV, nesting 1D/2D, co konstruktor i montażysta czytają z arkusza (reguły UL-01…UL-44), rysunki warsztatowe. Model szuka w dokumentacji z repozytorium CS i odpowiada; nie wykonuje poleceń.

Folder: [profile/cs_rysunki](../profile/cs_rysunki).

| Ustawienie | Wartość |
|---|---|
| `chmura` | — (tylko modele lokalne) |
| `internet` | nie |
| `modele` | `qwen3.5:9b` |
| `zakonczenie` | `model` |
| `max_krokow` | 8 |
| `narzedzia_wbudowane` | `szukaj_wiedzy`, `kalkulator` |
| `narzedzia_sql` | — |

Bez poleceń gospodarza: sama wiedza i zasady (narzędzia wbudowane wyżej).

## cs_statyka

Model obliczeniowy w CS-check: model prętowy MES z IFC (pręt systemu, węzeł obliczeniowy, łańcuchy prętów, podpory, pręty sztywne i uzupełniające), neutralny model static z magazynem wyników (przebiegi, bloki), obciążenia normowe (śnieg PN-EN 1991-1-3, obudowa i powierzchnie obciążenia, rozkład na pręty), porównanie modelu fizycznego z analitycznym, wyniki statyki 3D w viewerze. CS nie liczy statyki: solver to RFEM albo Robot. Model szuka w dokumentacji z repozytorium CS i odpowiada; nie wykonuje poleceń.

Folder: [profile/cs_statyka](../profile/cs_statyka).

| Ustawienie | Wartość |
|---|---|
| `chmura` | — (tylko modele lokalne) |
| `internet` | nie |
| `modele` | `qwen3.5:9b` |
| `zakonczenie` | `model` |
| `max_krokow` | 8 |
| `narzedzia_wbudowane` | `szukaj_wiedzy`, `kalkulator` |
| `narzedzia_sql` | — |

Bez poleceń gospodarza: sama wiedza i zasady (narzędzia wbudowane wyżej).

## czytanie

Czytanie plików bez AI: Word (.docx), PDF (z warstwą tekstową i skany) oraz obrazy PNG, JPG, TIFF, BMP (OCR) zamieniane programem na Markdown — czytelny dla modelu. Model czyta dokument częściami albo zapisuje go obok jako plik .md. Domyślnie w każdym profilu.

Folder: [profile/czytanie](../profile/czytanie).

| Ustawienie | Wartość |
|---|---|
| `chmura` | `anthropic`, `openai`, `google` |
| `internet` | tak |
| `modele` | `qwen3.5:9b` |
| `zakonczenie` | `mieszane` |
| `max_krokow` | 8 |
| `narzedzia_wbudowane` | — |
| `narzedzia_sql` | — |

| Polecenie | Opis | Parametry | Zmienia | Kończy turę |
|---|---|---|---|---|
| `czytaj_dokument` | Czyta plik Word (.docx), PDF albo obraz (PNG, JPG, TIFF, BMP) jako Markdown: nagłówki, listy, tabele, strony PDF; skany i obrazy przez OCR. Długi dokument w częściach. | `sciezka` (`string`, wymagany) — plik, np. raport.pdf<br>`czesc` (`integer`) — numer części, domyślnie 1 | nie | nie |
| `dokument_do_md` | Zapisuje plik (albo wszystkie obsługiwane pliki folderu) jako Markdown obok, &lt;nazwa&gt;.&lt;rozszerzenie&gt;.md, do czytania przez AI. Zapis za zgodą użytkownika. | `sciezka` (`string`, wymagany) — plik albo folder<br>`wynik` (`string`) — plik .md (dla jednego pliku) albo folder na wyniki; brak = obok źródła<br>`wzorzec` (`string`) — dla folderu, np. \*.pdf; brak = wszystkie obsługiwane | tak | nie |
| `pdf_info` | Opisuje PDF: liczba stron, format, rozmiar, tytuł i czy strony mają warstwę tekstową (dokument) czy są skanami (OCR). | `sciezka` (`string`, wymagany) | nie | nie |

## formatowanie

Jak układać odpowiedź: tabele Markdown dla danych w wierszach, listy, pogrubienie najważniejszego wyniku. Okno Amadeusza pokazuje Markdown jako tabelę z ramkami (z kopiowaniem do Excela). Sama zasada, bez narzędzi — dokłada się do innych umiejętności i nie zmienia ich zasad (chmura, internet, zakończenie tury).

Folder: [profile/formatowanie](../profile/formatowanie).

| Ustawienie | Wartość |
|---|---|
| `chmura` | `anthropic`, `openai`, `google` |
| `internet` | tak |
| `modele` | `qwen3.5:9b` |
| `zakonczenie` | `model` |
| `max_krokow` | 8 |
| `narzedzia_wbudowane` | — |
| `narzedzia_sql` | — |

Bez poleceń gospodarza: sama wiedza i zasady.

## komputer

Polecenia na komputerze: PowerShell, uruchamianie programów, czytanie i wyszukiwanie plików, foldery — tylko w dozwolonych folderach. Zmiany zatwierdza użytkownik.

Folder: [profile/komputer](../profile/komputer).

| Ustawienie | Wartość |
|---|---|
| `chmura` | `anthropic`, `openai`, `google` |
| `internet` | tak |
| `modele` | `qwen3.5:9b` |
| `zakonczenie` | `mieszane` |
| `max_krokow` | 12 |
| `narzedzia_wbudowane` | `szukaj_wiedzy` |
| `narzedzia_sql` | — |

| Polecenie | Opis | Parametry | Zmienia | Kończy turę |
|---|---|---|---|---|
| `utworz_folder` | Tworzy folder (razem z brakującymi folderami nadrzędnymi). Ścieżka pełna albo względna do folderu bieżącego. | `sciezka` (`string`, wymagany) — np. C:\ODS\Projekty\1095_WSP\Raporty albo Raporty | tak | nie |
| `pokaz_zawartosc` | Pokazuje foldery i pliki w folderze (opcjonalnie tylko pasujące do wzorca, np. \*.pdf). | `sciezka` (`string`) — folder; pusta = folder bieżący<br>`wzorzec` (`string`) — np. \*.pdf, R0\*; pusty = wszystko | nie | nie |
| `przejdz_do_folderu` | Ustawia folder bieżący (jak cd w PowerShellu). Kolejne ścieżki względne liczą się od niego. | `sciezka` (`string`, wymagany) | nie | tak |
| `kopiuj` | Kopiuje plik albo cały folder. Jeśli cel to istniejący folder, kopia trafia do środka. Niczego nie nadpisuje. | `zrodlo` (`string`, wymagany)<br>`cel` (`string`, wymagany) | tak | nie |
| `przenies` | Przenosi albo zmienia nazwę pliku lub folderu. Jeśli cel to istniejący folder, element trafia do środka. Niczego nie nadpisuje. | `zrodlo` (`string`, wymagany)<br>`cel` (`string`, wymagany) — nowa ścieżka albo folder docelowy | tak | nie |
| `otworz_w_eksploratorze` | Otwiera folder w Eksploratorze Windows (albo zaznacza w nim plik). | `sciezka` (`string`) | nie | tak |
| `powershell` | Wykonuje polecenie Windows PowerShell 5.1 w folderze bieżącym i zwraca jego wynik. Polecenia, które tylko czytają, idą od razu; zmiany zatwierdza użytkownik. | `polecenie` (`string`, wymagany) — np. Get-ChildItem -Recurse -Filter \*.pdf \| Measure-Object<br>`opis` (`string`, wymagany) — jedno zdanie po polsku: co polecenie zrobi (pokazywane przy pytaniu o zgodę) | tak | nie |
| `uruchom` | Otwiera plik domyślnym programem albo uruchamia program (np. notepad, excel albo pełna ścieżka do .exe). Bez pytania tylko zwykłe dokumenty (PDF, DWG, XLSX, DOCX, obrazy…); inne typy plików pytają o zgodę, skrypty i skróty są zablokowane. | `program` (`string`, wymagany) — plik albo program, np. raport.pdf, notepad, C:\ODS\narzedzie.exe<br>`argumenty` (`string`) | tak | tak |
| `czytaj_plik` | Pokazuje treść pliku tekstowego (txt, md, csv, json, xml, cs, py, ps1…) z numerami linii. | `sciezka` (`string`, wymagany)<br>`od_linii` (`integer`) — od której linii (domyślnie 1)<br>`ile_linii` (`integer`) — ile linii (domyślnie 200) | nie | nie |
| `zapisz_plik` | Zapisuje plik tekstowy: skrypt (ps1, bat, py…), notatkę, csv. W polu tresc cała treść pliku, każda linia w nowej linii. Nie nadpisuje istniejącego pliku bez "nadpisz": true. | `sciezka` (`string`, wymagany) — np. skrypt.ps1 albo C:\ODS\Raporty\lista.csv<br>`tresc` (`string`, wymagany) — cała treść pliku<br>`nadpisz` (`boolean`) — true = zastąp istniejący plik (domyślnie false) | tak | nie |
| `szukaj_plikow` | Szuka plików i folderów po nazwie w folderze i wszystkich podfolderach (najwyżej 60 wyników). | `wzorzec` (`string`, wymagany) — fragment nazwy albo wzorzec, np. WSP, \*.dwg, \*R02\*.pdf<br>`sciezka` (`string`) — gdzie szukać; pusta = folder bieżący | nie | nie |

## mkk

Pytania o programy Marka Kowolika (Hala, Modelarz węzłów) i o programy obliczeniowe biura: Robot, RFEM 5/6, IDEA StatiCa, IFC, SAP2000. Model szuka w dokumentacji z repozytorium MKK i odpowiada; nie wykonuje poleceń.

Folder: [profile/mkk](../profile/mkk).

| Ustawienie | Wartość |
|---|---|
| `chmura` | — (tylko modele lokalne) |
| `internet` | tak |
| `modele` | `qwen3.5:9b` |
| `zakonczenie` | `model` |
| `max_krokow` | 8 |
| `narzedzia_wbudowane` | `szukaj_wiedzy`, `kalkulator` |
| `narzedzia_sql` | — |

Bez poleceń gospodarza: sama wiedza i zasady (narzędzia wbudowane wyżej).

## ocr

Rozpoznawanie tekstu (OCR) ze skanów, zdjęć i PDF-ów bez warstwy tekstowej: Tesseract 5 skryptem, po polsku i angielsku, z obrotem stron, układem tabel i regułami ignorowania (Ustawienia → OCR i czytanie plików). Obraz wklejony do pola rozmowy jest rozpoznawany od razu.

Folder: [profile/ocr](../profile/ocr).

| Ustawienie | Wartość |
|---|---|
| `chmura` | — (tylko modele lokalne) |
| `internet` | nie |
| `modele` | `qwen3.5:9b` |
| `zakonczenie` | `mieszane` |
| `max_krokow` | 12 |
| `narzedzia_wbudowane` | `szukaj_wiedzy` |
| `narzedzia_sql` | — |

| Polecenie | Opis | Parametry | Zmienia | Kończy turę |
|---|---|---|---|---|
| `szukaj_plikow` | Szuka plików i folderów po nazwie w folderze i wszystkich podfolderach (najwyżej 60 wyników). | `wzorzec` (`string`, wymagany) — fragment nazwy albo wzorzec, np. skan, \*.jpg, \*R02\*.pdf<br>`sciezka` (`string`) — gdzie szukać; pusta = folder bieżący | nie | nie |
| `pokaz_zawartosc` | Pokazuje foldery i pliki w folderze (opcjonalnie tylko pasujące do wzorca, np. \*.png). | `sciezka` (`string`) — folder; pusta = folder bieżący<br>`wzorzec` (`string`) — np. \*.jpg; pusty = wszystko | nie | nie |
| `ocr_obraz` | Rozpoznaje tekst z obrazu (PNG, JPG, TIFF, BMP, GIF, WebP) i zwraca go z pewnością rozpoznania. Język i obrót z Ustawień → OCR, chyba że podano inaczej. | `sciezka` (`string`, wymagany) — np. skan.jpg albo C:\ODS\Projekty\1095_WSP\skany\pismo.png<br>`jezyk` (`string`) — kody Tesseracta, np. pol, eng, pol+eng, deu; pusty = z ustawień<br>`uklad` (`string`, jedna z: `auto`, `tabela`, `kolumna`, `luzny`) — tabela = zachowane odstępy kolumn; luzny = pieczątki, adnotacje, rysunki; pusty = z ustawień<br>`zapisz_txt` (`boolean`) — true = zapisz tekst obok pliku jako &lt;nazwa&gt;.ocr.txt | nie | nie |
| `ocr_pdf` | Rozpoznaje tekst ze stron PDF (skany): każda strona jest renderowana i czytana przez OCR. Domyślnie wszystkie strony (najwyżej 20 naraz). | `sciezka` (`string`, wymagany)<br>`strony` (`string`) — np. 1-3,5,8- (od 8 do końca); pusty = wszystkie<br>`jezyk` (`string`) — np. pol+eng; pusty = z ustawień<br>`uklad` (`string`, jedna z: `auto`, `tabela`, `kolumna`, `luzny`)<br>`zapisz_txt` (`boolean`) — true = zapisz tekst obok pliku jako &lt;nazwa&gt;.ocr.txt | nie | nie |
| `ocr_folder` | Robi OCR wszystkich obrazów i PDF-ów w folderze (bez podfolderów, najwyżej 50 plików) i zapisuje tekst każdego obok jako &lt;nazwa&gt;.ocr.txt. | `sciezka` (`string`) — folder; pusty = folder bieżący<br>`wzorzec` (`string`) — np. \*.jpg albo skan_2026\*; pusty = wszystkie obrazy i PDF-y<br>`jezyk` (`string`) — np. pol+eng; pusty = z ustawień | tak | nie |
| `pdf_info` | Opisuje PDF: liczba stron, format, rozmiar, tytuł i czy strony mają warstwę tekstową (dokument) czy są skanami (OCR). | `sciezka` (`string`, wymagany) | nie | nie |
| `pdf_czytaj` | Pokazuje tekst stron PDF z numerami stron: z warstwy tekstowej, a dla stron bez tekstu (skany) przez OCR. | `sciezka` (`string`, wymagany)<br>`strony` (`string`) — np. 1-3,5; pusty = od od_strony do wyczerpania miejsca<br>`od_strony` (`integer`) — od której strony (domyślnie 1) | nie | nie |

## office

Dokumenty Microsoft 365: Word (czytanie, dopisywanie, zamiana tekstu), Excel (czytanie zakresów, wpisywanie wartości i formuł), Outlook (szkic wiadomości, lista odebranych) i PowerPoint (czytanie, nowy slajd) — tylko w dozwolonych folderach. Zmiany zatwierdza użytkownik; szkic maila nigdy nie jest wysyłany.

Folder: [profile/office](../profile/office).

| Ustawienie | Wartość |
|---|---|
| `chmura` | — (tylko modele lokalne) |
| `internet` | nie |
| `modele` | `qwen3.5:9b` |
| `zakonczenie` | `mieszane` |
| `max_krokow` | 12 |
| `narzedzia_wbudowane` | `szukaj_wiedzy` |
| `narzedzia_sql` | — |

| Polecenie | Opis | Parametry | Zmienia | Kończy turę |
|---|---|---|---|---|
| `szukaj_plikow` | Szuka plików i folderów po nazwie w folderze i wszystkich podfolderach (najwyżej 60 wyników). | `wzorzec` (`string`, wymagany) — fragment nazwy albo wzorzec, np. WSP, \*.docx, \*raport\*.xlsx<br>`sciezka` (`string`) — gdzie szukać; pusta = folder bieżący | nie | nie |
| `pokaz_zawartosc` | Pokazuje foldery i pliki w folderze (opcjonalnie tylko pasujące do wzorca, np. \*.xlsx). | `sciezka` (`string`) — folder; pusta = folder bieżący<br>`wzorzec` (`string`) — np. \*.docx; pusty = wszystko | nie | nie |
| `office_otworz` | Otwiera dokument w Wordzie, Excelu albo PowerPoincie (okno na wierzchu), żeby użytkownik go zobaczył. Nie czyta treści. Bez pytania tylko zwykłe dokumenty (docx, xlsx, pptx, pdf…); pliki z makrami i inne typy — za zgodą. | `sciezka` (`string`, wymagany) — np. raport.docx albo C:\ODS\Projekty\1095_WSP\zestawienie.xlsx | nie | tak |
| `word_czytaj` | Pokazuje tekst dokumentu Worda z numerami akapitów (domyślnie 80 akapitów od początku; dalsze: od_akapitu). | `sciezka` (`string`, wymagany)<br>`od_akapitu` (`integer`) — od którego akapitu (domyślnie 1)<br>`ile_akapitow` (`integer`) — ile akapitów (domyślnie 80) | nie | nie |
| `word_dopisz` | Dopisuje akapity do dokumentu Worda (na końcu, na początku albo po wskazanym akapicie) i zapisuje. Każda linia tekstu to osobny akapit. Nieistniejący dokument powstaje. | `sciezka` (`string`, wymagany) — np. notatka.docx<br>`tekst` (`string`, wymagany) — treść; nowa linia = nowy akapit<br>`gdzie` (`string`, jedna z: `koniec`, `poczatek`, `po_akapicie`) — domyślnie koniec<br>`akapit` (`integer`) — numer akapitu (z word_czytaj), gdy gdzie = po_akapicie<br>`styl` (`string`, jedna z: `zwykly`, `naglowek1`, `naglowek2`, `naglowek3`, `tytul`, `lista`, `lista_numerowana`) — styl nowych akapitów; domyślnie zwykły | tak | nie |
| `word_zamien` | Zamienia tekst w całym dokumencie Worda (także w nagłówkach i stopkach) i zapisuje. Domyślnie wszystkie wystąpienia, bez rozróżniania wielkości liter. | `sciezka` (`string`, wymagany)<br>`szukaj` (`string`, wymagany) — tekst do znalezienia, dokładnie jak w dokumencie<br>`zamien_na` (`string`, wymagany) — nowy tekst; pusty = usuń<br>`wszystkie` (`boolean`) — false = tylko pierwsze wystąpienie (domyślnie true)<br>`wielkosc_liter` (`boolean`) — true = rozróżniaj wielkość liter (domyślnie false) | tak | nie |
| `excel_czytaj` | Pokazuje komórki arkusza Excela jako tabelę z literami kolumn i numerami wierszy (domyślnie cały używany obszar aktywnego arkusza, najwyżej 200 wierszy). | `sciezka` (`string`, wymagany)<br>`arkusz` (`string`) — nazwa albo numer arkusza; pusty = aktywny<br>`zakres` (`string`) — np. A1:D20; pusty = cały używany obszar<br>`formuly` (`boolean`) — true = pokaż formuły zamiast wartości | nie | nie |
| `excel_zapisz` | Wpisuje jedną wartość do komórki Excela i zapisuje: liczbę (12,5), tekst albo formułę zaczynającą się od = (polskie nazwy funkcji, średniki). Nieistniejący skoroszyt powstaje. | `sciezka` (`string`, wymagany)<br>`komorka` (`string`, wymagany) — adres jednej komórki, np. B3<br>`wartosc` (`string`, wymagany) — np. 12,5 albo Stal S355 albo =SUMA(B2:B9); pusta = wyczyść komórkę<br>`arkusz` (`string`) — nazwa albo numer arkusza; pusty = aktywny | tak | nie |
| `excel_wstaw_wiersze` | Wpisuje blok wartości (lista wierszy, wiersz = lista komórek) od wskazanej komórki w dół i w prawo, potem zapisuje. Nadpisuje komórki w tym bloku. | `sciezka` (`string`, wymagany)<br>`komorka` (`string`, wymagany) — lewa górna komórka bloku, np. A2<br>`wiersze` (`array<array<dowolny>>`, wymagany) — np. [["Pozycja","Masa kg"],["HEB300",117],["IPE200",22.4]]<br>`arkusz` (`string`) — nazwa albo numer arkusza; pusty = aktywny | tak | nie |
| `office_zapisz_jako` | Zapisuje kopię dokumentu Worda, Excela albo PowerPointa w innym formacie, najczęściej PDF (format z rozszerzenia nowej ścieżki). Oryginał zostaje. | `sciezka` (`string`, wymagany) — dokument źródłowy<br>`nowa_sciezka` (`string`, wymagany) — np. raport.pdf albo C:\ODS\Projekty\1095_WSP\R02\raport.pdf | tak | nie |
| `outlook_szkic` | Przygotowuje w Outlooku szkic wiadomości i otwiera go do sprawdzenia. NIE wysyła — wysyła użytkownik. | `do` (`string`, wymagany) — adresaci, np. jan.kowalski@firma.pl; kilku po średniku<br>`temat` (`string`, wymagany)<br>`tresc` (`string`, wymagany) — treść wiadomości (zwykły tekst)<br>`dw` (`string`) — kopia (DW); pusta = bez<br>`zalaczniki` (`array<string>`) — ścieżki plików z dozwolonych folderów | nie | tak |
| `outlook_odebrane` | Pokazuje ostatnie wiadomości ze skrzynki odbiorczej Outlooka (data, nadawca, temat), najnowsze pierwsze; opcjonalnie tylko z frazą w temacie albo nadawcy. | `ile` (`integer`) — ile wiadomości (domyślnie 10, najwyżej 50)<br>`fraza` (`string`) — np. WSP, Kowalski; pusta = wszystkie | nie | nie |
| `outlook_czytaj` | Pokazuje treść wiadomości o numerze z ostatniej listy outlook_odebrane (nadawca, adresaci, załączniki, tekst). | `numer` (`integer`, wymagany) — numer z listy outlook_odebrane | nie | nie |
| `powerpoint_czytaj` | Pokazuje tekst wszystkich slajdów prezentacji PowerPointa (tytuły, punkty, notatki). | `sciezka` (`string`, wymagany) | nie | nie |
| `powerpoint_dodaj_slajd` | Dodaje slajd z tytułem i punktami (nowa linia = nowy punkt) na końcu prezentacji albo w podanym miejscu, potem zapisuje. Nieistniejąca prezentacja powstaje. | `sciezka` (`string`, wymagany)<br>`tytul` (`string`, wymagany)<br>`tekst` (`string`) — punkty slajdu; nowa linia = nowy punkt<br>`pozycja` (`integer`) — numer nowego slajdu; brak = na końcu | tak | nie |
| `pdf_info` | Opisuje PDF: liczba stron, format, rozmiar, tytuł i czy strony mają warstwę tekstową (dokument) czy są skanami. | `sciezka` (`string`, wymagany) | nie | nie |
| `pdf_czytaj` | Pokazuje tekst stron PDF z numerami stron: z warstwy tekstowej, a dla stron bez tekstu (skany) przez OCR. | `sciezka` (`string`, wymagany)<br>`strony` (`string`) — np. 1-3,5; pusty = od od_strony do wyczerpania miejsca<br>`od_strony` (`integer`) — od której strony (domyślnie 1) | nie | nie |
| `pdf_polacz` | Scala kilka plików PDF w jeden nowy plik (kolejność jak na liście). Niczego nie nadpisuje. | `pliki` (`array<string>`, wymagany) — np. ["raport.pdf", "zalacznik.pdf"]<br>`wynik` (`string`, wymagany) — nowy plik, np. komplet_R02.pdf | tak | nie |
| `pdf_wytnij` | Wycina wybrane strony PDF do nowego pliku (np. same rysunki z kompletu). | `sciezka` (`string`, wymagany)<br>`strony` (`string`, wymagany) — np. 1-3,5,8- (od 8 do końca)<br>`wynik` (`string`, wymagany) — nowy plik, np. rysunki_R02.pdf | tak | nie |
| `pdf_obroc` | Obraca strony PDF (wszystkie albo wybrane) o 90, 180 lub 270 stopni w prawo i zapisuje nowy plik (domyślnie &lt;nazwa&gt;_obrocony.pdf). | `sciezka` (`string`, wymagany)<br>`stopnie` (`integer`, wymagany, jedna z: `90`, `180`, `270`) — w prawo; 270 = 90 w lewo<br>`strony` (`string`) — np. 2,4-6; pusty = wszystkie<br>`wynik` (`string`) — nowy plik; pusty = &lt;nazwa&gt;_obrocony.pdf | tak | nie |

## pliki

Proste porządki w plikach: utwórz folder, pokaż zawartość, kopiuj, przenieś/zmień nazwę, otwórz w Eksploratorze. Bez kasowania i bez poleceń powłoki.

Folder: [profile/pliki](../profile/pliki).

| Ustawienie | Wartość |
|---|---|
| `chmura` | `anthropic`, `openai`, `google` |
| `internet` | tak |
| `modele` | `qwen3.5:9b` |
| `zakonczenie` | `auto` |
| `max_krokow` | 8 |
| `narzedzia_wbudowane` | — |
| `narzedzia_sql` | — |

| Polecenie | Opis | Parametry | Zmienia | Kończy turę |
|---|---|---|---|---|
| `utworz_folder` | Tworzy folder (razem z brakującymi folderami nadrzędnymi). Ścieżka pełna albo względna do folderu bieżącego. | `sciezka` (`string`, wymagany) — np. C:\ODS\Projekty\1095_WSP\Raporty albo Raporty | tak | nie |
| `pokaz_zawartosc` | Pokazuje foldery i pliki w folderze (opcjonalnie tylko pasujące do wzorca, np. \*.pdf). | `sciezka` (`string`) — folder; pusta = folder bieżący<br>`wzorzec` (`string`) — np. \*.pdf, R0\*; pusty = wszystko | nie | nie |
| `przejdz_do_folderu` | Ustawia folder bieżący (jak cd w PowerShellu). Kolejne ścieżki względne liczą się od niego. | `sciezka` (`string`, wymagany) | nie | nie |
| `kopiuj` | Kopiuje plik albo cały folder. Jeśli cel to istniejący folder, kopia trafia do środka. Niczego nie nadpisuje. | `zrodlo` (`string`, wymagany)<br>`cel` (`string`, wymagany) | tak | nie |
| `przenies` | Przenosi albo zmienia nazwę pliku lub folderu. Jeśli cel to istniejący folder, element trafia do środka. Niczego nie nadpisuje. | `zrodlo` (`string`, wymagany)<br>`cel` (`string`, wymagany) — nowa ścieżka albo folder docelowy | tak | nie |
| `otworz_w_eksploratorze` | Otwiera folder w Eksploratorze Windows (albo zaznacza w nim plik). | `sciezka` (`string`) | nie | nie |

## rfem

Czytanie modeli RFEM 5 (.rf5) z pliku, bez programu Dlubal: węzły, pręty z przekrojem i długością, przekroje, materiały, przypadki i kombinacje obciążeń, a po obliczeniu także siły wewnętrzne w prętach (N, Vy, Vz, Mt, My, Mz) dla kombinacji. Tylko do odczytu.

Folder: [profile/rfem](../profile/rfem).

| Ustawienie | Wartość |
|---|---|
| `chmura` | — (tylko modele lokalne) |
| `internet` | tak |
| `modele` | `qwen3.5:9b` |
| `zakonczenie` | `model` |
| `max_krokow` | 12 |
| `narzedzia_wbudowane` | `szukaj_wiedzy`, `kalkulator` |
| `narzedzia_sql` | — |

| Polecenie | Opis | Parametry | Zmienia | Kończy turę |
|---|---|---|---|---|
| `szukaj_plikow` | Szuka plików i folderów po nazwie w folderze i wszystkich podfolderach (najwyżej 60 wyników), np. modeli \*.rf5. | `wzorzec` (`string`, wymagany) — fragment nazwy albo wzorzec, np. \*.rf5, hala\*, \*WSP\*<br>`sciezka` (`string`) — gdzie szukać; pusta = folder bieżący | nie | nie |
| `pokaz_zawartosc` | Pokazuje foldery i pliki w folderze (opcjonalnie tylko pasujące do wzorca, np. \*.rf5). | `sciezka` (`string`) — folder; pusta = folder bieżący<br>`wzorzec` (`string`) — np. \*.rf5; pusty = wszystko | nie | nie |
| `rfem_info` | Podsumowanie modelu RFEM 5: wersja, liczba węzłów, linii i prętów (z typami), przekroje z liczbą prętów, materiały, przypadki, kombinacje i czy są wyniki. Od tego zaczynaj pracę z nowym plikiem. | `sciezka` (`string`) — plik .rf5 (nazwa w folderze bieżącym albo pełna ścieżka); pusta = jedyny plik .rf5 w folderze bieżącym | nie | nie |
| `rfem_pret` | Dane pręta: typ (belka, pręt sztywny, kratownicowy…), linia i węzły ze współrzędnymi, długość [m], obrót, komentarz (w modelach z Tekli także identyfikator elementu Tekli — GUID), przekrój z charakterystykami (A, Iy, Iz, It) i materiałem, a gdy plik ma wyniki — ekstrema sił ze wszystkich kombinacji. | `numer` (`integer`, wymagany) — numer pręta w RFEM<br>`sciezka` (`string`) — plik .rf5; pusta = jedyny plik .rf5 w folderze bieżącym | nie | nie |
| `rfem_wezel` | Współrzędne węzła [m], linie przez ten węzeł i pręty, które się w nim schodzą. | `numer` (`integer`, wymagany) — numer węzła w RFEM<br>`sciezka` (`string`) — plik .rf5; pusta = jedyny plik .rf5 w folderze bieżącym | nie | nie |
| `rfem_przekroje` | Tabela przekrojów modelu: numer, nazwa, materiał, A [cm²], Iy, Iz, It [cm⁴], które pręty go mają i ich łączna długość; na końcu materiały (E, G, ciężar objętościowy, norma). | `sciezka` (`string`) — plik .rf5; pusta = jedyny plik .rf5 w folderze bieżącym | nie | nie |
| `rfem_przypadki` | Przypadki obciążeń (PO) z opisami, kombinacje obciążeń (KO) z wyrażeniami, np. 1.35\*PO1 + 1.5\*PO11, kombinacje wyników (KW) i które z nich mają wyniki. | `sciezka` (`string`) — plik .rf5; pusta = jedyny plik .rf5 w folderze bieżącym | nie | nie |
| `rfem_sily` | Siły wewnętrzne pręta z wyników RFEM [kN, kNm]: bez obciazenie — ekstrema N, Vy, Vz, Mt, My, Mz ze wszystkich kombinacji (z numerem kombinacji i miejscem x); z obciazenie (np. KO5 albo PO1) — przebieg wzdłuż pręta. co=przemieszczenia daje ugięcia [mm]. Wymaga pliku zapisanego po obliczeniu. | `numer` (`integer`, wymagany) — numer pręta<br>`obciazenie` (`string`) — kombinacja albo przypadek, np. KO5, CO5, PO1, LC1; pusty = ekstrema ze wszystkich<br>`co` (`string`) — sily (domyślnie) albo przemieszczenia<br>`sciezka` (`string`) — plik .rf5; pusta = jedyny plik .rf5 w folderze bieżącym | nie | nie |
| `rfem_szukaj_pretow` | Lista prętów spełniających kryteria (wszystkie, gdy brak kryteriów): przekrój (numer albo fragment nazwy, np. HEA 160, Rura), typ (belka, sztywny, kratownicowy, cięgno), węzeł, zakres długości [m]. Każdy pręt z typem, przekrojem, długością i węzłami. | `przekroj` (`string`) — numer przekroju albo fragment nazwy, np. HEA 160, IPE, Rura 810<br>`typ` (`string`) — belka, sztywny, kratownicowy, cięgno, ściskany<br>`wezel` (`integer`) — numer węzła — tylko pręty w tym węźle<br>`min_dlugosc` (`number`) — najmniejsza długość [m]<br>`max_dlugosc` (`number`) — największa długość [m]<br>`sciezka` (`string`) — plik .rf5; pusta = jedyny plik .rf5 w folderze bieżącym | nie | nie |
| `rfem_otwarty` | Co jest otwarte w uruchomionym RFEM 5 (przez RF-COM, bez pliku): wersja, nazwa i ścieżka modelu, liczby węzłów, linii, prętów (z typami), przekroje z liczbą prętów, materiały, liczby PO/KO/KW i czy są wyniki. Od tego zaczynaj, gdy użytkownik mówi o otwartym RFEM-ie. | — | nie | nie |
| `rfem_otwarty_pret` | Pręt z modelu otwartego w RFEM 5: typ, linia, węzły ze współrzędnymi, długość [m], obrót, przeguby, przekrój (A, Iy, Iz, It) z materiałem, czy model ma wyniki. Gdy użytkownik mówi o zaznaczonym albo wskazanym pręcie bez numeru — rfem_wskaz. | `numer` (`integer`, wymagany) — numer pręta w RFEM | nie | nie |
| `rfem_otwarty_przekroje` | Tabela przekrojów modelu otwartego w RFEM 5: numer, nazwa, materiał, A [cm²], Iy, Iz, It [cm⁴], które pręty go mają i ich łączna długość; na końcu materiały (E, G, ciężar). | — | nie | nie |
| `rfem_otwarty_przypadki` | Przypadki obciążeń (PO), kombinacje obciążeń (KO) z wyrażeniami i kombinacje wyników (KW) modelu otwartego w RFEM 5, z zaznaczeniem, które mają wyniki. | — | nie | nie |
| `rfem_otwarty_sily` | Siły wewnętrzne pręta z obliczeń w otwartym RFEM 5 [kN, kNm]: bez obciazenie — ekstrema N, Vy, Vz, Mt, My, Mz ze wszystkich kombinacji z wynikami (z numerem KO i miejscem x; przy setkach kombinacji trwa kilkanaście sekund); z obciazenie (np. KO5, PO1, KW1) — przebieg wzdłuż pręta. co=przemieszczenia daje ugięcia [mm]. Model musi być policzony. | `numer` (`integer`, wymagany) — numer pręta<br>`obciazenie` (`string`) — kombinacja, przypadek albo kombinacja wyników z otwartego modelu, np. KO5, PO1, KW1; pusty = ekstrema ze wszystkich kombinacji z wynikami<br>`co` (`string`) — sily (domyślnie) albo przemieszczenia | nie | nie |
| `rfem_otwarty_reakcje` | Reakcje podporowe w węźle z obliczeń w otwartym RFEM 5 [kN, kNm], osie globalne: z obciazenie (np. KO5) wartości, bez — ekstrema ze wszystkich kombinacji z wynikami. | `wezel` (`integer`, wymagany) — numer węzła podporowego<br>`obciazenie` (`string`) — kombinacja, przypadek albo kombinacja wyników z otwartego modelu, np. KO5, PO1, KW1; pusty = ekstrema ze wszystkich kombinacji z wynikami | nie | nie |
| `rfem_wskaz` | Prosi użytkownika o kliknięcie obiektów w oknie otwartego RFEM 5 (RFEM otwiera okno wyboru; użytkownik klika pręty, węzły albo linie i potwierdza OK) i oddaje ich dane: dla jednego pręta pełny opis z przekrojem i długością, dla kilku listę. Używaj, gdy użytkownik pyta o „zaznaczony”, „ten” albo „wskazany” pręt bez numeru. | `co` (`string`) — prety (domyślnie), wezly albo linie | nie | nie |

## tablice

Tablice do projektowania konstrukcji stalowych: charakterystyki przekrojów walcowanych i rur z Tablic Boguckiego i Żyburtowicza (IPE, HEA/HEB/HEM, I, C, UPE, L, T, rury), typowe połączenia doczołowe DSTV/DAST (IH: nośności momentów i sił, wymiary blach i śrub) oraz tablice SZS C5 do połączeń (śruby SBS/SHV, rozstawy, nośności śrub, spoiny). Model szuka w wiedzy (szukaj_wiedzy), liczy kalkulatorem i odpowiada; nie wykonuje poleceń.

Folder: [profile/tablice](../profile/tablice).

| Ustawienie | Wartość |
|---|---|
| `chmura` | — (tylko modele lokalne) |
| `internet` | nie |
| `modele` | `qwen3.5:9b` |
| `zakonczenie` | `model` |
| `max_krokow` | 8 |
| `narzedzia_wbudowane` | `szukaj_wiedzy`, `kalkulator` |
| `narzedzia_sql` | — |

Bez poleceń gospodarza: sama wiedza i zasady (narzędzia wbudowane wyżej).

## tekla

Polecenia na otwartym modelu Tekla Structures 2019 (wstaw słup, zmień profil, wyselekcjonuj strop na poziomie…). Wykonuje most TeklaBridge albo symulator.

Folder: [profile/tekla](../profile/tekla).

| Ustawienie | Wartość |
|---|---|
| `chmura` | `anthropic`, `openai`, `google` |
| `internet` | tak |
| `modele` | `qwen3.5:9b` |
| `zakonczenie` | `auto` |
| `max_krokow` | 10 |
| `narzedzia_wbudowane` | `szukaj_wiedzy` |
| `narzedzia_sql` | — |

| Polecenie | Opis | Parametry | Zmienia | Kończy turę |
|---|---|---|---|---|
| `wstaw_slup` | Wstawia pionowy słup stalowy w punkcie (x, y) od poziomu dołu do poziomu góry. Zwraca id słupa. | `x_mm` (`number`, wymagany) — współrzędna X osi słupa w milimetrach, np. 6000<br>`y_mm` (`number`, wymagany) — współrzędna Y osi słupa w milimetrach, np. 0<br>`poziom_dol_m` (`number`, wymagany) — poziom dołu słupa w metrach, np. 0 albo -0.5<br>`poziom_gora_m` (`number`, wymagany) — poziom góry słupa w metrach, np. 3.53<br>`profil` (`string`, wymagany) — profil z katalogu Tekli, zapis bez spacji, np. HEB300<br>`material` (`string`) — gatunek materiału, np. S235JR (pominięty = S235JR)<br>`klasa` (`string`) — klasa elementu (numer 1-14, w Tekli to kolor), np. 3 (pominięta = 1)<br>`nazwa` (`string`) — nazwa elementu, np. SLUP (pominięta = SLUP)<br>`obrot_stopni` (`number`) — obrót profilu wokół własnej osi w stopniach, np. 90 (pominięty = 0) | tak | nie |
| `wstaw_belke` | Wstawia belkę (rygiel, płatew, stężenie) między dwoma punktami. Poziomy końców w metrach. Zwraca id belki. | `x1_mm` (`number`, wymagany) — X początku belki w mm, np. 0<br>`y1_mm` (`number`, wymagany) — Y początku belki w mm, np. 0<br>`z1_m` (`number`, wymagany) — poziom początku belki w metrach, np. 3.53<br>`x2_mm` (`number`, wymagany) — X końca belki w mm, np. 6000<br>`y2_mm` (`number`, wymagany) — Y końca belki w mm, np. 0<br>`z2_m` (`number`, wymagany) — poziom końca belki w metrach, np. 3.53<br>`profil` (`string`, wymagany) — profil z katalogu Tekli, zapis bez spacji, np. IPE300<br>`material` (`string`) — gatunek materiału, np. S235JR (pominięty = S235JR)<br>`klasa` (`string`) — klasa elementu (numer 1-14, w Tekli to kolor), np. 3 (pominięta = 1)<br>`nazwa` (`string`) — nazwa elementu, np. BELKA (pominięta = BELKA)<br>`obrot_stopni` (`number`) — obrót profilu wokół własnej osi w stopniach, np. 90 (pominięty = 0) | tak | nie |
| `wstaw_strop` | Wstawia prostokątną płytę betonową (strop) między dwoma przeciwległymi narożnikami; górna powierzchnia na podanym poziomie. Zwraca id płyty. | `x1_mm` (`number`, wymagany) — X pierwszego narożnika w mm, np. 0<br>`y1_mm` (`number`, wymagany) — Y pierwszego narożnika w mm, np. 0<br>`x2_mm` (`number`, wymagany) — X przeciwległego narożnika w mm, np. 6000<br>`y2_mm` (`number`, wymagany) — Y przeciwległego narożnika w mm, np. 4000<br>`poziom_gora_m` (`number`, wymagany) — poziom górnej powierzchni stropu w metrach, np. 3.53<br>`grubosc_mm` (`number`, wymagany) — grubość płyty w mm, np. 200<br>`material` (`string`) — gatunek materiału, np. C25/30 (pominięty = C25/30)<br>`klasa` (`string`) — klasa elementu (numer 1-14, w Tekli to kolor), np. 3 (pominięta = 1)<br>`nazwa` (`string`) — nazwa elementu, np. STROP (pominięta = STROP) | tak | nie |
| `wstaw_blache` | Wstawia prostokątną blachę stalową (PL) o środku w (x, y) na podanym poziomie. Zwraca id blachy. | `x_mm` (`number`, wymagany) — X środka blachy w mm, np. 0<br>`y_mm` (`number`, wymagany) — Y środka blachy w mm, np. 0<br>`poziom_m` (`number`, wymagany) — poziom powierzchni blachy w metrach, np. 3.53<br>`polozenie` (`string`, jedna z: `gora`, `dol`) — której powierzchni dotyczy poziom: gora (blacha leży poniżej) albo dol (blacha leży powyżej); pominięte = gora<br>`dlugosc_x_mm` (`number`, wymagany) — wymiar blachy wzdłuż X w mm, np. 300<br>`szerokosc_y_mm` (`number`, wymagany) — wymiar blachy wzdłuż Y w mm, np. 300<br>`grubosc_mm` (`number`, wymagany) — grubość blachy w mm, np. 20<br>`material` (`string`) — gatunek materiału, np. S235JR (pominięty = S235JR)<br>`klasa` (`string`) — klasa elementu (numer 1-14, w Tekli to kolor), np. 3 (pominięta = 1)<br>`nazwa` (`string`) — nazwa elementu, np. BLACHA (pominięta = BLACHA) | tak | nie |
| `wstaw_podstawe_slupa` | Dodaje do dołu pionowego słupa blachę podstawy (pod słupem), opcjonalnie 4 kotwy w narożnikach i ostrogę (kawałek profilu pod blachą). Zwraca id blachy oraz id kotew i ostrogi. | `id` (`integer`, wymagany) — identyfikator elementu w Tekli (liczba całkowita, np. 1001), zwrócony wcześniej przez polecenie wstawiające<br>`grubosc_blachy_mm` (`number`, wymagany) — grubość blachy podstawy w mm, np. 30<br>`dlugosc_x_mm` (`number`, wymagany) — wymiar blachy podstawy wzdłuż X w mm, np. 400<br>`szerokosc_y_mm` (`number`, wymagany) — wymiar blachy podstawy wzdłuż Y w mm, np. 400<br>`kotwy_srednica_mm` (`number`) — średnica kotew w mm, np. 24; pominięta lub 0 = bez kotew<br>`kotwy_rozstaw_x_mm` (`number`) — rozstaw kotew wzdłuż X w mm, np. 300 (pominięty = wymiar blachy minus 120)<br>`kotwy_rozstaw_y_mm` (`number`) — rozstaw kotew wzdłuż Y w mm, np. 300 (pominięty = wymiar blachy minus 120)<br>`kotwy_dlugosc_mm` (`number`) — długość kotwy pod blachą (zakotwienie) w mm, np. 600 (pominięta = 600)<br>`ostroga` (`string`, jedna z: `tak`, `nie`) — czy dodać ostrogę pod blachą: tak albo nie; pominięte = nie<br>`ostroga_profil` (`string`) — profil ostrogi, np. HEA100 (pominięty = HEA100)<br>`ostroga_dlugosc_mm` (`number`) — długość ostrogi pod blachą w mm, np. 200 (pominięta = 200)<br>`material` (`string`) — gatunek materiału, np. S235JR (pominięty = S235JR)<br>`klasa` (`string`) — klasa elementu (numer 1-14, w Tekli to kolor), np. 3 (pominięta = 1) | tak | nie |
| `wstaw_glowice_slupa` | Dodaje na górze pionowego słupa blachę głowicy (nad słupem). Zwraca id blachy. | `id` (`integer`, wymagany) — identyfikator elementu w Tekli (liczba całkowita, np. 1001), zwrócony wcześniej przez polecenie wstawiające<br>`grubosc_mm` (`number`, wymagany) — grubość blachy głowicy w mm, np. 20<br>`dlugosc_x_mm` (`number`, wymagany) — wymiar blachy wzdłuż X w mm, np. 300<br>`szerokosc_y_mm` (`number`, wymagany) — wymiar blachy wzdłuż Y w mm, np. 300<br>`material` (`string`) — gatunek materiału, np. S235JR (pominięty = S235JR)<br>`klasa` (`string`) — klasa elementu (numer 1-14, w Tekli to kolor), np. 3 (pominięta = 1) | tak | nie |
| `zmien_profil` | Zmienia profil istniejącego elementu (np. słupa HEB300 na HEB320). | `id` (`integer`, wymagany) — identyfikator elementu w Tekli (liczba całkowita, np. 1001), zwrócony wcześniej przez polecenie wstawiające<br>`profil` (`string`, wymagany) — nowy profil z katalogu Tekli, zapis bez spacji, np. HEB320 | tak | nie |
| `zmien_material` | Zmienia gatunek materiału istniejącego elementu (np. na S355J2). | `id` (`integer`, wymagany) — identyfikator elementu w Tekli (liczba całkowita, np. 1001), zwrócony wcześniej przez polecenie wstawiające<br>`material` (`string`, wymagany) — nowy gatunek materiału, np. S355J2 | tak | nie |
| `zmien_klase` | Zmienia klasę (kolor) istniejącego elementu. | `id` (`integer`, wymagany) — identyfikator elementu w Tekli (liczba całkowita, np. 1001), zwrócony wcześniej przez polecenie wstawiające<br>`klasa` (`string`, wymagany) — nowa klasa elementu, numer 1-14, np. 3 | tak | nie |
| `zmien_nazwe` | Zmienia nazwę istniejącego elementu. | `id` (`integer`, wymagany) — identyfikator elementu w Tekli (liczba całkowita, np. 1001), zwrócony wcześniej przez polecenie wstawiające<br>`nazwa` (`string`, wymagany) — nowa nazwa elementu, np. S1 | tak | nie |
| `przesun_element` | Przesuwa istniejący element o wektor (dx, dy, dz) w milimetrach. | `id` (`integer`, wymagany) — identyfikator elementu w Tekli (liczba całkowita, np. 1001), zwrócony wcześniej przez polecenie wstawiające<br>`dx_mm` (`number`) — przesunięcie w kierunku X w mm, np. 500 (pominięte = 0)<br>`dy_mm` (`number`) — przesunięcie w kierunku Y w mm, np. 0 (pominięte = 0)<br>`dz_mm` (`number`) — przesunięcie w pionie w mm, w górę dodatnie, np. 200 (pominięte = 0) | tak | nie |
| `kopiuj_element` | Kopiuje istniejący element z przesunięciem (dx, dy, dz) w milimetrach. Zwraca id kopii. | `id` (`integer`, wymagany) — identyfikator elementu w Tekli (liczba całkowita, np. 1001), zwrócony wcześniej przez polecenie wstawiające<br>`dx_mm` (`number`) — przesunięcie w kierunku X w mm, np. 500 (pominięte = 0)<br>`dy_mm` (`number`) — przesunięcie w kierunku Y w mm, np. 0 (pominięte = 0)<br>`dz_mm` (`number`) — przesunięcie w pionie w mm, w górę dodatnie, np. 200 (pominięte = 0) | tak | nie |
| `ustaw_poziom_dolu_slupa` | Zmienia poziom dołu istniejącego pionowego słupa (x i y bez zmian); poziom w metrach. | `id` (`integer`, wymagany) — identyfikator elementu w Tekli (liczba całkowita, np. 1001), zwrócony wcześniej przez polecenie wstawiające<br>`poziom_dol_m` (`number`, wymagany) — nowy poziom dołu słupa w metrach, np. -0.5 | tak | nie |
| `ustaw_poziom_gory_slupa` | Zmienia poziom góry istniejącego pionowego słupa (x i y bez zmian); poziom w metrach. | `id` (`integer`, wymagany) — identyfikator elementu w Tekli (liczba całkowita, np. 1001), zwrócony wcześniej przez polecenie wstawiające<br>`poziom_gora_m` (`number`, wymagany) — nowy poziom góry słupa w metrach, np. 4.2 | tak | nie |
| `obroc_element` | Ustawia obrót profilu belki lub słupa wokół własnej osi (kąt w stopniach, np. 90). | `id` (`integer`, wymagany) — identyfikator elementu w Tekli (liczba całkowita, np. 1001), zwrócony wcześniej przez polecenie wstawiające<br>`kat_stopni` (`number`, wymagany) — kąt obrotu profilu wokół osi w stopniach, np. 90 | tak | nie |
| `usun_element` | Usuwa element z modelu (tylko na wyraźne polecenie użytkownika). | `id` (`integer`, wymagany) — identyfikator elementu w Tekli (liczba całkowita, np. 1001), zwrócony wcześniej przez polecenie wstawiające | tak | nie |
| `zaznacz_element` | Zaznacza w modelu jeden element o podanym id (zastępuje bieżącą selekcję). | `id` (`integer`, wymagany) — identyfikator elementu w Tekli (liczba całkowita, np. 1001), zwrócony wcześniej przez polecenie wstawiające | nie | nie |
| `wyselekcjonuj` | Zaznacza w modelu wszystkie elementy spełniające filtry (typ, profil, materiał, nazwa, klasa, poziom z tolerancją); zastępuje bieżącą selekcję. Zwraca liczbę i id. | `typ` (`string`, jedna z: `slup`, `belka`, `plyta`, `blacha`, `wszystko`) — rodzaj elementu: slup, belka, plyta (strop betonowy), blacha (stalowa) albo wszystko; pominięty = wszystko<br>`profil` (`string`) — profil, np. HEB300; z gwiazdką na końcu = prefiks, np. HEB\* (pominięty = dowolny)<br>`material` (`string`) — gatunek materiału, np. S355J2 (pominięty = dowolny)<br>`nazwa` (`string`) — fragment nazwy elementu, np. S1 (pominięty = dowolna)<br>`klasa` (`string`) — klasa elementu, np. 3 (pominięta = dowolna)<br>`poziom_m` (`number`) — poziom w metrach, np. 3.53 (pominięty = bez filtra poziomu)<br>`poziom_dotyczy` (`string`, jedna z: `gora`, `dol`, `srodek`) — czego dotyczy poziom: gora, dol albo srodek elementu; pominięte = gora<br>`tolerancja_m` (`number`) — tolerancja poziomu w metrach, np. 0.01 (pominięta = 0.002) | nie | nie |
| `dodaj_do_selekcji` | Dodaje do bieżącej selekcji elementy spełniające filtry (jak w poleceniu wyselekcjonuj), nie usuwając tego, co już zaznaczone. | `typ` (`string`, jedna z: `slup`, `belka`, `plyta`, `blacha`, `wszystko`) — rodzaj elementu: slup, belka, plyta (strop betonowy), blacha (stalowa) albo wszystko; pominięty = wszystko<br>`profil` (`string`) — profil, np. HEB300; z gwiazdką na końcu = prefiks, np. HEB\* (pominięty = dowolny)<br>`material` (`string`) — gatunek materiału, np. S355J2 (pominięty = dowolny)<br>`nazwa` (`string`) — fragment nazwy elementu, np. S1 (pominięty = dowolna)<br>`klasa` (`string`) — klasa elementu, np. 3 (pominięta = dowolna)<br>`poziom_m` (`number`) — poziom w metrach, np. 3.53 (pominięty = bez filtra poziomu)<br>`poziom_dotyczy` (`string`, jedna z: `gora`, `dol`, `srodek`) — czego dotyczy poziom: gora, dol albo srodek elementu; pominięte = gora<br>`tolerancja_m` (`number`) — tolerancja poziomu w metrach, np. 0.01 (pominięta = 0.002) | nie | nie |
| `wyczysc_selekcje` | Odznacza wszystko w modelu (czyści selekcję). | — | nie | nie |
| `policz_elementy` | Liczy elementy spełniające filtry (np. ile słupów HEB300) w całym modelu albo wśród zaznaczonych. Niczego nie zaznacza ani nie zmienia. | `typ` (`string`, jedna z: `slup`, `belka`, `plyta`, `blacha`, `wszystko`) — rodzaj elementu: slup, belka, plyta (strop betonowy), blacha (stalowa) albo wszystko; pominięty = wszystko<br>`profil` (`string`) — profil, np. HEB300; z gwiazdką na końcu = prefiks, np. HEB\* (pominięty = dowolny)<br>`material` (`string`) — gatunek materiału, np. S355J2 (pominięty = dowolny)<br>`nazwa` (`string`) — fragment nazwy elementu, np. S1 (pominięty = dowolna)<br>`klasa` (`string`) — klasa elementu, np. 3 (pominięta = dowolna)<br>`poziom_m` (`number`) — poziom w metrach, np. 3.53 (pominięty = bez filtra poziomu)<br>`poziom_dotyczy` (`string`, jedna z: `gora`, `dol`, `srodek`) — czego dotyczy poziom: gora, dol albo srodek elementu; pominięte = gora<br>`tolerancja_m` (`number`) — tolerancja poziomu w metrach, np. 0.01 (pominięta = 0.002)<br>`zakres` (`string`, jedna z: `model`, `selekcja`) — gdzie liczyć: model (cały model) albo selekcja (tylko zaznaczone); pominięty = model | nie | nie |
| `pokaz_selekcje` | Pokazuje listę zaznaczonych elementów: liczbę, podsumowanie wg typu i profilu oraz pierwsze wiersze z id, nazwą i materiałem. | `maks_wierszy` (`integer`) — ile wierszy listy pokazać, np. 20 (pominięte = 30) | nie | nie |
| `odczytaj_wlasciwosci` | Odczytuje właściwości jednego elementu: typ, profil, materiał, klasa, nazwa, punkty i poziomy, długość, masa, numery pozycji. | `id` (`integer`, wymagany) — identyfikator elementu w Tekli (liczba całkowita, np. 1001), zwrócony wcześniej przez polecenie wstawiające | nie | nie |

## tlumaczenie

Tłumaczenie na angielski tekstów biura: opisy techniczne, maile, pisma, notatki, tytuły rysunków, zestawienia. Model tłumaczy wklejony tekst (polski → British English, terminologia Eurokodów i konstrukcji stalowych), sprawdza słownik biura i odpowiada samym tłumaczeniem; nie wykonuje poleceń.

Folder: [profile/tlumaczenie](../profile/tlumaczenie).

| Ustawienie | Wartość |
|---|---|
| `chmura` | — (tylko modele lokalne) |
| `internet` | nie |
| `modele` | `qwen3.5:9b` |
| `zakonczenie` | `model` |
| `max_krokow` | 6 |
| `narzedzia_wbudowane` | `szukaj_wiedzy` |
| `narzedzia_sql` | — |

Bez poleceń gospodarza: sama wiedza i zasady (narzędzia wbudowane wyżej).

## transmittalmaster

TransmittalMaster: ustawia widok listy dokumentów projektu w otwartym programie (grupowanie, filtry, sortowanie, szukanie, zapisane schematy, karty projektów) i mówi, ile dokumentów i jaka masa rysunków jest w grupach. Danych projektu nie zmienia.

Folder: [profile/transmittalmaster](../profile/transmittalmaster).

| Ustawienie | Wartość |
|---|---|
| `chmura` | — (tylko modele lokalne) |
| `internet` | nie |
| `modele` | `qwen3.5:9b` |
| `zakonczenie` | `mieszane` |
| `max_krokow` | 8 |
| `narzedzia_wbudowane` | `szukaj_wiedzy` |
| `narzedzia_sql` | — |
| `rura` | `TransmittalMaster.Sterowanie` (polecenia wykonuje program TransmittalMaster przez rurę nazwaną na tym komputerze — `ProgramPipeExecutor`) |

| Polecenie | Opis | Parametry | Zmienia | Kończy turę |
|---|---|---|---|---|
| `tm_ustaw_widok` | Ustawia widok listy w TransmittalMasterze. Podaj tylko to, co ma się zmienić. Wynik: nowy widok i grupy z liczbą dokumentów i masą. | `grupuj` (`array<string>`) — pola od góry, np. ["Zakres","ODSdocType"]<br>`bez_grupowania` (`boolean`) — true = wyłącz grupowanie<br>`filtry` (`array<object>`) — np. [{"pole":"ODSdocType","wartosci":["EP"]}]; wartosci [] = usuń filtr tego pola<br>`wyczysc_filtry` (`boolean`) — true = usuń wszystkie filtry (przed nowymi)<br>`sortuj` (`string`) — pole sortowania, np. Rewizja; Dokument = według nazwy<br>`malejaco` (`boolean`) — true = malejąco (od najnowszej, od największej)<br>`szukaj` (`string`) — tekst w nazwie albo tytule; "" = wyczyść<br>`schemat` (`string`) — nazwa zapisanego schematu widoku | nie | tak |
| `tm_stan` | Pokazuje, co jest teraz w TransmittalMasterze: karta i projekt, grupowanie, filtry, sortowanie, liczba dokumentów, grupy z masą, nazwy pól i zapisane schematy. | — | nie | nie |
| `tm_wartosci` | Wartości jednego pola w otwartym projekcie z liczbą dokumentów, np. jakie są zakresy albo typy dokumentu. | `pole` (`string`, wymagany) — np. Zakres, ODSdocType, Rewizja | nie | nie |
| `tm_karta` | Przełącza kartę (projekt) w TransmittalMasterze po numerze albo fragmencie nazwy projektu. | `karta` (`string`, wymagany) — np. 2 albo WSP | nie | tak |

## whiteboard

> Umiejętność ukryta: nie ma jej na liście zakładki Code; okno Amadeusza używa jej tylko w zakładce Whiteboard.

Tablica (zakładka Whiteboard): model widzi opis tablicy — teksty użytkownika dosłownie, rysunki ze współrzędnymi, OCR obrazów i odręcznych napisów, a model z obsługą obrazów także jej obraz — i odpowiada tekstem oraz rysunkami na własnej warstwie (linie, strzałki, prostokąty, elipsy, łamane, napisy).

Folder: [profile/whiteboard](../profile/whiteboard).

| Ustawienie | Wartość |
|---|---|
| `chmura` | `anthropic`, `openai`, `google` |
| `internet` | nie |
| `modele` | `qwen3.5:9b` |
| `zakonczenie` | `model` |
| `max_krokow` | 8 |
| `narzedzia_wbudowane` | `kalkulator` |
| `narzedzia_sql` | — |

| Polecenie | Opis | Parametry | Zmienia | Kończy turę |
|---|---|---|---|---|
| `rysuj` | Rysuje na tablicy, na warstwie Amadeusza (osobno od rysunków użytkownika): linie, strzałki, prostokąty, elipsy, łamane i krótkie napisy. Współrzędne w pikselach tablicy: (0, 0) = lewy górny róg, x w prawo, y w dół. | `elementy` (`array<object>`, wymagany) — kształty, np. [{"typ":"strzalka","x":400,"y":120,"x2":310,"y2":200,"kolor":"fioletowy"},{"typ":"tekst","x":405,"y":95,"tekst":"tu podpora"}] | nie | nie |
| `wyczysc_rysunki` | Kasuje wszystkie wcześniejsze rysunki Amadeusza z tablicy (rysunki użytkownika zostają). Tylko gdy użytkownik o to prosi albo przed narysowaniem nowej wersji własnego rysunku. | — | nie | nie |
