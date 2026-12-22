# Znaki ciśnienia: ssanie, parcie, docisk, góra, dół, suma

Góra i dół: minus = ssanie, plus = parcie na tę stronę.
Suma = góra − dół: plus = docisk w dół, minus = ssanie w górę (podrywanie).
Dla powierzchni prawie pionowej „góra” to strona zwrócona w kierunku osi, którą podaje wynik (np. „+Y”).
Jednostki: Pa; 1000 Pa = 1 kN/m². Siły na sektory w kN, w osiach modelu RFEM.

# Średnia czy max: które ciśnienie brać, gwiazdka, pokrycie

„Ciśnienie na powierzchni” to średnia ważona polem. Max i min to pojedyncze punkty siatki RWIND i mogą być szpilkami numerycznymi.
Gwiazdka * = wartość mało pewna: RWIND ma dane na mniej niż połowie powierzchni albo siatka jest zgrubna (zdublowana).
Pokrycie = część pola, dla której RWIND podaje wartość. „brak” = RWIND nie ma wartości z tej strony.
Wartości są wprost z RWIND, bez współczynników bezpieczeństwa i bez norm. Asystent nie ocenia nośności.

# Tabela do Excela: kolumny, gdzie zapisana

Tabela wszystkich powierzchni trafia do `Dokumenty\CFD_wyniki\Cisnienia.xlsx` (bez nadpisywania).
Arkusz „Ciśnienia”: wiatr, symulacja, powierzchnia, pole, góra/dół/suma × max, średnia, min, pokrycie góra i dół, mało pewne.
Arkusz „Opis” powtarza znaki i listę plików źródłowych.
