# Instalacja: Python, repozytoria cfd_vtp i cfd_prezentacja, biblioteki

Umiejętność potrzebuje na komputerze: Pythona 3.10 lub nowszego (python.org, zaznacz „Add python.exe to PATH”) oraz dwóch repozytoriów obok siebie:
`C:\ODS\cfd_vtp` (liczy ciśnienia) i `C:\ODS\cfd_prezentacja` (buduje podgląd, w nim skrypt `amadeusz.py`).
Biblioteki numpy i openpyxl instaluje polecenie cfd_instaluj (za zgodą, potrzebny internet) albo `C:\ODS\cfd_vtp\instaluj.bat`.
RFEM i RWIND nie muszą być zainstalowane.

# Folder poza dozwolonymi, pytanie o dostęp

Amadeusz czyta tylko foldery dozwolone w zakładce Code (pole folderów). Folder spoza nich: Amadeusz sam zapyta, czy dać dostęp — kliknij „Tak”.
Wyniki i tak zapisują się tylko w `Dokumenty\CFD_wyniki`; pliki projektu są tylko czytane.

# Problemy: siatka nie pasuje do modelu, brak wyników, puste powierzchnie

„Siatka RWIND nie leży na żadnej powierzchni” = wyniki z innego modelu albo model przesunięty po wysłaniu do RWIND — wskaż właściwy `.rf6` albo policz RWIND ponownie.
„Nie umiem odczytać obrysu” = brzeg ze splajnów, NURBS albo okręgów; te powierzchnie nie mają wyników.
Powierzchnia bez ciśnień = nie brała udziału w symulacji albo jest mniejsza niż oczko siatki RWIND.
Brak wyników RWIND = projekt nie był liczony (folder `_RWS3` powstaje po obliczeniach).
