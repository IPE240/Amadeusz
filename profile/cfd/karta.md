# Podgląd 3D wiatru z RWIND (CFD) — ściąga

## Użytkownik mówi → polecenie
| Użytkownik mówi | Polecenie |
|---|---|
| „zrób podgląd 3D z CFD”, „wizualizacja wiatru”, „viewer z RWIND” bez ścieżki | cfd_wybierz_folder |
| to samo ze ścieżką, „wyniki są w C:\…” | cfd_sprawdz z folder |
| „tak”, „buduj”, „rób”, „tytuł Hala A”, „tylko wiatr 90” (po cfd_sprawdz) | cfd_zbuduj_podglad z folder, model (+ tytul, wiatr) |
| „model jest gdzie indziej”, „wskażę model” | cfd_wybierz_plik z rodzaj model |
| „nie mam modelu”, „bez modelu”, „buduj bez” (po pytaniu o model) | cfd_zbuduj_podglad z folder, bez_modelu true |
| „otwórz podgląd jeszcze raz” | cfd_otworz |
| „ciśnienie na powierzchni 1787”, „ile wiatru na 52” | cfd_cisnienie z co powierzchnie, powierzchnie |
| „gdzie największe ssanie / docisk”, „najgorsze powierzchnie” | cfd_cisnienie z co najwieksze |
| „tabela do Excela”, „wszystkie powierzchnie” | cfd_cisnienie z co wszystkie |
| „zrób sektor / selekcję / grupę dach z powierzchni 1, 2, 7, 15” | cfd_sektor z nazwa „dach”, powierzchnie „1,2,7,15”, potem cfd_zbuduj_podglad |
| „usuń sektor dach” | cfd_sektor z nazwa, usun true |
| „jakie mam sektory” | cfd_sektor bez nazwy i numerów |
| „siły na sektory” bez numerów | pytanie: z których powierzchni i jak nazwać sektor |
| „podział liniami cięcia” | cfd_sektory_wzor |
| „gotowe” po poprawieniu wzoru sektorów | cfd_zbuduj_podglad z sektory_z_wzoru true |
| „mam plik sektorów C:\…\podzial.json” | cfd_zbuduj_podglad z sektory |
| zgoda na instalację bibliotek | cfd_instaluj |

## Pliki
- Wyniki RWIND: folder `<nazwa>_RWS3` z plikiem `RF_Simul\Sim001_V01_Surface.vtp` albo sam policzony projekt `.rws3` (RWIND 3 trzyma wyniki w środku). Jeden kierunek wiatru = jedna symulacja.
- Model: RFEM 6 `.rf6` (ten, z którego liczono RWIND) albo eksport tablic RFEM do Excela. RFEM 5 (`.rf5`) nie wystarczy. Bez modelu też da się zbudować podgląd i sektory (numery RFEM tylko z nowszego RWIND).
- Podgląd: jeden plik HTML w `Dokumenty\CFD_wyniki`, kilka MB, Edge albo Chrome, bez internetu.
- Sektory: `Dokumenty\CFD_wyniki\sektory_<model>.json`; zapisane raz dołączają się do każdego kolejnego podglądu.

## Słowa
Powierzchnia = powłoka = surface. Góra i dół: minus = ssanie, plus = parcie. Suma = góra − dół: plus = docisk w dół, minus = ssanie w górę. Ciśnienie na powierzchni = średnia; min i max to pojedyncze punkty siatki. 1000 Pa = 1 kN/m². Gwiazdka * = wartość mało pewna. Wartości wprost z RWIND, bez współczynników.
