# Instalacja: Python, repozytoria cfd_vtp i cfd_prezentacja, biblioteki

Umiejętność potrzebuje na komputerze: Pythona 3.10 lub nowszego (python.org, zaznacz „Add python.exe to PATH”) oraz dwóch repozytoriów obok siebie:
`C:\ODS\cfd_vtp` (liczy ciśnienia) i `C:\ODS\cfd_prezentacja` (buduje podgląd, w nim skrypt `amadeusz.py`).
Biblioteki numpy, openpyxl i olefile (odczyt `.rws3`) instaluje polecenie cfd_instaluj (za zgodą, potrzebny internet) albo `C:\ODS\cfd_vtp\instaluj.bat`.
RFEM i RWIND nie muszą być zainstalowane.

# Folder poza dozwolonymi, pytanie o dostęp

Amadeusz czyta tylko foldery dozwolone w zakładce Code (pole folderów). Folder spoza nich: Amadeusz sam zapyta, czy dać dostęp — kliknij „Tak”.
Wyniki i tak zapisują się tylko w `Dokumenty\CFD_wyniki`; pliki projektu są tylko czytane.

# Problemy: siatka nie pasuje do modelu, brak wyników, puste powierzchnie

„Siatka RWIND nie leży na żadnej powierzchni” = wyniki z innego modelu albo model przesunięty po wysłaniu do RWIND — wskaż właściwy `.rf6` albo zbuduj podgląd bez modelu.
Część powierzchni bez siatki, a reszta pasuje: program to zgłasza (model zmieniony po wysłaniu do RWIND albo RWIND liczył tylko część).
„Nie umiem odczytać obrysu” = brzeg ze splajnów, NURBS albo okręgów; te powierzchnie nie mają wyników.
Powierzchnia bez ciśnień = nie brała udziału w symulacji albo jest mniejsza niż oczko siatki RWIND.
Brak wyników RWIND = projekt nie był liczony (po obliczeniach wyniki są w pliku `.rws3` albo w folderze `_RWS3`).
Hala zamknięta: RWIND liczy tylko stronę zewnętrzną, więc „dół” i „suma” są puste, a „największe ssanie i docisk” nie istnieją — patrz ciśnienie na wybranych powierzchniach.

# Model obrócony, przesunięty, w milimetrach albo inny

Program sam porównuje siatkę RWIND z modelem. Obrót wokół osi pionowej, przesunięcie, oś Z w dół i model w mm albo cm poprawia (z numerami RFEM z nowszego RWIND dokładnie, w starszym przez dopasowanie kształtu) i mówi, jaką poprawkę zrobił — sprawdź ją na podglądzie.
Bryła symetryczna (np. prostokątna hala) obrócona o 180° pasuje w dwóch położeniach: program nie zgaduje, tylko pyta o model ustawiony jak w RWIND albo proponuje podgląd bez modelu.
Inny model (zgodność poniżej 60 % po wszystkich próbach): pytanie o właściwy `.rf6` albo podgląd bez modelu. Odbicia lustrzanego program nie szuka.
