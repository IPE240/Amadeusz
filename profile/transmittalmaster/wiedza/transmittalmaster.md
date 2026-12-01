# TransmittalMaster — co robi się w oknie programu

TransmittalMaster (TM) to program biura do dokumentacji projektu: lista dokumentów, metryka, baza `_baza.json`, metadane w plikach i wysyłka do klienta z transmittalem. Amadeusz ustawia tylko widok listy. Wszystko niżej robi użytkownik w oknie TM.

## Otwieranie projektu i karty
- **Wybierz folder** otwiera folder projektu. Program tylko czyta nazwy plików i foldery.
- Każdy projekt może mieć swoją kartę, jak w przeglądarce. Kartę przełącza też Amadeusz (tm_karta).

## Metryka
- **Menedżer metryk** przypisuje projektowi metrykę: reguły, które z nazwy i folderu pliku wyliczają pola (zakres, typ dokumentu, rewizję).
- Po zmianie metryki **Scal właściwości bazy** przenosi wartości pod nowe nazwy pól.

## Lista dokumentów (to ustawia Amadeusz)
- Lewy panel: **Grupuj** (poziomy od góry), **Filtruj** (pole i zaznaczone wartości, daty od–do, liczby od–do), **Sortuj** (poziomy; pole wyboru mówi, czy działa).
- Pole szukania nad listą szuka w nazwie i tytule.
- **Schematy widoku**: zapisany zestaw grupowania, filtrów i sortowania pod nazwą.
- **Kolumny**: dodatkowe kolumny z właściwościami. Szerokość zmienia uchwyt na krawędzi nagłówka.
- **Wszystkie rewizje** pokazuje każdą rewizję w osobnym wierszu. **Skróć nazwy** ukrywa wspólny początek nazw.

## Baza i metadane
- **Buduj bazę JSON** zapisuje właściwości plików w `_baza.json`. **Aktualizuj bazę JSON** odświeża zaznaczone pliki.
- **Przypisz metadane** zapisuje właściwości wielu plików naraz, po podglądzie zmian.
- Prawy przycisk na wierszu otwiera panel właściwości.

## Masa rysunkowa EP i EW
- **Policz masy** czyta masę z tabelek na rysunkach PDF zaznaczonych dokumentów. Liczy się tylko na to polecenie.
- EP to elementy pojedyncze, EW elementy wysyłkowe. EP i EW nigdy się nie dodają.
- Brak masy: kolumna **Stan masy** mówi dlaczego (Niepoliczona, Brak tabelki, Brak PDF…). Masę wpisuje się ręcznie w polu **Masa [kg]** panelu właściwości.

## Wysyłka
- **Wyślij do klienta** otwiera kreator transmittala dla zaznaczonych dokumentów (folder sieciowy, FTP albo SharePoint). Transmittal zostaje w bazie.
- Miejsca wysyłki: okno **Miejsca wysyłki**.

## Sterowanie z Amadeusza
- Amadeusz łączy się z otwartym TM przez rurę nazwaną `TransmittalMaster.Sterowanie` na tym komputerze, bez sieci.
- Gdy TM nie jest uruchomiony, polecenia zwracają błąd: trzeba otworzyć TM.
- Wyłączenie: w `%LOCALAPPDATA%\TransmittalMaster\settings.json` pole `ControlFromAmadeusz` na `false`.
