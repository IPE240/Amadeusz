# Sektory: selekcja, grupa powierzchni, nazwa, siły Fx, Fy, Fz

Sektor to nazwana grupa powierzchni, np. dach = 1, 2, 7, 15. Numery i nazwę podaje użytkownik, nie asystent.
Polecenie cfd_sektor zapisuje sektor w `Dokumenty\CFD_wyniki\sektory_<model>.json` (bez modelu: sektory_<folder>.json).
Zapisane sektory dołączają się same do każdego kolejnego podglądu (cfd_zbuduj_podglad). Działa też bez modelu RFEM.
Jedna powierzchnia należy do jednego sektora: numer podany w nowym sektorze program przenosi ze starego i pisze o tym UWAGA.
Numery, których nie ma w modelu, program pomija i wypisuje. Zakres: „20-35”. Usunięcie: cfd_sektor z usun=true.

# Sektory na podglądzie 3D: włączanie, wyłączanie, kolory, siły

W lewym panelu „Podział na sektory” każdy sektor ma pole do zaznaczenia i kolor. Odznaczony sektor znika z modelu,
z tabeli powierzchni i z sił. Przyciski: wszystkie, żadna, odwróć, „Dopasuj widok do zaznaczonych”.
„pokaż tylko zaznaczone sektory” odznaczone = widać cały model. Kolor „sektory” maluje sektory ich kolorami, ale ukrywanie
działa przy każdym kolorze (także przy ciśnieniach). Powierzchnie bez sektora mają pole „bez sektora”.
„wypadkowe siły Fx, Fy, Fz” = tabela i strzałki dla zaznaczonych sektorów, w kN, w osiach modelu RFEM, wprost z RWIND.
Strzałki pokazują kierunek siły, nie punkt przyłożenia.

# Plik podziału na sektory: sektory, cięcia, linia, strona, reszta, niczyje

`sektory` = nazwa → numery, np. {"dach": "1, 2, 7, 15", "ściany": "20-35"}. Najprostsze; tak zapisuje cfd_sektor.
`ciecia` (dla powierzchni spoza „sektory”) sprawdzane po kolei. Linia = dwa punkty [X, Y] w rzucie, w metrach, w układzie RFEM.
Powierzchnia, której środek leży po stronie `strona` linii, trafia do `sektor`: x- = mniejsze X, x+ = większe X, y- = mniejsze Y, y+ = większe Y.
Reszta przechodzi do następnego cięcia, a na końcu do sektora `reszta`. Wzór z liniami: cfd_sektory_wzor (Notatnik).
`niczyje` = numery powierzchni wspólnych i sektor, do którego je doliczać (np. {"101": "S1"}); w podglądzie przełącznik „dolicz części niczyje”.
`podpisy` (opcjonalnie) = gdzie napisać nazwę sektora, np. {"S1": [5, 10]}.
