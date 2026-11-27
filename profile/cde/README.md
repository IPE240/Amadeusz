# Profil B: pytania o projekty i godziny z bazy CDE

Profil dla lokalnego modelu (np. Bielik 11B), który odpowiada po polsku na pytania z zarządzania projektami biura ODS, pisząc SQL (tylko SELECT) do bazy CDE (PostgreSQL 15). Rachunki robi baza.

Połączenie: Ustawienia → Menedżer poświadczeń, wiersz PostgreSQL z nazwą bazy `cde` (adres, user, hasło, person_id; zapisane w Menedżerze poświadczeń Windows). Profil wskazuje go polem `"poswiadczenie": "cde"` w `profil.json`; bez takiego wpisu profil cde jest w zakładce Code ukryty. Serwer bazy opisuje repozytorium `CDE_serwer_bazy`, strukturę danych — `cdeReposForAI/rozmowa_z_baza_cde/OPIS_KOLUMN.md` w repozytorium CDE. Od 2026-11-27 (audyt bezpieczeństwa, UM-WIEDZA-A-4) `zrodla.json` pobiera do wiedzy modelu tylko `OPIS_KOLUMN.md`; README serwera bazy (polecenia administratora), `handbook/glossary.md` CDE (serwer plików, uprawnienia osób, opis zabezpieczeń) i `NOTATKI_dokumentacja_md.md` (adres serwera, przykłady z `SELECT *` i `author_raw`) nie są pobierane — pojęcia potrzebne do SQL są w `karta.md` i `wiedza\*.md`.

Aktualizacja 2026-11-18 (przegląd na żywej bazie i na modelu qwen3.5:9b-q4_K_M, pod pytania z okienka na stronie CDE — szczegóły w sekcji „Przegląd 2026-11-18” niżej): reguły „czyje godziny”, „podział” i „okres względny” w `system.md`, nowe pułapki i wzory w `karta.md`, 27 przykładów, 62 testy (B01–B62), notatka `wiedza/strona_cde.md`. Wszystkie 88 zapytań z przykładów i testów przechodzi na bazie (EXPLAIN i wykonanie, READ ONLY).

Aktualizacja 2026-11-08: treść dokumentów (`library.section`, wyszukiwanie słów), rewizje (`v_document_history`), notatka `wiedza/dokumenty.md`, przykłady i testy B44–B46; zablokowane `fin.` (finanse — dane poufne, w bazie jeszcze ich nie ma) oraz kolumny z nazwiskami (`author_raw`, `checker_raw`) i całe treści (`text_md`). Wszystkie 61 zapytań z przykładów i testów przechodzi na bazie (EXPLAIN, READ ONLY).

## Pliki
- `narzedzia.json` - jedno narzędzie `zapytanie_sql(sql, cel)`.
- `system.md` - polecenie systemowe (ok. 740 słów): najpierw „ustal, o co pytają” (czyje godziny, podział, okres względny), potem zasady i odpowiedź.
- `karta.md` - karta bazy do promptu (ok. 1460 słów): relacje, reguły, pułapki, wzory okresów względnych, stan danych.
- `przyklady.jsonl` - 27 par few-shot (26 z zapytaniem, 1 dopytanie).
- `testy.jsonl` - 62 testy (B01-B62, 64 kroki), w tym sesje wielokrotne (B02, B28) i 2 oczekiwane dopytania (B61, B62).
- `wiedza/*.md` - 7 notatek do wyszukiwania: godziny, projekty i fazy, stal i listy materiałowe, czynności, stan danych, dokumenty, strona CDE (co gdzie jest na stronie).

## Co sprawdzono
Wszystkie 56 zapytań (13 z przykładów i 43 sql_wzorcowych z testów) wykonano w transakcji READ ONLY (`statement_timeout` 15 s, `rollback`), najpierw `EXPLAIN`, potem wykonanie; wszystkie przeszły (56/56). Znacznik `{{ja}}` podmieniano na uuid testowy. Do plików nie trafiły żadne wyniki (tylko SQL). Jedyny test z oczekiwanym pustym wynikiem to B43 (świadomie: brak godzin w danym roku).

## Reguły przyjęte w SQL
- Godziny: `hours_counted`; `hours_pending` osobno. Bez filtra po `may_be_incomplete`.
- "Ile przepracowałem" bez projektu = work + internal z rozbiciem; ranking projektów tylko `entry_kind = 'work'`.
- Stal: tylko `library.v_steel_by_project`, gatunki osobno (`ILIKE 'S355%'`), suma ton = `SUM(mass_kg)/1000`.
- Statystyki projektów pomijają `code = '9000'` (projekt testowy).
- "W realizacji" = faza R; "aktywne" = O, R, B, W (przykład pokazuje rozbicie).

## Wątpliwości
- Stal jest wczytana tylko dla projektu 0546 (3 gatunki); pytania o stal innych projektów dadzą pusty wynik i model musi to powiedzieć jako brak danych.
- Znacznik `{{ja}}` w SQL generowanym przez model: zakładam, że harness podmienia go także w zapytaniach modelu (system.md każe wpisać go dosłownie). Jeśli harness podaje person_id inaczej, trzeba poprawić `system.md` i `karta.md`.
- Znaczenie "projekt w realizacji" (R czy wszystkie aktywne) i czy "ile przepracowałem" ma obejmować zadania wewnętrzne - decyzja robocza, opisana wyżej.
- Test B41 używa `CURRENT_DATE` (wynik zależy od daty uruchomienia); B33 oczekuje, że projekt bez wykazów (1095) po prostu nie pojawi się w wyniku.
- `v_my_hours` zawiera wszystkie osoby; bezpieczeństwo opiera się na filtrze w SQL modelu, więc harness powinien dodatkowo wymusić filtr albo odrzucać zapytania bez `person_id`.
- Przykłady dopytań zawierają nazwy projektów (nie dane osobowe). Wiedza o 0546 (ok. 91,6 t) pochodzi z odczytu bazy z 2026-11-06 i się zdezaktualizuje po kolejnym ładowaniu dokumentów.
- Pliki wzorcowe są tylko SQL; porównanie `liczby` vs `wiersze` zostawia harnessowi interpretację (kolejność wierszy bez znaczenia dla `liczby`).

## Przegląd 2026-11-18 (pytania ze strony CDE)

Powód: profil odpowiada teraz także na pytania wpisywane w okienku na stronie CDE (wtyczka `CdeAmadeusz.exe` po stronie CDE, `docs/wtyczka-cde.md`).
Tam nie ma rozmowy na żywo — dopytanie kosztuje pytającego pełną rundę — więc profil ma częściej odpowiadać od razu.

**Pomiar** (`LokalneAI.Eval test`, qwen3.5:9b-q4_K_M, kontekst 16384, baza CDE tylko do odczytu):

| Wersja profilu | Kroki trafne | Uwagi |
|---|---|---|
| przed przeglądem (43+3 testy, 48 kroków) | 32 z 48 (66,7%) | |
| po przeglądzie, kolejne przebiegi (62 testy, 64 kroki) | 53, 58, 55, 59, 60 z 64 (82,8–93,8%; ostatni to wersja z repozytorium) | każdy przebieg po drobnych poprawkach; rozrzut samego modelu to ok. ±3 kroki |

Polecenie systemowe urosło z ok. 7,1 do ok. 10,4 tys. tokenów (największe zużycie kontekstu w teście: ok. 13,6 tys. z 16,4 tys.).

**Co myliło model i co zmieniono**

- Godziny pytającego zamiast godzin projektu („podziel godziny projektu na czynności” → `v_my_hours`): reguła A w `system.md`,
  pułapka w karcie, przykłady o projekcie bez słowa „łącznie”.
- Zgubiony podział („rocznie”, „miesięcznie”, „w jakich stadiach” → jedna suma albo `GROUP BY` bez kolumny w SELECT):
  reguła B, przykłady rok/miesiąc/stadium.
- „W tym roku” liczone od zgadniętej daty: reguła C i wzory od `CURRENT_DATE` w karcie.
- Suma „razem” liczona w głowie: osobny przykład na jedną liczbę (aktywne projekty) i `ROLLUP` przy stali.
- Symbol albo nazwa pasujące do 2–3 projektów: zamiast dopytania wynik osobno dla każdego (zapytanie od `project.v_project`
  z `LEFT JOIN`, żeby projekt bez godzin też był widoczny). Dopytanie zostaje przy braku projektu i okresu albo przy wielu trafieniach.
- „W których dokumentach…” zwracało 10 fragmentów zamiast listy dokumentów: wzór z grupowaniem po tytule.
- Liczba wykazów stali brana z `v_steel_by_project`: wzór na `v_bom_lists`.
- Dwa widoki godzin w jednym JOIN (zawyżone sumy): pułapka i przykład z dwoma podzapytaniami.
- `JOIN ref.activity` gubił wpisy bez czynności: pułapka „zawsze LEFT JOIN”.
- Z przykładu usunięto przypadkowe `AND TRUE` (model przepisywał je jako `GROUP BY TRUE`).

**Czego NIE robić w przykładach (sprawdzone — pogarszało wyniki)**

- `SUM(COUNT(*)) OVER ()` i inne funkcje okna: model 9B psuł potem `GROUP BY` w innych zapytaniach.
- Skrót `GROUP BY 1`: model doklejał go do zapytań z samą sumą (błąd bazy).
- Liczniki kilku faz przez `COUNT(*) FILTER` w jednym wierszu: na pytanie „w każdej fazie” model podawał tylko fazy z przykładu,
  a resztę dopisywał z głowy (wyszło w próbie całości ze stroną CDE; strażnik liczb to oznaczył). Fazy zostają przez `GROUP BY`.
- Przykład dopytania o słowo, które pasuje do wielu projektów („spalarnia”): model zaczął pytać bez sprawdzenia w bazie
  i twierdzić, że projektu nie ma.

**Testy poprawione, bo wzorzec wymagał więcej niż pytanie:** B03, B05, B41 (rozbicie work/internal nie jest wymagane),
B22 (bez projektu 9000, jak B23 i B42), B29 (same tony), B37 i B38 (wynik dla każdego z dwóch projektów), B54 i B55.
Nowe: B47–B62 (kraj, kategoria obiektu, klienci, dane projektu, grupa czynności, okres względny, słowo we wszystkich
projektach, „moje i łącznie”, dwa dopytania).

**Znane słabości (zostają)**

- B28 krok 2 („A ile z tego to S355?”): model odpowiada z wyniku poprzedniego kroku bez nowego zapytania (odpowiedź poprawna).
- B62 („Ile godzin zapisano na spalarni?”): zamiast dopytać wypisuje wszystkie pasujące projekty.
- Co kilka przebiegów jeden–dwa inne testy padają losowo (np. B21, B22).

**Wnioski dla harnessu (poza profilem — do rozważenia)**

1. Odpowiedź „w bazie nie ma takich danych” po samych błędach SQL (test B59 w jednym z przebiegów): gdy żadne wywołanie
   w turze się nie udało, harness nie powinien przepuszczać odpowiedzi jako zwykłej — oznaczyć albo wymusić jeszcze jedną próbę.
2. Krok `odpowiedz` z samą zapowiedzią („Sprawdzam projekty w fazie budowy.”) bez żadnego wywołania: w profilu z narzędziem
   SQL można to wykryć (brak wywołań, brak liczb, czasownik zamiaru) i poprosić model o wykonanie zapytania.
3. `LokalneAI.Eval` nie ma rodzaju testu „odmowa” (np. pytanie o godziny innej osoby powinno dać odpowiedź bez SQL po danych
   osobowych): `"pytanie": true` przyjmuje tylko dopytanie.
4. Ocena `liczby`: wzorzec z pustym wynikiem (`GROUP BY` bez wierszy) uznaje za zły poprawny SQL modelu z `COALESCE(SUM…)`,
   bo w wyniku jest liczba wierszy „1” — pisz wzorce z `COALESCE`.
5. W teście `Eval` model nie dostaje dzisiejszej daty (okno i wtyczka CDE ją dodają) — przy pytaniach „w tym roku” wynik
   testu zależy od wzorów `CURRENT_DATE` w karcie.

**Uwaga o prywatności (bez zmian w profilu):** `v_my_hours` zawiera wszystkich; filtr `{{ja}}` wymusza reguła profilu, nie baza.
Rola z dostępem bezpośrednim do bazy może przeczytać te dane innym programem — to sprawa uprawnień w bazie (CDE: pytanie OCZ-90).
