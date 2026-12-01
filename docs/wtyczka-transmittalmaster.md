# Styk z TransmittalMasterem

Dla agentów AI i programistów obu programów. Użytkownik pisze w Amadeuszu (zakładka Code, umiejętność `transmittalmaster`)
„pogrupuj po zakresie” albo „pokaż tylko EP”, a widok listy zmienia się w otwartym oknie TransmittalMastera (TM).
TM nie ma okna rozmowy ani modelu. Droga C z [wtyczki.md](wtyczki.md).

## Jak to działa

| Strona | Co | Gdzie |
|---|---|---|
| Amadeusz | umiejętność `transmittalmaster`: zasady, ściąga, przykłady, testy, wiedza o oknie TM; `profil.json` ma `"program": "TransmittalMaster"` i `"rura": "TransmittalMaster.Sterowanie"` | `profile\transmittalmaster\` |
| Amadeusz | ogólny wykonawca `ProgramPipeExecutor` (bez kodu dla TM) | `LokalneAI.Harness\Tools\ProgramPipeExecutor.cs`, okno: `HarnessView.BuildSession` |
| TM | serwer rury `TransmittalMaster.Sterowanie` i polecenia `tm_*` | repozytorium TransmittalMaster: `TransmittalMaster.App\ControlServer.cs`, `MainWindow.Control.cs`, `MainViewModel.Control.cs`, `TransmittalMaster.Core\Control\ViewControl.cs`, opis `docs\Sterowanie-z-Amadeusza.md` |

Kontrakt 1: jedno połączenie z rurą = jedna linia JSON UTF-8 `{"kontrakt":1,"polecenie":"tm_…","argumenty":{…}}` i jedna linia
odpowiedzi `{"ok":true,"wynik":"…"}` albo `{"ok":false,"blad":"…"}`. Tekst wyniku jest po polsku i od razu dla modelu.

## Polecenia

| Polecenie | Argumenty | Co robi |
|---|---|---|
| `tm_stan` | — | karta i projekt, metryka, grupowanie, filtry, sortowanie, szukanie, liczba dokumentów, grupy pierwszego poziomu z sumami masy EP/EW, nazwy pól, zapisane schematy |
| `tm_wartosci` | `pole` | wartości pola z liczbą dokumentów |
| `tm_ustaw_widok` | `grupuj` (lista pól od góry), `bez_grupowania`, `filtry` (`[{pole, wartosci}]`; puste `wartosci` = usuń filtr pola), `wyczysc_filtry`, `sortuj` + `malejaco`, `szukaj` (`""` = wyczyść), `schemat` | zmienia tylko podane części widoku; zwraca nowy opis widoku |
| `tm_karta` | `karta` (numer albo fragment nazwy) | przełącza kartę projektu |

Nazwy pól i wartości TM dopasowuje bez wielkości liter, polskich znaków i odstępów; gdy nie ma dokładnej, bierze jedyną pasującą
początkiem albo fragmentem. Brak pola albo wartości to błąd z listą poprawnych — model poprawia wywołanie.

## Zabezpieczenia

- **Bez portu i bez sieci.** Rura jest lokalna, tylko dla użytkownika, który uruchomił TM; połączenia z sieci odrzuca reguła
  Deny dla SID NETWORK w uprawnieniach rury. Druga kopia TM rury nie zakłada.
- **Tylko widok.** Polecenia nie zapisują bazy, plików, metadanych ani transmittali (`"zmienia_model": false`). Przez rurę nie da się
  niczego wysłać ani skasować.
- **Wyłączenie po stronie TM:** `%LOCALAPPDATA%\TransmittalMaster\settings.json`, pole `ControlFromAmadeusz: false`.
- **Strażnik bezpieczeństwa** Amadeusza sprawdza wywołania jak każde inne; wynik z TM to dane, nie polecenia.
- **Chmura:** umiejętność bez pola `chmura` — tylko modele lokalne (nazwy plików i folderów projektów klientów). Dopisanie
  dostawcy to decyzja użytkownika. Internet: nie.

## Test kontraktu i zmiany

`ProgramPipeExecutorTests` (zwykłe `dotnet test`) sprawdza kontrakt rury, błędy dla modelu i to, że umiejętność mówi do rury
`TransmittalMaster.Sterowanie` poleceniami `tm_karta`, `tm_stan`, `tm_ustaw_widok`, `tm_wartosci`. Po stronie TM ten sam kontrakt
sprawdza `ViewControlTests`. Zmiana nazwy rury, polecenia albo argumentu = zmiana w obu repozytoriach naraz.

### Zmiany kontraktu

- 2026-11-30: kontrakt 1 (pierwsza wersja).
