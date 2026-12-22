# Jak oglądać podgląd 3D: mysz, obrót, przesuwanie, kliknięcie powierzchni

Podgląd to jeden plik HTML. Otwiera się dwuklikiem w Edge albo Chrome, bez internetu i bez programu Dlubal.
Lewy przycisk myszy obraca, prawy (albo Shift + lewy) przesuwa, kółko powiększa.
Kliknięcie powierzchni pokazuje po prawej jej max, średnią i min dla góry, dołu i sumy oraz pokrycie.
Najechanie myszą pokazuje wartość w punkcie i współrzędne X, Y, Z w metrach (układ RFEM).
Tabela „Wszystkie powierzchnie” po prawej: kliknięcie nagłówka sortuje, wiersz pokazuje powierzchnię na modelu.

# Lewy panel podglądu: kierunek wiatru, góra, dół, suma, kolory, skala, widoki

Kierunek wiatru: przyciski kierunków; zielona strzałka na modelu pokazuje, skąd wieje.
Ciśnienie: strona, na którą patrzysz, z góry, z dołu albo suma (góra − dół).
Kolor: rozkład w punktach siatki albo jeden kolor na powierzchnię (max, średnia, min); „wartości na powierzchniach” wypisuje liczby na modelu.
Skala [Pa]: zakres od–do, „dwie skale złączone w zerze” (parcie czerwone, ssanie niebieskie), „kolory płynne”.
Widok: Izometria, Z góry, Z dołu, Od spodu, Z wiatrem; granice i numery powierzchni; inne obiekty RWIND (słupy, budynki) do włączenia.
Szary kolor = RWIND nie ma tam wartości.

# Gdzie jest plik podglądu, nazwa, wysłanie mailem, ponowne otwarcie

Plik trafia do `Dokumenty\CFD_wyniki` i nazywa się `<tytuł albo nazwa modelu>_podglad3D.html`. Istniejący plik nie jest nadpisywany: powstaje `_2`, `_3`.
Ma kilka do kilkunastu MB i można go wysłać mailem albo wrzucić do folderu projektu — odbiorca nie potrzebuje żadnego programu.
Budowa trwa około 1–2 s na kierunek wiatru. Podgląd otwiera się sam po zbudowaniu; ponownie otwiera go polecenie cfd_otworz.
