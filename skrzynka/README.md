# Skrzynka pytań

Warsztat pracy z Claude nad Amadeuszem (ustalony 2026-11-26):

- **Centrala** to jedna rozmowa Claude (nazwa sesji: `amadeusz`). Pisze program, rozdaje zadania podagentom i nie czeka
  na odpowiedzi — pracuje dalej według założenia zapisanego w pytaniu.
- **Pytania do użytkownika** centrala zapisuje tutaj, po jednym pliku w `pytania\`.
- **Agent pytań** to druga rozmowa Claude otwarta w tym samym repozytorium. Uruchamia się ją poleceniem `/pytania`.
  Czyta otwarte pytania, zadaje je użytkownikowi, dopytuje albo pyta prościej, gdy coś jest niejasne, i wpisuje
  odpowiedź do tego samego pliku. Niczego poza skrzynką nie zmienia.
- Centrala czyta odpowiedzi na początku każdego etapu, wdraża je i oznacza pytanie jako wdrożone.

## Plik pytania

Nazwa: `pytania\NNN-krotki-temat.md`. Numer rośnie, plików się nie kasuje.

```markdown
---
id: 007
temat: krótko, o co chodzi
status: otwarte
etap: nazwa etapu pracy
data: 2026-11-26
---

## Pytanie
Jedno pytanie, zrozumiałe bez czytania kodu i bez tej rozmowy.

## Dlaczego pytam
Co od odpowiedzi zależy. Fakty i pomiary, jeśli są.

## Propozycje
1. Pierwsza jest zalecana, z jednym zdaniem dlaczego.
2. Druga.

## Co robię do czasu odpowiedzi
Założenie, według którego centrala pracuje dalej.

## Odpowiedź
(wpisuje agent pytań)
```

## Stany

| `status` | Kto ustawia | Znaczenie |
|---|---|---|
| `otwarte` | centrala | czeka na użytkownika |
| `odpowiedziane` | agent pytań | jest odpowiedź, centrala jeszcze jej nie wdrożyła |
| `wdrozone` | centrala | zrobione; pod odpowiedzią jest linia „Wdrożone: …” |

## Jak agent wpisuje odpowiedź

W sekcji `## Odpowiedź`:

- `Słowa użytkownika:` — dosłownie, w cudzysłowie.
- `Rozumiem to tak:` — własne streszczenie agenta, jednym zdaniem. To interpretacja, nie decyzja użytkownika.
- `Do dopytania:` — tylko gdy coś zostało niejasne mimo dopytania.

Haseł, adresów serwerów i nazwisk z godzinami pracy nie wpisuje się do skrzynki (zasada 12 z `AGENTS.md`).
