# Umiejętność `cs_ifc`: IFC w CS-check

Część zestawu umiejętności z repozytorium CS (podział i decyzje: `profile\cs_program\README.md`). Zakres: jak CS czyta IFC
(IfcOpenShell i web-ifc), bliźniak analityczny pręta i blachy, jednostki (najczęstsze źródło pomyłek), nazwy i katalog profili,
psety eksportu wzbogaconego IFC, narzędzia (dopisywanie psetów, spis IFC, DXF, `.csx`).

## Pliki
| Plik | Co to |
|---|---|
| `profil.json` | profil wiedzy; `internet: true` (publiczna dokumentacja buildingSMART, IfcOpenShell, producentów CAD), bez `chmura` |
| `system.md` | rola i 7 zasad, w tym obowiązek podawania jednostek |
| `karta.md` | ściąga: ekstrakcja, bliźniak analityczny, jednostki, skróty profili, psety, narzędzia, mapa „pytanie → plik” |
| `przyklady.jsonl` | 10 przykładów (9 wyszukiwań, 1 kalkulator) |
| `testy.jsonl` | 6 testów CI01–CI06 |
| `zrodla.json` | 23 pliki z nazwy: docs/reference (IFC_GEOMETRY, PSET_SEMANTICS, UNITS, SCHEMA_REFERENCE), how-to/IFC_DOPISZ_PSETY i ODTWORZENIE_BAJTOW_Z_DYSKU, IFCOPENSHELL_USAGE_GUIDE, dwie notatki docs/notes (osie bez BREP, strip fillets), IQ_CS_MANIFEST_v1, handbook (web-ifc, profile_naming, catalog_columns, kontrakt_giecia_pretow, glossary/geometria), README modułów pret, blacha, blacha_type, pret_wirtualny, powierzchnia, krata, cut_attribution, export |
| `wiedza/ifc_w_cs.md` | 8 sekcji streszczenia w gicie |

## Uwagi
- Od 2026-11-27 (audyt bezpieczeństwa, UM-WIEDZA-B-5 i B-7) nie są pobierane `tools/ifc_spis/README.md` i wykład
  `WYKLAD_PREANALIZA_IFC_SPIS_BUDOWY` (prawdziwe ścieżki teczek na dysku budowy i gotowe polecenie skanowania całego dysku),
  wstrzymany plan `PLAN_KATALOG_PROFILI_Z_NORM` ani raport `docs/notes/COMPARE_BRNO_*` (model klienta); `docs/notes/` jest
  wymienione z nazwy zamiast gwiazdki. O spisie IFC mówi tylko streszczenie `wiedza/ifc_w_cs.md`.
- `SCHEMA_REFERENCE.md` (38 KB) jest w źródłach, bo pytania „gdzie w bazie jest X” padają często; kolumny per tabela są generowane i nie są pobierane.
