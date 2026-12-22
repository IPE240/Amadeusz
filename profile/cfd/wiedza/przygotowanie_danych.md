# Skąd wziąć wyniki RWIND, plik VTP, folder RWS3

RWIND zapisuje wyniki w folderze `<nazwa>_RWS3`, który powstaje obok projektu `.rws3` dopiero po obliczeniach.
Potrzebny plik to `<nazwa>_RWS3\RF_Simul\Sim001_V01_Surface.vtp` (ciśnienia na powierzchniach). Sam plik `.rws3` nie wystarczy.
Jeden kierunek wiatru to jedna symulacja: 8 kierunków = 8 folderów `_RWS3` albo 8 plików `*_Surface.vtp`.
Kierunek program bierze z nazwy (`225 stopni`, `225deg`, `225°`), a bez niego z pliku.
Gdy wyników nie ma: otwórz projekt w RWIND, uruchom obliczenia (Calculate) dla wszystkich kierunków i poczekaj do końca.

# Model RFEM 6 (.rf6), eksport tablic do Excela, RFEM 5

Podgląd potrzebuje modelu RFEM 6 (`.rf6`), z którego liczono RWIND: przypisuje siatkę RWIND do numerów powierzchni po położeniu.
Model nie musi być policzony i RFEM nie musi być otwarty ani zainstalowany. Nie przesuwaj i nie przenumerowuj modelu po wysłaniu do RWIND.
Zamiast `.rf6` może być eksport tablic RFEM do Excela z arkuszami Nodes, Lines, Surfaces (łuki zastąpione cięciwami).
Model RFEM 5 (`.rf5`) nie wystarczy: otwórz go w RFEM 6 i zapisz jako `.rf6` albo wyeksportuj tablice do Excela.
Każda połać albo ściana, dla której chcesz ciśnienie, ma być osobną powierzchnią. Numery powierzchni do 65535.

# Jak ułożyć pliki w folderze projektu CFD

Najprościej: jeden folder, a w nim model `.rf6` i wszystkie foldery `_RWS3` (podfoldery są przeszukiwane, do 6 poziomów).
Wyniki mogą też leżeć w podfolderze, a model folder albo dwa wyżej — program go znajdzie.
Kilka modeli `.rf6` w folderze: program pokaże listę i trzeba wskazać właściwy.
Te same wyniki skopiowane w dwa miejsca program pomija; dwie różne symulacje tego samego kierunku pokazuje osobno.
Dane z dysku sieciowego najlepiej skopiować na dysk lokalny (plik VTP ma zwykle 20–60 MB).
