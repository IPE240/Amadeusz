# Gdzie są pliki Amadeusza: ustawienia, rozmowy, historia, błędy

- program: `%ProgramFiles%\Amadeusz\` (tylko do odczytu; umiejętności w `profile\` obok programu, `MANIFEST.json` = sumy SHA-256);
- ustawienia: `%APPDATA%\LokalneAI\ustawienia.json`;
- liczniki tokenów bramy: `%APPDATA%\LokalneAI\tokeny.json`;
- klucze API: `%APPDATA%\LokalneAI\klucze.json` (zaszyfrowane kontem Windows — nie ruszać);
- rozmowy Code: `<folder grupy>\.amadeusz\*.json`, bez grupy `Dokumenty\Amadeusz\.amadeusz\`;
- rozmowy Czatu: `Dokumenty\Amadeusz\Czat\`;
- historia Czatu: `%LOCALAPPDATA%\LokalneAI\historia.jsonl` (JSON w linii, zapis można wyłączyć);
- błędy programu: `%LOCALAPPDATA%\LokalneAI\bledy.log`;
- dane OCR: `%LOCALAPPDATA%\LokalneAI\tessdata`; kopie wiedzy z dysku: `%LOCALAPPDATA%\LokalneAI\wiedza_z_dysku\`.
Hasła baz, FTP i SMB: Menedżer poświadczeń Windows (wpisy `Amadeusz:…`).

# Własne umiejętności, notatki i źródła wiedzy: foldery użytkownika

- własne umiejętności: `%LOCALAPPDATA%\LokalneAI\umiejetnosci\<nazwa>\`; własne notatki: `%LOCALAPPDATA%\LokalneAI\wiedza\<umiejętność>\` (pobrana wiedza w `zrodla`); zmienione źródła: `%APPDATA%\LokalneAI\zrodla\<umiejętność>.json`.
Folder programu jest tylko do odczytu: w czasie pracy Amadeusz niczego w nim nie zapisuje.

# ustawienia.json: pola (ollamaUrl, model, contextLength, computeOn, shareOnLan…)

Nazwy pól camelCase. Najczęściej potrzebne: `ollamaUrl` (adres Ollamy, domyślnie http://127.0.0.1:11434); `model` (`domyslny` = model „domyślny”), `modelProvider` (pusty = Ollama, albo anthropic/openai/google); `contextLength` (kontekst Czatu); `codeContextLength` (kontekst zakładki Code, 0 = jak w Czacie, ale co najmniej 16384); `codeSkillSearch` (szukanie brakujących umiejętności, domyślnie false); `favoriteModels`, `cloudModels`; `harnessProfiles` (zaznaczone umiejętności), `workProfiles` (profile); `showTokens`, `showSteps`, `internetAccess`; `computeOn` (komputer główny Gdzie liczyć), `shareOnLan` (udostępnianie).

# ustawienia.json: pola Gdzie liczyć i Udostępniania (computeOn, agentMachines, preferredModel)

- `computeOn`, `computeOnName` — komputer główny z listy Gdzie liczyć (adres bramy, nazwa); null = ten komputer;
- `agentMachines` — inne komputery z listy: `address`, `name`, `enabled` (pole „licz”: zapasowy i dla podagentów);
- `agentsUseThisComputer` — „Ten komputer” zaznaczony na liście;
- `shareOnLan`, `gatewayPort` — udostępnianie i port bramy;
- `maxContextForOthers` — „Kontekst tego komputera” (limit dla innych, kontekst modelu „domyślny”);
- `gatewaySlots` — „Gniazda”: 0 = auto, 1–4;
- `preferredModel` — „Model domyślny” (null = z listy umiejętności pytającego);
- `allowedModels` — modele, które wolno liczyć innym komputerom (pusta = wszystkie);
- `defaultModelMigrated` — jednorazowe przełączenie na „domyślny” (2026-11-26) już zrobione.

# Zmiana ustawienia.json ręcznie lub skryptem — tylko przy wyłączonym programie

Okno zapisuje cały plik przy każdej zmianie w Ustawieniach i nadpisze ręczną poprawkę. Kolejność: zasobnik → prawy przycisk → **Zakończ Amadeusza**, zmiana pliku (UTF-8, poprawny JSON), uruchomienie skrótu „Amadeusz”. Uszkodzony plik program pomija (startuje z ustawieniami domyślnymi) i przy pierwszej zmianie w oknie go nadpisuje — przed edycją zrób kopię. Bezpieczniej zmieniać ustawienia w oknie.
