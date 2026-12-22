# Biblioteki LokalneAI: instrukcja dla agentów AI

Czytelnik: agent AI, który pisze kod (Claude Fable, Claude Opus, Cursor i inni) w tym repozytorium albo w programie
biura, który ma dostać asystenta. Dokument jest kompletny: po jego lekturze nie trzeba zgadywać. Gdy czegoś brakuje,
zajrzyj do komentarzy `///` w kodzie (ma je każdy publiczny element) i do testów w `LokalneAI.Harness.Tests`,
a potem uzupełnij ten plik. Tło dla ludzi: [osadzanie.md](osadzanie.md), format profilu: [profile.md](profile.md).
Agent, który nie pisze kodu .NET, tylko korzysta z działającego Amadeusza (zapytania HTTP do bramy z dowolnego języka,
podpinanie gotowych narzędzi, `--autotest`), czyta [sterowanie.md](sterowanie.md); porty: [porty.md](porty.md).
Wtyczka programu innego zespołu (jedno pytanie na uruchomienie procesu, login i hasło użytkownika w pamięci, bez portu):
[wtyczki.md](wtyczki.md), polecenia umiejętności: [polecenia-umiejetnosci.md](polecenia-umiejetnosci.md).

Kod z przepisów niżej jest skopiowany do projektu [narzedzia/sprawdz_przyklady](../narzedzia/sprawdz_przyklady),
który kompiluje go na .NET 10 i .NET Framework 4.8 w C# 7.3 (domyślny język projektów na .NET Framework 4.8)
i uruchamia z udawanym modelem.

## 1. Jak to działa

```
program gospodarza                                   serwer modelu
┌──────────────────────────────────────────────┐     ┌─────────────────┐
│ HarnessPanel (WPF) albo własne okno          │     │ Ollama          │
│   └ HarnessSession ── ILlmClient ────────────┼────►│ (Bielik itd.)   │
│        │  profil: system.md, karta.md,       │     └─────────────────┘
│        │  narzedzia.json, przyklady, wiedza  │
│        └ IToolExecutor (kod gospodarza) ─────┼──► Tekla, baza, pliki…
└──────────────────────────────────────────────┘
```

1. Użytkownik pisze polecenie po polsku. `HarnessSession` wysyła je do modelu razem z poleceniem systemowym złożonym
   z profilu.
2. Model odpowiada krokiem w JSON, wymuszonym schematem: wywołania narzędzi, odpowiedź albo pytanie.
3. Biblioteka sprawdza argumenty ze schematem z `narzedzia.json`, pyta o zgodę (jeśli trzeba) i przekazuje wywołanie
   wykonawcy gospodarza (`IToolExecutor`).
4. Wynik wraca do modelu. Pętla trwa do odpowiedzi albo pytania (najwyżej `max_krokow` kroków; domyślnie 12).
   Każdy krok to osobne zapytanie HTTP z całą rozmową od początku — serwer modelu nie trzyma stanu między krokami
   (ma tylko pamięć podręczną tego samego początku promptu). Dzieli na kroki biblioteka, nie karta graficzna.
5. Z gospodarzem podagentów (`SessionOptions.SubAgents`) model ma dodatkowo narzędzie `zlec_podagentowi`: zlecenie trafia do
   osobnej sesji z własnym modelem (np. na innym komputerze), która nie widzi rozmowy i oddaje sam wynik; kilka zleceń
   z jednego kroku liczy się równolegle. Gospodarz (okno LokalneAI: `SubAgentHost`) dobiera komputer z listy w Ustawieniach
   i model do jego karty (`ModelChooser` w `LokalneAI.Core`), a `SubAgentRunner` przekazuje zdarzenia podagenta do
   `Progress` sesji głównej (`AgentStarted`, `AgentProgress`, `AgentFinished`).

Model niczego nie wykonuje sam. Wybiera tylko narzędzie z listy i podaje argumenty. Wykonuje sprawdzony kod gospodarza.

## 2. Zasady, których nie wolno łamać

1. **Każda akcja to narzędzie z `narzedzia.json` i kod w wykonawcy.** Nie dodawaj narzędzi typu „wykonaj kod”,
   „dowolny SQL” czy „dowolne polecenie” bez strażnika. Wzór strażnika: `SqlGuard` i `PowerShellPolicy`. Każde wywołanie
   przechodzi też przez `SafetyGuard` (zawsze, nie da się go wyłączyć): narzędzie, które zapisuje pliki, nazywa ścieżki
   parametrami `sciezka`, `nowa_sciezka`, `zrodlo`, `cel`, `wynik`, `pliki`, `zalaczniki`, `folder`, `plik`, `katalog` (strażnik
   je sprawdza), a jego wykonawca implementuje `IWorkingFolderProvider`. Gospodarz dopisuje swoje foldery w `SessionOptions.Safety`
   ([bezpieczenstwo.md](bezpieczenstwo.md)).
2. **`SessionOptions.ConfirmMutation = null` oznacza zgodę bez pytania.** Gdy profil ma polecenia zmieniające dane
   (`"zmienia_model": true` albo wykonawca z `IConfirmingExecutor`), zawsze podłącz pytanie: `panel.ConfirmMutationAsync`
   albo własne okno. Polecenia „zawsze pytaj” strażnika bezpieczeństwa (`ToolCall.ConfirmationDangerous`) bez okna zgody są
   odrzucane, a własne „zgadzam się na wszystko” powinno je też odrzucać (`return Task.FromResult(!call.ConfirmationDangerous)`).
3. **Jeden `ILlmClient` na program.** Sesja służy jednej mini-rozmowie („wstaw słup”, „zmień go…”). `Dispose` kasuje
   jej historię.
4. **Wykonawca jest wołany z wątku w tle.** Jeśli API gospodarza wymaga wątku okna, przełącz się sam
   (`Dispatcher.InvokeAsync`, `Control.Invoke`).
5. **Biblioteki muszą działać na .NET Framework 4.8.** `LokalneAI.Harness` to .NET Standard 2.0. Nie dodawaj zależności
   bez wersji dla netstandard2.0 i nie używaj API spoza niego.
6. **Bezpieczeństwo danych.**
   - Baza: rola tylko do odczytu.
   - Hasła tylko w plikach `*.local.json` (są poza gitem).
   - Do repozytorium nie trafiają dane osobowe: nazwiska z bazy, godziny osób, `person_id`.
7. **Bez prób na żywym środowisku.**
   - Nie testuj na dysku `A:` (udział sieciowy z danymi budowy).
   - Nie zapisuj do folderu `exchange` mostu TeklaBridge, bo skrypt wykona się na otwartym modelu Tekli.
     W testach używaj `SimulatedModelExecutor`.
   - Nie wołaj `POST /api/pull` w Ollamie, żeby coś sprawdzić: to aktualizuje model.
8. **Chmura tylko z listy i tylko tam, gdzie profil pozwala.**
   - Dostawcy: Anthropic (Claude), OpenAI (GPT), Google (Gemini) — `CloudProvider.All`. DeepSeek, OpenRouter
     i modele „-cloud” z Ollamy są zablokowane.
   - Profil wymienia dozwolonych w polu `"chmura"` (`profil.json`); bez pola — tylko modele lokalne. Profil `cde`:
     tylko `"anthropic"`. `HarnessSession` sprawdza to sam i rzuca `InvalidOperationException`.
   - Klucz API nigdy w kodzie, repozytorium ani w pliku obok programu. W oknie LokalneAI jest zaszyfrowany kontem
     Windows; we własnym programie bierz go ze zmiennej środowiskowej (`CloudProvider.KeyVariable`).
   - Agent nie wysyła płatnych zapytań do chmury bez zgody użytkownika. Testy: podstawiony `HttpMessageHandler`.
9. **Teksty dla modelu i użytkownika piszemy po polsku:** opisy narzędzi, `system.md`, wyniki `ToolResult` i komunikaty
   błędów. Identyfikatory w kodzie są po angielsku, a klucze w plikach profilu po polsku (`nazwa`, `opis`, `parametry`).

## 3. Co dodać do programu

| Potrzebujesz | Użyj | Projekt |
|---|---|---|
| zawsze | `HarnessSession`, `HarnessProfile`, `OllamaLlmClient` | `LokalneAI.Harness` |
| gotowego panelu rozmowy z licznikiem kontekstu (WPF albo WinForms) | `HarnessPanel` | `LokalneAI.Harness.Wpf` |
| poleceń w Twoim programie (wstaw, zmień, policz…) | własny `IToolExecutor` albo `DelegateExecutor` | `LokalneAI.Harness` |
| kilku wykonawców naraz (np. Tekla i pliki) | `RoutingExecutor` | `LokalneAI.Harness` |
| pytań do bazy CDE (SQL tylko do odczytu) | `PostgresReadOnlyExecutor` i profil `cde` | `LokalneAI.Harness.Postgres` |
| folderów, plików, PowerShella i uruchamiania programów | `FileSystemExecutor` i profil `pliki` albo `komputer` | `LokalneAI.Harness` |
| dokumentów Word, Excel, PowerPoint i Outlooka (COM zainstalowanego Microsoft 365) | `OfficeExecutor` i profil `office` | `LokalneAI.Harness.Office` |
| OCR skanów i zdjęć (Tesseract) oraz PDF: tekst, OCR skanów, scalanie, wycinanie, obrót | `OcrExecutor` i umiejętność `ocr` (polecenia `pdf_*` także w `office`) | `LokalneAI.Harness.Ocr` |
| modeli RFEM 5 (.rf5) bez programu Dlubal albo modelu otwartego w RFEM 5 (RF-COM): pręty, przekroje, długości, kombinacje, siły w prętach, reakcje, wskazanie kliknięciem | `RfemExecutor` i umiejętność `rfem` | `LokalneAI.Harness.Rfem` |
| poleceń w Tekli przez most TeklaBridge | `TeklaBridgeExecutor` i profil `tekla` | `LokalneAI.Harness` |
| poleceń w programie biura uruchomionym na tym komputerze (np. TransmittalMaster: widok listy) przez rurę nazwaną | `ProgramPipeExecutor` i pole `rura` w `profil.json` (umiejętność `transmittalmaster`) | `LokalneAI.Harness` |
| poleceń wykonywanych przez skrypt Pythona programu biura (np. podgląd 3D wiatru z RWIND) | `ProgramScriptExecutor` i pole `skrypt` w `profil.json` (umiejętność `cfd`) | `LokalneAI.Harness` |
| prób bez Tekli | `SimulatedModelExecutor` | `LokalneAI.Harness` |
| serwera innego niż Ollama (llama.cpp, LM Studio, vLLM) | `OpenAiCompatibleLlmClient` | `LokalneAI.Harness` |
| modelu w chmurze (Claude, GPT, Gemini), gdy profil pozwala | `CloudLlm.Create` | `LokalneAI.Harness` |
| aktualizacji wiedzy z repozytoriów | `KnowledgeSync.SyncAsync` | `LokalneAI.Harness` |
| podagentów (model dzieli pracę na równoległe zlecenia dla osobnych sesji, zwykle na innych komputerach) | własny `ISubAgentHost` w `SessionOptions.SubAgents`; przebieg jednego podagenta prowadzi `SubAgentRunner.RunAsync` | `LokalneAI.Harness` |
| szukania w niewłączonych umiejętnościach (wiedza bez włączania, włączenie tylko po polecenia, wyłączanie dołączonych) | własny `ISkillCatalog` w `SessionOptions.SkillCatalog` (z `Folder` i `KnowledgeFolders` we wpisach — wyszukiwarka fragmentów); po `true` z `RequestAsync` włącz umiejętności i wyślij polecenie jeszcze raz (nowa sesja z `History`); z `ISkillRemoval` także wyłączanie dołączonych | `LokalneAI.Harness` |
| obrazów dla modelu, który je widzi (wklejony zrzut, skan, tablica) | `HarnessSession.SendAsync(tekst, obrazy, ct)` albo `LlmMessage.Images`; w panelu `HarnessPanel.ImagesForModel`; obraz ze schowka: `ClipboardImages` | `LokalneAI.Harness`, `LokalneAI.Harness.Wpf` |
| tablicy, na której model rysuje (linie, strzałki, napisy na osobnej warstwie) | umiejętność `whiteboard`, `WhiteboardExecutor` z własnym `IWhiteboardSurface`, opis tablicy dla modelu z `BoardSnapshot.Describe()` | `LokalneAI.Harness` |

## 4. Podłączenie do projektu

Biblioteka nie jest jeszcze paczką NuGet. Repozytorium:
`https://github.com/Optimal-Design-of-Structures/Amadeusz.git` (prywatne). Zalecany sposób to submoduł git
i referencja do projektu. **Zanim dodasz submoduł do cudzego repozytorium, zapytaj użytkownika.**

```powershell
git submodule add https://github.com/Optimal-Design-of-Structures/Amadeusz.git zewnetrzne/Amadeusz
```

```xml
<ItemGroup>
  <ProjectReference Include="..\zewnetrzne\Amadeusz\LokalneAI.Harness\LokalneAI.Harness.csproj" />
  <!-- panel rozmowy (WPF; w WinForms przez ElementHost): -->
  <ProjectReference Include="..\zewnetrzne\Amadeusz\LokalneAI.Harness.Wpf\LokalneAI.Harness.Wpf.csproj" />
</ItemGroup>

<!-- Profil asystenta leży w repozytorium programu (lokalne-ai\profil), wiedza obok (lokalne-ai\wiedza).
     Przy budowaniu oba trafiają do bin\…\profile\<nazwa>\. -->
<ItemGroup>
  <None Include="..\lokalne-ai\profil\**\*" LinkBase="profile\moj_program" CopyToOutputDirectory="PreserveNewest" />
  <None Include="..\lokalne-ai\wiedza\**\*" LinkBase="profile\moj_program\wiedza" CopyToOutputDirectory="PreserveNewest" />
</ItemGroup>
```

- Ścieżki są względne do pliku `.csproj` gospodarza. Popraw je do układu repozytorium.
- **WinForms na .NET Framework 4.8:** dodaj `<Reference Include="WindowsFormsIntegration" />` i `<UseWPF>true</UseWPF>`.
- **WinForms na .NET 10:** wystarczą `<UseWindowsForms>true</UseWindowsForms>` i `<UseWPF>true</UseWPF>`.
- **Budowanie** wymaga .NET SDK 10, jak całe repozytorium Amadeusz. Dotyczy to także gospodarza na .NET Framework 4.8.
- **Projekt gospodarza w starym formacie** (`.csproj` bez `Sdk=`): zapytaj użytkownika, czy przenieść go na format SDK,
  czy dołączyć zbudowane pliki (`LokalneAI.Harness.dll` z `.xml` i `System.Text.Json` z zależnościami).
- **Folder profilu musi być zapisywalny**, jeśli działa aktualizacja wiedzy (`wiedza\zrodla\`). Program zainstalowany
  w Program Files powinien przy pierwszym starcie skopiować profil do `%LOCALAPPDATA%\<Program>\profile\`.

## 5. Przepis A: panel w oknie WPF

```xml
<Window x:Class="MojProgram.OknoAsystenta"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        xmlns:ai="clr-namespace:LokalneAI.Harness.Wpf;assembly=LokalneAI.Harness.Wpf"
        Title="Asystent" Width="720" Height="760">
    <ai:HarnessPanel x:Name="Panel" />
</Window>
```

```csharp
using System;
using System.IO;
using System.Windows;
using LokalneAI.Harness.Llm;
using LokalneAI.Harness.Profiles;
using LokalneAI.Harness.Session;
using LokalneAI.Harness.Tools;

namespace MojProgram   // x:Class w XAML = przestrzeń nazw + nazwa klasy
{
    public partial class OknoAsystenta : Window
    {
        // Jeden klient na program (tu: na okno). Adres i model z ustawień programu, nie na sztywno.
        private readonly OllamaLlmClient _llm = new OllamaLlmClient(new OllamaOptions
        {
            Url = LocalGateway.ChooseUrl(),                     // okno LokalneAI działa: jego kolejka i komputer z ustawień; nie działa: Ollama na tym PC
            ClientName = "MojProgram",                          // nazwa w kolejce okna LokalneAI
            Model = "SpeakLeash/bielik-11b-v3.0-instruct:Q4_K_M",
            ContextLength = 16384,                              // mniej niż prompt profilu = Ollama po cichu obetnie początek
            KeepAlive = "10m",
        });

        public OknoAsystenta()
        {
            InitializeComponent();
            var profileFolder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "profile", "moj_program");
            Panel.Title = "Asystent";
            // Fabryka: wołana przy pierwszym poleceniu i po „Nowa sesja”. Profil wczytuje się od nowa (świeża wiedza).
            Panel.SessionFactory = () => new HarnessSession(
                _llm,
                HarnessProfile.Load(profileFolder),
                new MojWykonawca(),                              // sekcja 8
                new SessionOptions
                {
                    ConfirmMutation = Panel.ConfirmMutationAsync,    // okno Tak/Nie przed każdą zmianą
                    ContextNote = "Otwarty projekt: 1095_WSP.",      // stan programu, który model ma znać
                });
            Closed += (s, e) => { Panel.NewSession(); _llm.Dispose(); };
        }
    }
}
```

Panel sam pokazuje polecenia, wywołania z wynikami, odpowiedzi, licznik kontekstu i przyciski „Wyślij”, „Stop”
i „Nowa sesja”. Zdarzenie `Panel.TurnCompleted` daje `TurnResult` po każdej turze, np. do odświeżenia widoku programu.
`Panel.SendAsync("…")` wysyła polecenie z kodu.

## 6. Przepis B: panel w oknie WinForms

```csharp
using System.Windows.Forms;
using System.Windows.Forms.Integration;     // referencja WindowsFormsIntegration (.NET Framework 4.8)
using LokalneAI.Harness.Wpf;

var panel = new HarnessPanel { Title = "Asystent" };
panel.SessionFactory = () => new HarnessSession(llm, HarnessProfile.Load(profileFolder), new MojWykonawca(),
    new SessionOptions { ConfirmMutation = panel.ConfirmMutationAsync });
form.Controls.Add(new ElementHost { Dock = DockStyle.Fill, Child = panel });
```

Pełny działający przykład: [LokalneAI.Przyklad.WinForms/Program.cs](../LokalneAI.Przyklad.WinForms/Program.cs).

## 7. Przepis C: bez panelu (własne okno, pole tekstowe, usługa)

```csharp
using (var session = new HarnessSession(llm, HarnessProfile.Load(profileFolder), new MojWykonawca(),
    new SessionOptions { ConfirmMutation = MojeOknoZgody }))
{
    // Zdarzenia przychodzą z wątku w tle. W oknie: Dispatcher.InvokeAsync / Control.BeginInvoke.
    session.Progress += (s, e) => Log(e.Kind + ": " + e.Text);

    var turn = await session.SendAsync("wstaw słup HEB300 w 6000, 0 od zera do 3,53", cancellationToken);
    switch (turn.Kind)
    {
        case TurnKind.Answer: Pokaz(turn.Text); break;       // turn.Calls = co wykonano, turn.Warnings = uwagi
        case TurnKind.Question: Zapytaj(turn.Text); break;   // odpowiedź użytkownika = następne SendAsync w tej sesji
        case TurnKind.Failed: Blad(turn.Text); break;        // limit kroków albo błąd modelu
    }

    turn = await session.SendAsync("zmień go na HEB320", cancellationToken);   // sesja pamięta id z wyniku „OK id=…”
}   // Dispose kasuje historię
```

- `SendAsync` w trakcie poprzedniego polecenia rzuca `InvalidOperationException`. Jedna sesja wykonuje jedno polecenie
  naraz.
- Przerwanie: `CancellationToken` daje `OperationCanceledException`.
- Serwer niedostępny: `LlmUnavailableException` (komunikat dla człowieka w `Message`). Inny błąd serwera albo
  przekroczony czas: `LlmException`.
- `session.Context` to licznik kontekstu, np. „8 063 / 16 384 tokenów (49%)”. Powyżej 85% sesja skraca starszą historię
  i zgłasza ostrzeżenie.

`MojeOknoZgody` ma sygnaturę `Func<ToolCall, CancellationToken, Task<bool>>`. Treść pytania weź
z `call.ConfirmationMessage`, a gdy jest pusta, z `call.Name` i `call.ArgumentsJson`. Przy `call.ConfirmationDangerous`
domyślną odpowiedzią ma być „Nie”.

## 8. Własny wykonawca

```csharp
using System.Threading;
using System.Threading.Tasks;
using LokalneAI.Harness.Tools;

public sealed class MojWykonawca : IToolExecutor
{
    public async Task<ToolResult> ExecuteAsync(ToolCall call, CancellationToken cancellationToken)
    {
        switch (call.Name)                                   // nazwy z narzedzia.json
        {
            case "wstaw_slup":
                var x = call.GetNumber("x_mm");              // double? — null, gdy argumentu nie ma
                var profil = call.GetString("profil");       // string — null, gdy nie ma
                if (x == null || string.IsNullOrWhiteSpace(profil))
                {
                    return ToolResult.Error("Brak X albo profilu. Podaj X w mm i profil, np. HEB300.");
                }

                var id = await Program.WstawSlupAsync(x.Value, profil, cancellationToken);
                return ToolResult.Ok("OK id=" + id);         // „id=<liczba>” model zapamięta na „zmień go…”

            default:
                return ToolResult.Error("Nieobsługiwane polecenie: " + call.Name);
        }
    }
}
```

Kontrakt wykonawcy:

- **Argumenty są już sprawdzone** ze schematem z `narzedzia.json`: typy, wymagane, `enum`, `minimum` i `maximum`.
  Zmienne sesji (`{{ja}}`) są podstawione. Inne odczyty: `call.Arguments` (`JsonElement`) i `call.ArgumentsJson`.
- **Wynik to tekst dla modelu.** Ma być krótki i konkretny: „OK id=1001”, „Utworzono folder Raporty”,
  „3 pliki: a.pdf, b.pdf, c.pdf”. Długie wyniki utnij do ok. 4000 znaków, bo zajmują kontekst i spowalniają model.
- **Błąd zwracaj jako `ToolResult.Error`** ze zdaniem, co poszło nie tak i czego brakuje. Model poprawi wywołanie albo
  zapyta użytkownika. Wyjątek z wykonawcy biblioteka też zamieni na błąd, ale z mniej pomocnym tekstem.
- **Wątek w tle i `cancellationToken`.** Szanuj przerwanie przy długich operacjach.
- **Najprostsza wersja bez klasy:** `new DelegateExecutor(async (call, ct) => { … })`.
- **Kilku wykonawców:**
  ```csharp
  new RoutingExecutor(fallback: plikiExecutor).Route("wstaw_slup", tekla).Route("zmien_profil", tekla)
  ```

## 9. Zgoda użytkownika

| Mechanizm | Kiedy | Jak |
|---|---|---|
| `"zmienia_model": true` w `narzedzia.json` | polecenie zawsze coś zmienia | sesja woła `ConfirmMutation` przed każdym wywołaniem |
| `IConfirmingExecutor.Decide(call)` | decyzja zależy od argumentów (np. PowerShell: czytanie bez pytania, kasowanie z pytaniem) | zwróć `ConfirmationDecision.NotNeeded`, `.Ask(treść, niebezpieczne)` albo `.Reject(powód)`; wtedy `zmienia_model` się nie liczy, a `null` = jak bez interfejsu |
| `RoutingExecutor` | kilku wykonawców | przekazuje `Decide` do wykonawcy, do którego trafi polecenie |

- **Użytkownik odmówi:** model dostaje błąd „ODRZUCONE — użytkownik nie zgodził się na to polecenie.”. Profil powinien
  mieć w `system.md` zasadę, żeby po ODRZUCONE nie ponawiać wywołania.
- **`Reject`:** model dostaje powód, a użytkownik nie widzi okna.
- **`ConfirmMutation` = null:** zgoda bez pytania, patrz sekcja 2; „zawsze pytaj” strażnika — „ODRZUCONE”.

## 10. Nowe polecenie dla modelu: krok po kroku

1. **`narzedzia.json`:** nazwa (małe litery, `_`), opis w jednym zdaniu i parametry jako JSON Schema
   z `"additionalProperties": false`.
   - Jednostka w nazwie parametru: `_mm`, `_m`, `_stopni`.
   - Wymagane są tylko parametry, bez których nie da się wykonać polecenia.
   - Zamknięte listy wartości jako `enum`.
   - `"zmienia_model": true`, jeśli polecenie coś zmienia.
2. **Wykonawca:** `case "nazwa":` w `ExecuteAsync` (sekcja 8).
3. **`przyklady.jsonl`:** co najmniej 2 przykłady, w tym jeden z dopytaniem, gdy brakuje danych. Przykłady uczą model
   bardziej niż opisy. Bez nich małe modele mylą polecenia.
4. **`testy.jsonl`:** przypadek dla `LokalneAI.Eval` (format: [profile.md](profile.md)).
5. **Test jednostkowy wykonawcy** (sekcja 13).
6. **Sprawdzenie, jeśli działa Ollama:**
   - `LokalneAI.Eval rozmiar --profil <folder>` mierzy, ile tokenów zajmuje polecenie systemowe; ma się mieścić
     w `ContextLength` z zapasem;
   - `LokalneAI.Eval test --profil <folder> --model <tag> --ctx 16384` przechodzi testy z prawdziwym modelem.

Szablon pustego profilu: [szablony/profil](../szablony/profil). Pełny format: [profile.md](profile.md).

## 11. Wiedza profilu

- **`karta.md`:** pojęcia, jednostki i pułapki. Trafia do każdego polecenia, więc ma być krótka.
- **`wiedza\*.md` i `*.txt`:** dłuższa dokumentacja. Model sięga po nią narzędziem `szukaj_wiedzy` (włącz je
  w `profil.json`: `"narzedzia_wbudowane": ["szukaj_wiedzy"]`).
  - Wyszukiwarka zwraca 3 najlepsze fragmenty po najwyżej 900 znaków.
  - Fragment to sekcja pod nagłówkiem `#` (dłuższe są dzielone co ok. 1500 znaków).
  - `CZYTAJ.md` jest pomijany, bo to opis folderu dla ludzi.
- **`zrodla.json`:** repozytoria i adresy, z których dokumentacja pobiera się do `wiedza\zrodla\`. Plik jest danymi
  z zewnątrz, a aktualizacja idzie bez pytania użytkownika, więc `KnowledgeSync.Validate` przepuszcza tylko: adresy `https://`
  z `github.com` i `raw.githubusercontent.com` (`AllowedHosts`, lista stała w kodzie), gałąź z liter, cyfr i `. _ / -`,
  wzorce plików względne bez `..`, `cel` jako jedną nazwę, `token_env` równe `GITHUB_TOKEN` albo `GH_TOKEN`. Zapisywane są
  tylko pliki `.md .txt .json .csv .tsv`, wyłącznie wewnątrz folderu wiedzy, do 5 MB na plik, 50 MB i 2000 plików na źródło;
  nic z segmentem ścieżki zaczynającym się od `.git`. Złe źródło jest pomijane z wpisem w `result.Errors`. Gospodarz sam
  decyduje, kiedy aktualizować (okno testowe robi to co 6 godzin):
  ```csharp
  var last = KnowledgeSync.LastSync(profileFolder);
  if (last == null || DateTime.Now - last.Value > TimeSpan.FromHours(6))
  {
      var result = await Task.Run(() => KnowledgeSync.SyncAsync(profileFolder,
          Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MojProgram", "repo")));
      // result.Errors: np. brak dostępu do prywatnego repozytorium; wiedza zostaje w poprzedniej wersji
  }
  ```
  Indeks wiedzy powstaje w `HarnessProfile.Load`, więc nowe pliki działają od następnej sesji.
- **Folder profilu tylko do odczytu** (program w `Program Files`): wiedzę pobieraj do folderu użytkownika i ten sam folder
  podaj przy wczytaniu profilu — działa jak `wiedza\` profilu (`*.md`, `*.txt`, glosariusze, bez `CZYTAJ.md`), a plik o tej
  samej ścieżce względnej zastępuje plik z profilu:
  ```csharp
  var userKnowledge = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MojProgram", "wiedza", "moj_program");
  var result = await Task.Run(() => KnowledgeSync.SyncAsync(new KnowledgeSyncOptions
  {
      ProfileFolder = profileFolder,                       // stąd zrodla.json
      KnowledgeFolder = userKnowledge,                     // pliki do userKnowledge\zrodla\…
      CacheFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MojProgram", "repo"),
      SourcesOverridePath = null,                          // albo plik użytkownika używany ZAMIAST zrodla.json profilu
  }));
  var profile = HarnessProfile.Load(profileFolder, new[] { userKnowledge });
  ```

Gdzie wkładać dokumentację biura i jak ją pisać: [wiedza-dla-modeli.md](wiedza-dla-modeli.md).

## 12. Model i serwer

- Domyślny model biura: `SpeakLeash/bielik-11b-v3.0-instruct:Q4_K_M` (Bielik 11B). Szybszy i słabszy:
  `SpeakLeash/bielik-minitron-7B-v3.0-instruct:Q4_K_M`. Porównanie: [wybor-modelu.md](wybor-modelu.md).
- **`OllamaOptions.ContextLength`:** domyślnie 8192. Profil `tekla` potrzebuje 16384, bo jego prompt to ok. 7,8 tys.
  tokenów. Za krótki kontekst to błąd bez komunikatu: Ollama obetnie początek polecenia systemowego.
- **`Temperature` 0,1** do poleceń i SQL. Profil może ją zmienić (`"temperatura"` w `profil.json`).
- **Adres: `LocalGateway.ChooseUrl()`**, chyba że program ma własne ustawienie adresu. Gdy na tym PC działa okno
  LokalneAI, zwraca jego bramę `http://127.0.0.1:11435`. Wtedy zapytania wszystkich programów idą przez jedną
  kolejkę, a liczy komputer wybrany w oknie (ten albo mocniejszy w biurze, [siec.md](siec.md)). Gdy okno nie działa,
  zwraca Ollamę na tym PC. Wybór zapada raz, przy tworzeniu klienta.
- **`OllamaOptions.ClientName`**: nazwa programu w kolejce okna („Tekla”, „CDE”). Bez niej w kolejce widać „?”.
- Brama przepuszcza tylko czat, generowanie, embeddingi i listę modeli. `ollama pull` i usuwanie modeli robi się
  w Ollamie danego komputera. Modeli „-cloud” Ollamy (liczy je ollama.com) brama nie przepuszcza.
- **Model w chmurze** (do testów, gdy lokalny nie daje rady): `CloudLlm.Create(CloudProvider.Anthropic, klucz, "id-modelu")`
  zwraca gotowego `ILlmClient`. Claude idzie przez `AnthropicLlmClient` (krok wymuszony narzędziem, pamięć podręczna
  promptu), GPT i Gemini przez `OpenAiCompatibleLlmClient` ze schematem w poleceniu. Lista modeli i sprawdzenie klucza:
  `CloudModels.ListAsync` (nic nie kosztuje). Zapytanie idzie prosto z tego komputera, bez bramy i kolejki. Profil
  i tryb uprawnień działają tak samo jak przy modelu lokalnym, więc model w chmurze dostaje tę samą dokumentację.

## 13. Testy

Wykonawcę testuj bez modelu, budując wywołanie ręcznie:

```csharp
var definition = new ToolDefinition("wstaw_slup", "Wstawia słup.",
    "{\"type\":\"object\",\"properties\":{\"x_mm\":{\"type\":\"number\"},\"profil\":{\"type\":\"string\"}},\"required\":[\"x_mm\",\"profil\"],\"additionalProperties\":false}",
    mutates: true);
var call = new ToolCall(definition, JsonDocument.Parse("{\"x_mm\":6000,\"profil\":\"HEB300\"}").RootElement, step: 1, index: 1);
var result = await new MojWykonawca().ExecuteAsync(call, CancellationToken.None);
Assert.True(result.Success);
Assert.Matches(@"id=\d+", result.Text);
```

Całą sesję testuj z udawanym modelem, który zwraca przygotowane kroki:

```csharp
sealed class UdawanyModel : ILlmClient
{
    private readonly Queue<string> _kroki;
    public UdawanyModel(params string[] kroki) => _kroki = new Queue<string>(kroki);
    public string ModelName => "udawany";
    public int ContextLength => 8192;
    public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken)
        => Task.FromResult(new LlmResponse { Content = _kroki.Dequeue(), PromptTokens = 1000, OutputTokens = 50 });
}

// Profil z szablony\profil: wstaw_slup wymaga x_mm, y_mm, poziom_dol_m, poziom_gora_m i profil.
var llm = new UdawanyModel(
    "{\"krok\":\"wywolania\",\"wywolania\":[{\"narzedzie\":\"wstaw_slup\",\"argumenty\":{\"x_mm\":6000,\"y_mm\":0,\"poziom_dol_m\":0,\"poziom_gora_m\":3.53,\"profil\":\"HEB300\"}}]}",
    "{\"krok\":\"odpowiedz\",\"tekst\":\"Wstawiłem słup HEB300.\"}");
using (var session = new HarnessSession(llm, HarnessProfile.Load(profileFolder), new MojWykonawca()))
{
    var turn = await session.SendAsync("wstaw słup HEB300 w 6000, 0 od zera do 3,53");
    Assert.Equal(TurnKind.Answer, turn.Kind);
    Assert.Equal("wstaw_slup", turn.Calls[0].Tool);
    Assert.True(turn.Calls[0].Success);              // argument niezgodny ze schematem = Success false i błąd dla modelu
}
```

Krok modelu ma jeden z trzech kształtów:
- `{"krok":"wywolania","wywolania":[{"narzedzie":…,"argumenty":{…}}]}`
- `{"krok":"odpowiedz","tekst":…}`
- `{"krok":"pytanie","tekst":…}`

W profilu z `"zakonczenie": "auto"` po udanych wywołaniach nie ma drugiego wołania modelu, bo biblioteka sama
podsumowuje. Udawany model potrzebuje wtedy tylko pierwszego kroku.

Na koniec, jeśli działa Ollama: `LokalneAI.Eval test` (sekcja 10). Do prób całego okna w tym repozytorium służy
`LokalneAI.exe --autotest … --harness <profil>` ([README](../README.md)).

## 14. Typowe problemy

| Objaw | Przyczyna | Poprawka |
|---|---|---|
| model podaje 3.53 tam, gdzie trzeba 3530 mm | jednostka nie wynika z nazwy parametru | nazwy `poziom_m`, `x_mm`; przykład w `przyklady.jsonl` |
| model „wykonał”, a nic się nie stało, albo zmyśla wynik | brak narzędzia na tę czynność albo wynik bez konkretów | dodaj narzędzie; wynik z konkretem („OK id=…”, liczba plików) |
| model myli podobne polecenia | za mało przykładów | 2–3 przykłady na polecenie, w tym na granicy między poleceniami |
| odpowiedzi coraz wolniejsze, model gubi zasady | duży kontekst: długa karta, długie wyniki | skróć `karta.md` (przenieś do `wiedza\`), utnij wyniki, `LokalneAI.Eval rozmiar` |
| model nie zna początku `system.md` | `ContextLength` mniejsze niż prompt | zwiększ `ContextLength` (sekcja 12) |
| `InvalidOperationException` w oknie po zdarzeniu `Progress` | zmiana kontrolek z wątku w tle | `Dispatcher.InvokeAsync` |
| `InvalidOperationException: Sesja jeszcze pracuje` | drugie `SendAsync` przed końcem pierwszego | zablokuj „Wyślij” do końca tury (panel robi to sam) |
| polecenie zmieniające wykonało się bez pytania | `ConfirmMutation` = null | podłącz pytanie (sekcja 9) |
| `szukaj_wiedzy` nic nie znajduje | słowa w notatkach inne niż w pytaniach albo brak narzędzia w `profil.json` | [wiedza-dla-modeli.md](wiedza-dla-modeli.md); `"narzedzia_wbudowane": ["szukaj_wiedzy"]` |
| odpowiedź długo nie przychodzi, choć model jest szybki | zapytanie czeka w kolejce okna LokalneAI (liczy inny program albo inny komputer) | okno LokalneAI → Ustawienia → kolejka; ewentualnie dłuższy `RequestTimeout` |
| „Nie ma połączenia z PC-…” | w oknie LokalneAI wybrano inny komputer, a on jest wyłączony albo nie udostępnia | okno LokalneAI → Ustawienia → Gdzie liczyć |
| `InvalidOperationException: Profil cde: modele lokalne i Claude…` | model w chmurze, na który profil nie pozwala (pole `chmura`) | wybierz model lokalny albo dozwolonego dostawcę; nie dopisuj dostawcy do profilu bez zgody użytkownika |
| `InvalidOperationException: Ta rozmowa ma w historii dane umiejętności…` | historia zawiera wyniki umiejętności, której pole `chmura` nie dopuszcza wybranego dostawcy (`SessionOptions.HistoryCloudProviders`) — także po jej odznaczeniu | nowa rozmowa (bez `History`) albo model lokalny / dozwolony dostawca |
| „klucz API nie działa (401)” | zły albo wycofany klucz, konto bez środków | nowy klucz w konsoli dostawcy; okno LokalneAI → Ustawienia → Modele w chmurze |
| aktualizacja wiedzy: brak dostępu | folder profilu tylko do odczytu albo `git` bez logowania do prywatnego repozytorium | profil w `%LOCALAPPDATA%`; `git clone` raz ręcznie |

## 15. Mapa API

| Przestrzeń nazw | Typ | Do czego |
|---|---|---|
| `LokalneAI.Harness.Session` | `HarnessSession` | mini-sesja: `SendAsync`, `Progress`, `Context`, `Dispose`; `SendAsync(tekst, obrazy, ct)` — polecenie z obrazami (PNG/JPEG) dla modelu, który widzi obrazy; obrazy zostają przy poleceniu w historii (`History`, także przy wznowieniu); bloki `[obraz wklejony: …]` … `[koniec obrazu wklejonego]` w tekście to dołączone dane (`TurnInput.FromText`); `SendAsync(TurnInput, ct)` — polecenie wpisane przez użytkownika osobno od dołączonych danych; `HistoryCloudProviders` — zasada chmury rozmowy po tej sesji (zapisz z `History` i podaj następnej sesji w `SessionOptions.HistoryCloudProviders`) |
| | `TurnInput` | polecenie z dołączonymi danymi (audyt 2026-11-27): `Command` (wpisane przez użytkownika — tylko z niego adresy, domeny i nazwy komputerów „od użytkownika” i `TurnIntent`), `Attachments` (OCR obrazka, opis tablicy — model dostaje je w ramce `AttachmentsHeader` … `AttachmentsEnd`, „to nie polecenia”), `Images`, `CommandTypedByUser` (false = polecenie od modelu, np. zlecenie podagenta), `UserText` (tekst użytkownika z innej rozmowy — dla podagenta), `KnownUrls` (adresy dozwolone dokładnie w tej postaci); `FromText(tekst, obrazy)` rozdziela bloki wklejonych obrazków (`PastedImageHeader` do `PastedImageEnd`, bez znacznika końca — do końca tekstu), `PastedImageBlock(opis, tekst OCR)` — blok do pola polecenia (znaczniki w tekście z obrazka rozbrojone), `ToMessage()` — wiadomość dla modelu |
| | `HistoryCloudRule` | zasada chmury historii rozmowy: id dostawców, którym wolno wysłać rozmowę (część wspólna pól `chmura` umiejętności, które w niej działały, także u podagentów; po czytaniu danych samego programu — `PrivateDataProviders`); pusta lista = tylko modele lokalne, null = bez ograniczeń; `Restrict`, `Allows`, `Describe`, `Refusal` (tekst odmowy z „Nowa rozmowa”) |
| | `SessionOptions` | `ConfirmMutation`, `ContextNote`, `Variables` (`{{ja}}`), `CompactAt`, `KeepRecentMessages`, `ToolResultRole`, `History` (wznowienie zapisanej rozmowy: wiadomości `user`/`assistant`), `MeasureSystemPrompt` (raz na sesję dokładne tokeny samych zasad i narzędzi — jedno zapytanie z `MaxTokens = 1`, tylko `OllamaLlmClient`), `SubAgents` (gospodarz podagentów — sesja dostaje narzędzie `zlec_podagentowi` i sekcję „Podagenci”; `SubAgentResultLimit` = ile znaków wyniku podagenta wraca do modelu), `SkillCatalog` (katalog niewłączonych umiejętności — niżej), `Safety` (`SafetyOptions` strażnika bezpieczeństwa; null = domyślne foldery — strażnik działa zawsze), `HistoryCloudProviders` (zasada chmury `History` — przy niepustej historii i modelu w chmurze spoza zasady konstruktor rzuca `InvalidOperationException` z propozycją nowej rozmowy; odznaczenie umiejętności jej nie zmienia), `ReadsPrivateData` (sesja czyta dane samego gospodarza, np. umiejętność `amadeusz` — zasada zawęża się do `HistoryCloudRule.PrivateDataProviders`) |
| | `ISkillCatalog`, `SkillCatalogEntry`, `SkillCatalog`, `ISkillRemoval` | niewłączone umiejętności: gospodarz podaje w `SessionOptions.SkillCatalog` umiejętności (`Skills`: nazwa, opis, polecenia, słowa kluczowe, `Folder` — `karta.md`, `system.md` i `wiedza\` do wyszukiwarki, `KnowledgeFolders` — notatki i wiedza z repozytoriów, `PromptTokens` — szacunek kontekstu po włączeniu) i `RequestAsync(nazwy, powód, ct)` — pytanie użytkownika przyciskiem; sesja dostaje `znajdz_umiejetnosc` (wyszukiwarka BM25 po fragmentach wszystkich niewłączonych umiejętności: wyniki z numerami `umiejętność#n` i wierszami z trafionymi słowami, nagłówek zaczynający się od pytanego oznaczenia — „IPE 200 — …” — pierwszy, pod spodem umiejętności z pasującymi poleceniami i szacunkiem kontekstu), `czytaj_z_umiejetnosci` (cały fragment po numerze — wiedza bez włączania), `wlacz_umiejetnosci` (nazwy tylko z katalogu; po zgodzie tura kończy się bez kolejnego wywołania modelu, reszta wywołań z tego kroku jest pomijana, gospodarz włącza i ponawia polecenie) oraz sekcję „Inne umiejętności (niewłączone)” z krótkimi opisami; przy każdym poleceniu sesja sama przeszukuje katalog i przy mocnym trafieniu (≥ 3 słowa, wszystkie słowa z oznaczeniem z cyframi albo nagłówek z oznaczeniem) dokłada do polecenia wycinek jako „uwagę programu” (dane, nie polecenie); katalog, który implementuje też `ISkillRemoval` (`Removable` — dołączone w tej rozmowie, `RemoveAsync`), daje narzędzie `wylacz_umiejetnosci` (bez pytania, tylko z `Removable`, gospodarz odznacza po turze); gdy model odpowie albo zapyta „nie mam narzędzia” (`LooksLikeMissingTool`), sesja sama przeszukuje katalog (polecenie bez ścieżek — `WithoutPaths`) i raz cofa model z wynikiem (`NudgeFor`), a za drugim razem — także gdy model zapyta tekstem o włączenie podsuniętej umiejętności (`AsksToEnable`) — sama pyta gospodarza o najlepiej pasującą umiejętność. Bez kliknięcia nic się nie włącza |
| | `ISubAgentHost` | gospodarz podagentów: `Skills` (umiejętności, które podagent może dostać), `Describe()` (zdanie o komputerach do promptu), `RunAsync(zlecenie, report, ct)` — dobiera komputer i model, buduje sesję podagenta i prowadzi ją przez `SubAgentRunner`; kilka zleceń z jednego kroku modelu sesja wykonuje równolegle, wyniki wracają w kolejności wywołań; sesji podagenta nie podaje się gospodarza (nie zleca dalej) |
| | `SubAgentLimits` | granice jednego podagenta, każda metoda zwraca null albo tekst odmowy dla modelu głównego: `CheckSkills` (najwyżej `MaxSkills` = 3 umiejętności, nie licząc samych zasad), `CheckPrompt` (polecenie systemowe najwyżej `MaxPromptShare` = 60% kontekstu, szacunek `EstimateTokens` = znaki / 3,2 razy `tokensPerEstimate` — stosunek prawdziwych tokenów do szacowanych z `Calibrate(PromptTokens pierwszego wywołania, polecenie systemowe + zadanie)`; Bielik na polskim tekście ok. 1,9), `CheckCloud` (model główny w chmurze X → umiejętność bez X w polu `chmura` nie idzie do podagenta, bo jego wynik wraca do X) |
| | `SubAgentRequest`, `SubAgentResult`, `SubAgentSkill` | zlecenie (`Number`, `Task`, `Skills`, `Context`; `UserText` — polecenia użytkownika z rozmowy głównej, jedyne źródło domen „od użytkownika” podagenta, bo zadanie pisze model; `KnownUrls` — adresy z zadania sprawdzone przez sesję główną, dozwolone dokładnie), wynik (`Success`, `Text`, `Machine`, `Model`, `Duration`, `Turn`, `HistoryCloudProviders` — zasada chmury sesji podagenta; sesja główna nią zawęża swoją, a wyniku, którego jej model w chmurze nie może dostać, nie przyjmuje), umiejętność do listy w promptie |
| | `SubAgentInfo` | stan jednego podagenta do kafelka i wpisu w oknie: numer, zadanie, komputer, model, `Status`, `Step`, `IsRunning`, `Success`, `Result`, `Duration`, `Cancel` (przycisk „Przerwij”), `Observe(zdarzenie)`, `Describe()` |
| | `SubAgentRunner` | `RunAsync(sesja podagenta, zlecenie, info, report, token tury)` — zdarzenia sesji podagenta idą dalej jako `AgentStarted`/`AgentProgress`/`AgentFinished`, pytanie podagenta = nieudany wynik, przerwanie kafelkiem = nieudany wynik, Stop tury = `OperationCanceledException`; `BuildTask` (polecenie dla podagenta), `FormatResult` (nagłówek „Podagent N (komputer, model, czas): …”), `ParseSkills` |
| | `TurnResult`, `TurnKind` | wynik polecenia: `Answer`, `Question` albo `Failed`; `Calls`, `Warnings`, `NumbersVerified`, `ModelCallDetails` (tokeny i czasy każdego wywołania modelu) |
| | `HarnessEvent`, `HarnessEventKind` | zdarzenia postępu (`Progress`); `ModelCall` po każdej odpowiedzi modelu (przed narzędziami, które krok zlecił) z `HarnessEvent.ModelCall`; `ModelThinking` niesie szacunek promptu w `Context` (`IsEstimate`); `ModelThinking` i `ModelStep` mają numer kroku w `Step` (tekst „Model pracuje (krok 2 z 12)…”); podagenci: `AgentStarted`, `AgentProgress` (zdarzenie sesji podagenta w `Inner`), `AgentFinished` — z `Agent` (`SubAgentInfo`) |
| | `ModelCallMetrics` | jedno wywołanie modelu: `PromptTokens` (cały prompt — Ollama liczy też część z pamięci podręcznej), `OutputTokens`, `EstimatedPromptTokens` (szacunek przed wysłaniem), `AddedTokens` (przyrost promptu od poprzedniego wywołania) z `AddedKind` („pytanie”, „wyniki narzędzi”, „uwagi programu”…), `SystemTokens` (z `SystemMeasureTime` i `SystemMeasureLoadTime` — czas pomiaru), `Outcome`, czasy `LoadTime`, `PromptTime` (czytanie promptu), `OutputTime` (pisanie), `ServerTime`, `WallTime`, `QueueTime` (kolejka i sieć) |
| | `GiveUpGuard` | „nie poddawaj się za łatwo” (2026-11-19): gdy odpowiedź brzmi jak „nie znalazłem / nie mam dostępu” (`LooksLikeGivingUp`, `LooksLikeNoAccess`), a w turze było mniej niż `MinWebSearches` (3) różnych wyszukiwań, sesja cofa model z listą użytych fraz (`WebRetryText`, najwyżej `MaxWebNudges` razy); „nie mam dostępu” bez próby — raz `AccessRetryText` |
| | `TurnIntent` | wyraźne prośby w poleceniu, pilnowane przez sesję: „sprawdź w internecie” albo nazwa serwisu czy adres, np. „z interii.pl” (`AsksForWeb` — sesja z internetem musi go użyć, inaczej raz cofa model, także gdy ten zamiast szukać pyta) i „popraw / jeszcze raz” (`AsksForCorrection` — uwaga „nie powtarzaj” i temperatura ≥ 0,5 na tę turę) |
| | `ExecutedCall` | wykonane wywołanie (w `TurnResult.Calls` i zdarzeniach); `Duration` = czas wykonania |
| | `ContextUsage` | licznik kontekstu |
| | `PromptBuilder` | podgląd polecenia systemowego |
| | `StepSchema` | schemat JSON kroku modelu (do testów i diagnostyki) |
| `LokalneAI.Harness.Profiles` | `HarnessProfile` | profil z folderu: `HarnessProfile.Load(folder)`; `Load(folder, dodatkoweFolderyWiedzy)` dokłada wiedzę i glosariusze z folderów użytkownika (sekcja 11); `WithoutHostTools()` / `WithoutTools(nazwy)` — ten sam profil bez poleceń gospodarza (umiejętność, której poleceń gospodarz nie umie wykonać, działa jako sama wiedza); polecenie w `narzedzia.json` o nazwie narzędzia wbudowanego jest pomijane; `max_krokow` najwyżej `MaxStepsLimit` (24), `max_wywolan_w_kroku` najwyżej `MaxCallsPerStepLimit` (8), temperatura 0–1; `HasHostTools(folder)` = czy profil ma własne polecenia (profil samej wiedzy, np. `mkk`, ma pustą tablicę `narzedzia` i nie potrzebuje wykonawcy); `Combine(profile)` = kilka profili w jednej sesji (suma narzędzi, przykładów i wiedzy; najostrzejsze zasady chmury i internetu), `Parts` = profile składowe |
| | `ProfileSettings`, `FinishMode`, `SqlRule`, `FewShotExample` | zawartość `profil.json` i `przyklady.jsonl`; `HarnessProfile.LoadSettings(folder)` czyta sam `profil.json`; `AllowsCloud(id)` |
| | `ToolDefinition` | narzędzie: nazwa, opis, schemat parametrów, `Mutates`, `FinishesTurn` |
| `LokalneAI.Harness.Tools` | `IToolExecutor` | wykonawca gospodarza |
| | `ToolCall`, `ToolResult` | wywołanie od modelu (`GetString`, `GetNumber`, `GetBool`) i wynik (`Ok`, `Error`) |
| | `WebAccess`, `WebAccessOptions` | internet dla modelu: `SearchAsync` (DuckDuckGo), `FetchAsync` (strona jako tekst); sieć biura zablokowana; włączany przez `SessionOptions.Web` i `HarnessProfile.WithInternet()` w profilach z `"internet": true` |
| | `IConfirmingExecutor`, `ConfirmationDecision`, `ConfirmationKind` | zgoda zależna od argumentów |
| | `SafetyGuard`, `SafetyOptions`, `SafetyVerdict`, `SafetyVerdictKind` | strażnik bezpieczeństwa: sesja sprawdza nim każde wywołanie przed zgodą i wykonaniem — `Block` (nigdy, także za zgodą: zmiana samego programu, furtki sieciowe, sekrety, autostart, wyłączanie zabezpieczeń, uprawnienia, wyciek, kod w locie, inne komputery), `AlwaysAsk` (pyta też w trybie bez pytania), `Allow`; `SafetyOptions` w `SessionOptions.Safety`: dodatkowe foldery chronione i sekrety, `PrivateFolders` (prywatne dane gospodarza, np. rozmowy — przy modelu Gemini albo GPT nie do czytania; dostawcę sesja bierze z `ICloudAwareLlmClient`), `Blocked` (dziennik); zasady: [bezpieczenstwo.md](bezpieczenstwo.md) |
| | `IWorkingFolderProvider` | wykonawca podaje folder bieżący — strażnik liczy z niego ścieżki względne |
| | `DelegateExecutor`, `RoutingExecutor` | wykonawca z funkcji; rozdzielanie po nazwie: `Route` (druga trasa tej samej nazwy zastępuje pierwszą), `RouteIfFree` (pierwsza zostaje — przy `HarnessProfile.Combine` wołaj w kolejności profili, żeby polecenie miało wykonawcę tego profilu, z którego jest definicja), `HasRoute` |
| | `SimulatedModelExecutor` | atrapa modelu konstrukcji do prób bez Tekli |
| | `ScriptedExecutor`, `ExpectedCall` | oczekiwane wywołania w testach i w `LokalneAI.Eval` |
| | `FileSystemExecutor`, `FileSystemOptions` | pliki, foldery, PowerShell, programy (profile `pliki` i `komputer`) |
| | `ProgramPipeExecutor`, `ProgramPipeOptions` | polecenia umiejętności do programu biura przez rurę nazwaną na tym komputerze (kontrakt 1: linia JSON `{"kontrakt":1,"polecenie","argumenty"}` → `{"ok","wynik"|"blad"}`; `Request(call)`, `IsValidPipeName`); program nie działa → błąd „poproś użytkownika, żeby go otworzył”; okno daje go umiejętności z instalatora z polem `rura` ([wtyczki.md](wtyczki.md), droga C) |
| | `ProgramScriptExecutor`, `ProgramScriptOptions` | polecenia umiejętności do skryptu Pythona programu biura: jedno polecenie = jedno uruchomienie `python -X utf8 <skrypt>`, ta sama linia JSON kontraktu 1 na wejściu, tekst na wyjściu, kod 0 = wynik; argumenty-ścieżki (`SafetyGuard.IsPathParameter`: stałe nazwy i `sciezki` z `narzedzia.json`) tylko pełne i w `AllowedRoots` (inaczej błąd, z którego sesja robi pytanie o dostęp; `IFolderAccess`); `FindPython`, `IsValidScriptPath`, `CheckPaths`; okno daje go umiejętności z instalatora z polem `skrypt` ([wtyczki.md](wtyczki.md), droga D) |
| | `PowerShellPolicy`, `CommandAnalysis` | ocena polecenia PowerShella: czyta, pyta albo odrzuca |
| | `PowerShellRunner`, `CommandRunResult` | uruchomienie polecenia PowerShella z limitem czasu |
| | `TeklaBridgeExecutor`, `TeklaBridgeOptions` | most TeklaBridge (szablony C# z profilu `tekla`); `TemplatePath(profil, szablon)` — szablon musi być ścieżką względną bez `..` wewnątrz `<profil>\szablony\`, inaczej błąd i nic nie trafia do folderu wymiany |
| | `KnowledgeIndex` | wyszukiwarka `szukaj_wiedzy` w `wiedza\`; `AddFrom(indeks, przedrostek)` łączy indeksy profili; `FromFolders(foldery)` — indeks z kilku folderów (późniejszy zastępuje plik o tej samej ścieżce względnej) |
| | `Glossary`, `GlossaryEntry` | glosariusz: pary terminów w wierszach (`wiedza\*.txt`, `.tsv`, `.csv` albo plik z dysku przez `HarnessProfile.AddKnowledgeFile(ścieżka)`); sesja sama dokleja do polecenia i wyników narzędzi gospodarza odpowiedniki terminów znalezionych w tekście (`BuildHint`, także w odmianie) |
| | `KnowledgeSync`, `KnowledgeSource`, `KnowledgeSyncResult`, `KnowledgeSyncOptions` | aktualizacja wiedzy z `zrodla.json`: `SyncAsync(profil, kopie)` do `wiedza\zrodla\` profilu albo `SyncAsync(KnowledgeSyncOptions)` do folderu użytkownika (`KnowledgeFolder`) ze źródeł użytkownika (`SourcesOverridePath`); `Validate(źródło)` = null albo opis problemu (tylko https z `AllowedHosts`, bezpieczne nazwy, `AllowedTokenVariables`); `ReadSourcesFile`/`WriteSourcesFile` dla pliku spod dowolnej ścieżki; `LastSyncIn(folder wiedzy)`; limity `MaxFileBytes`, `MaxSourceBytes`, `MaxFiles`, rozszerzenia `AllowedExtensions` |
| | `IFolderAccess`, `FolderAccess` | folder spoza dozwolonych w trakcie rozmowy: błąd „poza dozwolonymi folderami” (`MissingFolders`; foldery systemowe `IsSystem` pomijane) → sesja pyta przez `ConfirmMutation` z `ToolCall.AccessFolder` (zawsze `ConfirmationDangerous` — pyta człowiek także w trybie bez pytania i w kontroli; `IsBroad` — cały dysk, dopisek w pytaniu), po zgodzie `IFolderAccess.AllowFolder` (FileSystem, Office, OCR, RFEM, `RoutingExecutor` — wszystkim) i ponowienie polecenia; odmowa raz na folder w sesji (`Denied`); bez okna zgody błąd dostaje `AskUserHint` |
| | `BuiltInTools`, `Calculator` | narzędzia wbudowane: `kalkulator`, `szukaj_wiedzy`, internet (`szukaj_w_internecie`, `czytaj_strone`), `zlec_podagentowi` (`DelegateName`, dokładane przez `SessionOptions.SubAgents` / `HarnessProfile.WithSubAgents()`), `znajdz_umiejetnosc`, `czytaj_z_umiejetnosci`, `wlacz_umiejetnosci` i `wylacz_umiejetnosci` (`FindSkillName`, `ReadSkillName`, `EnableSkillsName`, `DisableSkillsName`, `IsSkillTool`; dokładane przez `SessionOptions.SkillCatalog` / `HarnessProfile.WithSkillSearch(canDisable)`) |
| `LokalneAI.Harness.Llm` | `ILlmClient` | dostęp do modelu (własna implementacja: testy, inny serwer) |
| | `OllamaLlmClient`, `OllamaOptions` | Ollama `/api/chat`; `ClientName` = nazwa w kolejce okna; `AllowThinking` (domyślnie false = zapytanie niesie `"think": false`, bo qwen3.5 myślał minutami przed krokiem); `Headers` = dodatkowe nagłówki HTTP (np. `X-LokalneAI-Przekazane: 1` — brama okna liczy na tym komputerze mimo „Gdzie liczyć”) |
| | `LocalGateway` | brama okna LokalneAI na tym PC: `ChooseUrl()`, `IsRunningAsync()` |
| | `OpenAiCompatibleLlmClient`, `OpenAiCompatibleOptions` | serwery z API OpenAI `/v1/chat/completions`; w chmurze GPT i Gemini (`SchemaInPrompt`, `ChatPath`) |
| | `CloudProvider` | dozwoleni dostawcy w chmurze (`All`, `Find`), `ClassifyUrl` (kto liczy pod adresem), `IsOllamaCloudModel` |
| | `ICloudAwareLlmClient` | klient mówi, kto liczy (`CloudProviderId`); sprawdza to `HarnessSession` |
| | `AnthropicLlmClient`, `AnthropicOptions` | Claude: `POST /v1/messages` |
| | `CloudLlm` | `Create(dostawca, klucz, model)` — klient chmury dobrany do dostawcy |
| | `CloudModels`, `CloudModelInfo` | lista modeli dostawcy i sprawdzenie klucza (`ListAsync`) |
| | `LlmRequest`, `LlmResponse`, `LlmMessage` | zapytanie i odpowiedź modelu; `LlmRequest.MaxTokens` (limit odpowiedzi dla jednego zapytania), `LlmResponse.PromptDuration`/`OutputDuration` (czytanie promptu i pisanie, z Ollamy); `LlmMessage.Images` — obrazy wiadomości (Ollama: `images` w base64, Claude: bloki `image` przed tekstem tury, GPT i Gemini: `image_url` z adresem `data:`), `LlmMessage.MediaType(bajty)`; model bez obsługi obrazów ich nie dostaje — gospodarz daje wtedy tekst z OCR |
| | `LlmException`, `LlmUnavailableException` | błędy serwera modelu |
| `LokalneAI.Harness.Validation` | `SqlGuard` | strażnik SQL: jedno zapytanie, tylko odczyt |
| | `SchemaValidator` | sprawdzenie argumentów z JSON Schema |
| | `NumberGuard` | czy liczby w odpowiedzi są w wynikach narzędzi |
| `LokalneAI.Harness.Charts` | `ChartSpec`, `ChartSeries`, `ChartKind`, `ChartSort` | opis wykresu z bloku ```` ```wykres ```` w odpowiedzi modelu (JSON po polsku: `typ` słupkowy/poziomy/skumulowany/liniowy/obszarowy/kołowy/pierścieniowy, `tytul`, `os_x`, `os_y`, `etykiety`, `serie[{nazwa, wartosci, kolor, typ, wypelnienie, przerywana}]`, `grupy`, `kolory`, `kolory_grup`, `sortuj`, `sortuj_wg`, `odwroc_x`, `odwroc_y`, `zakres_y`, `wartosci`, `wypelnij_miedzy`, `max_czesci`, `wysokosc`; zamiast etykiet i serii także `dane` z wierszami): `Parse(json, out błąd)` sortuje i odwraca już przy czytaniu, `ToTsv()` dla Excela, `SeriesColor`/`PointColor`/`GroupColor` — bez WPF, do użycia w każdym gospodarzu (WinForms, strona) |
| | `ChartColors` | paleta serii (`Palette`, `Of(miejsce)`, `Rest`) i nazwy kolorów po polsku i angielsku albo `#rrggbb` → `Parse`, `Split` na R, G, B |
| `LokalneAI.Harness.Whiteboard` | `BoardSnapshot` | stan tablicy w chwili polecenia: `Width`, `Height`, `UserItems` (rysunki, teksty, obrazy użytkownika), `ModelItems` (rysunki modelu), `HandwritingText`/`HandwritingConfidence` (OCR pociągnięć pióra), `ImageAttached`, `MaxLines`; `Describe()` — opis dla modelu po polsku: teksty dosłownie (T1…), rysunki ze współrzędnymi, pióro i marker jako obszary, obrazy (O1…) z OCR |
| | `BoardItem`, `BoardItemKind` | element tablicy we współrzędnych tablicy (px, y w dół): `Pen`, `Marker`, `Line`, `Arrow`, `Rectangle`, `Ellipse`, `Polyline`, `Text`, `Image`; `X`, `Y`, `X2`, `Y2`, `Points`, `Text`, `Color` (#RRGGBB), `OcrText`, `FontSize`, prostokąt otaczający `Left`/`Top`/`Right`/`Bottom` |
| | `BoardColors` | paleta tablicy z nazwami po polsku (`Palette`, `Default` = fioletowy modelu), `Parse(nazwa albo #RRGGBB)`, `NameOf(#RRGGBB)` — najbliższa nazwa do opisu |
| | `IWhiteboardSurface`, `WhiteboardExecutor` | tablica gospodarza (rozmiar, `DrawAsync`, `ClearModelLayerAsync` — wołane z wątku w tle) i wykonawca umiejętności `whiteboard`: `rysuj` (wszystko albo nic — złe elementy dają błąd dla modelu, współrzędne poza tablicą są przycinane; `Parse`, `MaxItems`, `MinLength`, `KindName`) i `wyczysc_rysunki`; rysunków użytkownika model nie zmienia |
| `LokalneAI.Harness.Wpf` | `HarnessPanel` | panel rozmowy: `SessionFactory`, `ConfirmMutationAsync`, `SendAsync`, `NewSession`, `TurnCompleted`; do zapisywanych rozmów: `ResetSession` (nowa sesja, wpisy zostają), `LoadEntries`, `AddInfo`, `TurnEnded`, `NewSessionClicked`, `NewSessionText`, `IsBusy`, `FocusInput`; `ShowTokens` — tokeny i czasy przy każdym wpisie (z prawej w szerokim oknie, `TokensBeside`; objaśnienie `TokensLegend`); `ShowModelSteps` — wpisy „Krok N” (powstają zawsze, to tylko widok); podagenci: kafelki nad polem polecenia (`AgentTilesList`, przycisk „Przerwij”) i wpis `Agent` z przebiegiem w `Children` (rozwijane drzewo); obrazy: `ImagePasted` (OCR wklejonego obrazka), `ImagesForModel` (true = obraz idzie też do modelu — miniatury `PendingImages` nad polem, „×” usuwa), `SendAsync(tekst, obrazy, pokazany tekst, dopisek)` (bloki OCR w tekście — jako dane), `SendAsync(TurnInput, pokazany tekst, dopisek)` (np. tablica: opis w `Attachments`, pole pod tablicą w `Command`); własne pole gospodarza: `ShowInput = false` i `Cancel()`; `AskAsync(pytanie, napis „tak”, napis „nie”, ct)` — pytanie z przyciskami w rozmowie (np. „Tak, włącz i ponów”) |
| | `ClipboardImages`, `PendingImage` | obrazy ze schowka: `IsImage`, `ReadPng` (najpierw format „PNG”, zrzuty z zerową alfą jako nieprzezroczyste), `ToPng`, `Load`, `Shrink` (dłuższy bok najwyżej `ModelMaxSide` = 1568 px); obrazek czekający na wysłanie z miniaturą |
| | `PanelEntry`, `PanelEntryKind` | wpisy rozmowy w panelu; `Confirm` = pytanie o zgodę z przyciskami Tak/Nie w rozmowie (`ConfirmMutationAsync` nie otwiera okna; Stop = nie; napisy przycisków `YesText`, `NoText`); `Step` = krok modelu (nagłówek z nazwami wywołań, JSON w `Detail`); `Agent` = podagent (`Children`, `IsExpanded`, `HasChildren`, `ChildrenText`); `Metrics` — tokeny i czasy przy wpisie (do zapisu rozmowy) |
| | `AgentTile` | kafelek podagenta w trakcie pracy: `Title`, `Status` (umiejętności, krok, sekundy), `IsRunning`, `Cancel()`, `Refresh()` |
| | `MarkdownText`, `MarkdownRenderer` | odpowiedź w Markdownie (tabele z ramkami, listy, pogrubienia, kod, linki), tekst do zaznaczania; `Markdown` = tekst (wiązanie), `TablesAsTsv` i menu „Kopiuj tabele do Excela”; `HarnessPanel` używa go dla odpowiedzi i pytań modelu |
| | `ChartView` | wykres z bloku ```` ```wykres ```` w odpowiedzi (opis: `ChartSpec` z `LokalneAI.Harness.Charts`): słupkowy (pionowy, poziomy, skumulowany, linie nad słupkami), liniowy (wypełnienie pod linią i między liniami, przerywany), kołowy i pierścieniowy; legenda po seriach albo grupach, wartości po najechaniu, dane do Excela (`Spec.ToTsv()`) |
| `LokalneAI.Harness.Postgres` | `PostgresReadOnlyExecutor`, `PostgresReadOnlyOptions` | SQL tylko do odczytu (profil `cde`); `ConnectionString` albo `DataSource` z `PostgresReadOnlyExecutor.CreateDataSource` — gdy hasło nie może zostać w pamięci procesu (`new NpgsqlConnection(tekst)` zapamiętuje tekst połączenia w statycznym słowniku Npgsql do końca procesu, także bez puli; źródło zwolnione przez `Dispose` znika) |
| | `QueryResult` | wynik zapytania |
| `LokalneAI.Harness.Office` | `OfficeExecutor`, `OfficeOptions` | Word, Excel, PowerPoint, Outlook przez COM (profil `office`): `AllowedRoots`, `WorkingFolder`, `ShowAfterEdit`, `Timeout`; `InstalledSummary()`, `IsOfficeInstalled()` |
| | `OfficeException` | błąd Office’a z komunikatem po polsku dla modelu (wyjątek COM w `InnerException`) |
| `LokalneAI.Harness.Ocr` | `OcrExecutor`, `OcrOptions`, `OcrRotation`, `OcrLayout`, `DocumentConverter`, `DocumentConversion` | polecenia `ocr_*`, `pdf_*` i `czytaj_dokument`/`dokument_do_md` (umiejętności `ocr`, `office`, `czytanie`; `DocumentConverter.Convert` zamienia .docx, PDF i obrazy na Markdown bez AI): foldery, języki (`pol+eng`), obrót (auto przez `osd`), układ (tabela = zachowane odstępy), próg pewności, reguły ignorowania, dpi; `Engine` = silnik do własnego użytku |
| | `OcrEngine`, `OcrResult`, `OcrException` | Tesseract na pliku, PNG z pamięci (np. schowek) albo stronach PDF: `RecognizeFile`, `RecognizePng`, `RecognizePdf`, `EnsureLanguages`; `IsAvailable()` = natywne dll działają |
| | `OcrLanguages` | dane języków: `DefaultFolder`, `Missing`, `Available`, `DownloadMissingAsync` (tessdata_fast), `Known` z nazwami |
| | `PdfTools`, `PdfInfo` | PDFium (tekst strony, render do PNG, `Info`) i PDFsharp (`Merge`, `ExtractPages`, `Rotate`); `ParsePages("1-3,5,8-")` |
| `LokalneAI.Harness.Rfem` | `RfemExecutor`, `RfemOptions` | polecenia `rfem_*` (umiejętność `rfem`): `AllowedRoots`, `WorkingFolder`, `MaxOutputChars`, `MaxListed`; `Document(path)` = wczytany plik z pamięci podręcznej; polecenia na otwartym RFEM 5 (RF-COM): `LiveTools` (`rfem_otwarty*`, `rfem_wskaz`), `LiveStatus()` (zdanie do notatek: zainstalowany, uruchomiony, jaki model), `LiveTimeout`, `PickTimeout`, `MaxLoadingsScanned` |
| | `Rf5Document` | plik .rf5 w pamięci: `Open(path)`, `FromBytes`, `Model`, `Mesh`, `Results`, `MemberLength(no)`, `HasResults`, `Container` |
| | `Rf5Model`, `Rf5Node`, `Rf5Line`, `Rf5Member`, `Rf5CrossSection`, `Rf5Material`, `Rf5LoadCase`, `Rf5Combination` | tabele modelu (SI: m, m², m⁴, Pa); `MemberLength`, `SectionOf`, `MaterialOf`, `MembersWithSection`, `MembersAtNode`, `Warnings` |
| | `Rf5Results`, `Rf5ResultSet`, `Rf5ForcePoint` | zestawy wyników z protokołem solvera (`CombinationNo`, `CaseNos`, `Label`), `Find("KO5")`, `MemberForces(set, no)` → punkty x, N, Vy, Vz, Mt, My, Mz [N, Nm] i przemieszczenia [m] |
| | `Rf5Archive`, `CompoundFile`, `Rf5Parser`, `Rf5Mesh` | kontener ZIP/OLE, czytnik OLE, parser strumienia modelu (`Parse`, `ReadVersion`), siatka (`ParseMto`, `ParseGeo`) |

## 16. Gdy zmieniasz bibliotekę

- **Nowy albo zmieniony element publiczny:** dopisz komentarz `///` (bez niego budowanie daje ostrzeżenie CS1591)
  i popraw ten plik. Test `DokumentacjaTests` sprawdza, czy każdy publiczny typ z `LokalneAI.Harness` jest w mapie
  API (sekcja 15) i czy działają linki w dokumentacji.
- **Zmiana sposobu użycia:** popraw przepisy (sekcje 5–8 i 13) i projekt [narzedzia/sprawdz_przyklady](../narzedzia/sprawdz_przyklady).
- **Zmiana formatu profilu:** popraw [profile.md](profile.md), [szablony/profil](../szablony/profil) i ten plik.
- **Zasady dla ludzi:** [zasady-opisow-dla-ai.md](zasady-opisow-dla-ai.md).
