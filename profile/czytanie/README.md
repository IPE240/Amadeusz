# Umiejętność `czytanie`: pliki jako Markdown dla modelu

Program zamienia plik na Markdown sam, bez AI (`DocumentConverter` w `LokalneAI.Harness.Ocr`), a model dostaje gotowy tekst:

| Plik | Jak |
|---|---|
| Word `.docx` | odczyt pliku bez Worda: nagłówki → `#`, listy, tabele → tabele Markdown, przypisy na końcu; obrazy pominięte (z notą) |
| PDF | warstwa tekstowa strona po stronie (`## Strona N`); strony bez tekstu (skany) przez OCR, gdy w Ustawieniach → OCR i czytanie plików jest „OCR stron bez tekstu” |
| PNG, JPG, TIFF, BMP | OCR (Tesseract) z ustawieniami z Ustawień → OCR i czytanie plików |

Na początku pliku `.md` jest nagłówek YAML (źródło, typ, data, metoda, pewność OCR, „Amadeusz (bez AI)”).

- `czytaj_dokument` — treść częściami (`czesc`), bez zapisu i bez pytania. Wynik konwersji zostaje w pamięci, więc kolejne
  części długiego skanu nie robią OCR od nowa.
- `dokument_do_md` — zapis `<nazwa>.<rozszerzenie>.md` obok pliku (albo `wynik`), także dla folderu (`wzorzec`); zapis za zgodą,
  istniejący `.md` — z ostrzeżeniem.
- `pdf_info` — jak w `ocr` i `office`.

Ten sam konwerter jest w oknie bez modelu: Ustawienia → OCR i czytanie plików → „Zamień pliki na Markdown…”.

Domyślnie we wszystkich profilach (`WorkProfileSetting.AlwaysOn`, dopisana raz). Ma narzędzia, więc przy łączeniu jest „rolą”:
`chmura` dopuszcza wszystkich dostawców, a `internet` jest włączony, żeby część wspólna z resztą niczego nie zawężała.
`zakonczenie: mieszane` — po czytaniu model widzi wynik i odpowiada. Uwaga: sama `tekla` ma `auto` (koniec bez drugiego
wywołania modelu po poleceniu); z `czytanie` tura staje się „mieszana”, więc dla najszybszych poleceń Tekli można ją odznaczyć.
Wykonawca to `OcrExecutor` (te same dozwolone foldery co `pliki`).
