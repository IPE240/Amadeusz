# Siły na sektory: plik podziału, Fx, Fy, Fz

Siły Fx, Fy, Fz na sektory dachu podgląd pokazuje tylko z plikiem podziału (.json). Podział wymyśla konstruktor, nie asystent.
Polecenie cfd_sektory_wzor robi wzór z wymiarami modelu (trzy równe pasy wzdłuż X) w `Dokumenty\CFD_wyniki\sektory_<model>.json` i otwiera go w Notatniku.
Po poprawieniu i zapisaniu pliku podgląd buduje się jeszcze raz z sektorami. Strzałki pokazują kierunek siły, nie punkt przyłożenia.

# Plik podziału na sektory: cięcia, linia, strona, reszta, niczyje

`ciecia` są sprawdzane po kolei. Linia = dwa punkty [X, Y] w rzucie, w metrach, w układzie RFEM.
Powierzchnia, której środek leży po stronie `strona` linii, trafia do `sektor`: x- = mniejsze X, x+ = większe X, y- = mniejsze Y, y+ = większe Y.
Reszta przechodzi do następnego cięcia, a na końcu do sektora `reszta`.
`niczyje` = numery powierzchni wspólnych i sektor, do którego je doliczać (np. {"101": "S1"}); w podglądzie przełącznik „dolicz części niczyje”.
`podpisy` (opcjonalnie) = gdzie napisać nazwę sektora, np. {"S1": [5, 10]}.
