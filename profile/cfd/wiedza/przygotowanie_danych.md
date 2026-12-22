# Skąd wziąć wyniki RWIND, plik VTP, folder RWS3

Potrzebne są ciśnienia na powierzchniach: plik `Sim001_V01_Surface.vtp`. Starszy RWIND zapisuje go w folderze `<nazwa>_RWS3\RF_Simul` obok projektu.
RWIND 3 trzyma wyniki w samym pliku projektu `.rws3` (po obliczeniach i zapisaniu): wystarczy wskazać ten plik albo jego folder.
Program kopiuje wtedy wyniki do `Dokumenty\CFD_wyniki\z_rws3`; projekt jest tylko czytany (potrzebna biblioteka olefile).
Jeden kierunek wiatru to jedna symulacja: 8 kierunków = 8 folderów `_RWS3` albo 8 plików `*_Surface.vtp`.
Kierunek program bierze z nazwy (`225 stopni`, `225deg`, `225°`), a bez niego z pliku.
Gdy wyników nie ma: otwórz projekt w RWIND, uruchom obliczenia (Calculate) dla wszystkich kierunków i poczekaj do końca.

# Model RFEM 6 (.rf6), eksport tablic do Excela, RFEM 5

Najlepiej z modelem RFEM 6 (`.rf6`), z którego liczono RWIND: program przypisuje siatkę RWIND do numerów powierzchni i sprawdza, czy leży na modelu.
Model nie musi być policzony i RFEM nie musi być otwarty ani zainstalowany. Model obrócony, przesunięty albo w mm program sam dopasowuje (patrz problemy).
Bez modelu podgląd też powstanie: nowszy RWIND zapisuje numery powierzchni RFEM w wynikach, starszy tylko numery grup siatki RWIND. Sektory z numerów powierzchni (cfd_sektor) działają też bez modelu.
Zamiast `.rf6` może być eksport tablic RFEM do Excela z arkuszami Nodes, Lines, Surfaces (łuki zastąpione cięciwami).
Model RFEM 5 (`.rf5`) nie wystarczy: otwórz go w RFEM 6 i zapisz jako `.rf6` albo wyeksportuj tablice do Excela.
Każda połać albo ściana, dla której chcesz ciśnienie, ma być osobną powierzchnią. Numery powierzchni do 65535.

# Jak ułożyć pliki w folderze projektu CFD

Najprościej: jeden folder, a w nim model `.rf6` i wszystkie foldery `_RWS3` (podfoldery są przeszukiwane, do 6 poziomów).
Wyniki mogą też leżeć w podfolderze, a model folder albo dwa wyżej — program go znajdzie.
Kilka modeli `.rf6` w folderze: program pokaże listę i trzeba wskazać właściwy.
Te same wyniki skopiowane w dwa miejsca program pomija; dwie różne symulacje tego samego kierunku pokazuje osobno.
Dane z dysku sieciowego najlepiej skopiować na dysk lokalny (plik VTP ma zwykle 20–60 MB).
