# TransmittalMaster — ściąga

## Pojęcia
- Dokument = jeden rysunek albo plik we wszystkich rewizjach i formatach (np. B-101 w R01 i R02, PDF i DWG). Lista pokazuje dokument przy najnowszej rewizji.
- Karta = jeden projekt (folder). Kilka kart jak w przeglądarce.
- Metryka = reguły projektu, które z nazwy i folderu pliku wyliczają pola (zakres, typ dokumentu, rewizja…).

## Pola
- Zawsze: Folder, Tytuł, Stadium, Rewizja, Numer rewizji, Transmittal, Format, Data modyfikacji, Data utworzenia, Rozmiar, W bazie, Stan masy, Masa, Rodzaj rysunku.
- Z metryki projektu, np. ODS: Projekt, Zakres, Pod-zakres, Pod-pod-zakres, ODSdocType, Grupa.
- Typ dokumentu w metryce ODS to pole **ODSdocType**. Wartości: ED (rysunki montażowe), Assembly (rysunki złożeniowe), EP (rysunki elementów pojedynczych), NC (pliki do maszyn), List (zestawienia), MOD (model 3D), Opis.
- Zakres, Pod-zakres = foldery części projektu, np. hala, budynek, etap.
- „Bez wartości” = dokumenty bez tego pola. Rewizje mają postać R01, R02…

## Masa
- Masa rysunku w kg: EP (elementy pojedyncze) i EW (elementy wysyłkowe) liczy się osobno i nigdy nie dodaje.
- Wynik tm_ustaw_widok i tm_stan podaje przy grupach sumy, np. „EP 34 776,1 kg”. „Brak masy 3 z 10” = 3 rysunki bez policzonej masy.

## Przykłady
- „pokaż tylko EP” → filtry [{"pole":"ODSdocType","wartosci":["EP"]}]
- „tylko PDF-y” → filtry [{"pole":"Format","wartosci":["PDF"]}]
- „od najnowszych zmian” → sortuj "Data modyfikacji", malejaco true
