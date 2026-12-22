using System.Text;
using System.Text.Json;
using System.Windows.Controls;
using System.Windows.Threading;
using LokalneAI.Harness.Session;
using LokalneAI.Harness.Wpf;

namespace LokalneAI.App;

/// <summary>
/// Brakujące polecenia w zakładce Code: sesja główna dostaje katalog umiejętności, których nie ma zaznaczonych
/// (<see cref="ISkillCatalog"/>). Model zamiast „nie mam narzędzia” szuka w nim (<c>znajdz_umiejetnosc</c>) i prosi
/// o włączenie (<c>wlacz_umiejetnosci</c>) — w rozmowie pojawia się przycisk „Tak, włącz i ponów”. Po zgodzie umiejętności
/// dochodzą do zaznaczonych (<see cref="RequestSkills"/> w trybie „dodaj”, stosowane po turze przez <see cref="ApplyPendingSkills"/>),
/// a polecenie użytkownika idzie jeszcze raz, już z nowymi poleceniami. Najwyżej <see cref="MaxSkillRetries"/> ponowienia z rzędu.
/// </summary>
public partial class HarnessView
{
    /// <summary>Najwięcej automatycznych ponowień z rzędu (gdy model po włączeniu znowu prosi o kolejną umiejętność).</summary>
    private const int MaxSkillRetries = 2;

    /// <summary>Polecenie do ponowienia po turze, w której użytkownik zgodził się włączyć umiejętności; null = nic.</summary>
    private (string Command, List<string> Skills)? _retryCommand;

    /// <summary>Ile ponowień z rzędu (zeruje je tura bez prośby o umiejętność).</summary>
    private int _skillRetries;

    /// <summary>Trwające ponowienie (kontrola bez klikania czeka na nie w <see cref="RunAsync"/>).</summary>
    private Task? _retryRun;

    /// <summary>
    /// Katalog dla sesji głównej Code: umiejętności widoczne na liście (z poświadczeniem), niezaznaczone, nie same zasady
    /// i dozwolone dla bieżącego modelu (chmura — pole „chmura” w profil.json). Null, gdy nie ma czego włączyć. W wątku okna.
    /// </summary>
    private ISkillCatalog? CreateSkillCatalog(IEnumerable<string> active)
    {
        var on = new HashSet<string>(active, StringComparer.OrdinalIgnoreCase);
        var available = AvailableSkills;
        var cloud = _context.Cloud?.Id;
        var entries = new List<SkillCatalogEntry>();
        foreach (var name in ProfilesPanel.Children.OfType<CheckBox>().Select(c => (string)c.Tag))
        {
            if (on.Contains(name) || !available.Contains(name) || ProfilesFolder.Hidden.Contains(name, StringComparer.OrdinalIgnoreCase) || IsRuleOnly(name))
            {
                continue;
            }

            var folder = ProfilesFolder.FolderOf(name);
            if (CloudViewModel.SafeSettings(folder) is not { } settings || !settings.AllowsCloud(cloud))
            {
                continue; // np. amadeusz i cde przy GPT/Gemini — nowa sesja i tak by odmówiła
            }

            // Polecenia tylko wtedy, gdy program umie je wykonać — inaczej umiejętność jest w katalogu jako sama wiedza.
            // Folder i foldery wiedzy: wyszukiwarka fragmentów (znajdz_umiejetnosc, czytaj_z_umiejetnosci) — wiedza bez włączania.
            entries.Add(new SkillCatalogEntry(name, CloudViewModel.SafeDescription(folder) ?? "", HasExecutor(name, settings) ? ReadTools(folder) : [], ReadCard(folder))
            {
                Folder = folder,
                KnowledgeFolders = [ProfilesFolder.Locations.KnowledgeFolder(name)],
                PromptTokens = EstimatePromptTokens(folder),
            });
        }

        var removable = _catalogAdded.Where(on.Contains).ToList();
        return entries.Count == 0 && removable.Count == 0 ? null : new CodeSkillCatalog(this, entries, removable);
    }

    /// <summary>
    /// Szacunek kontekstu zajmowanego przez umiejętność po włączeniu: zasady, karta, polecenia i przykłady, ok. 3,6 znaku na token
    /// (pomiar 2026-12-22 na qwen3.5:9b: rfem — 27,7 tys. znaków, +7610 tokenów).
    /// </summary>
    private static int EstimatePromptTokens(string folder)
    {
        long chars = 0;
        foreach (var file in new[] { "system.md", "karta.md", "narzedzia.json", "przyklady.jsonl" })
        {
            try
            {
                var path = Path.Combine(folder, file);
                if (File.Exists(path))
                {
                    chars += new FileInfo(path).Length;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Bez szacunku dla tego pliku.
            }
        }

        return (int)(chars / 3.6);
    }

    /// <summary>
    /// Umiejętności dołączone w tej rozmowie przez katalog (po zgodzie na „Tak, włącz i ponów”): tylko je model może wyłączyć
    /// (<c>wylacz_umiejetnosci</c>) i tylko je program wyłącza sam po <see cref="UnusedTurnsBeforeDisable"/> poleceniach bez użycia.
    /// Zaznaczonych przez użytkownika nie rusza.
    /// </summary>
    private readonly HashSet<string> _catalogAdded = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Ile poleceń z rzędu dołączona umiejętność nie była użyta (ani jej polecenie, ani jej wiedza).</summary>
    private readonly Dictionary<string, int> _unusedTurns = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Po ilu poleceniach bez użycia program sam wyłącza dołączoną umiejętność.</summary>
    private const int UnusedTurnsBeforeDisable = 2;

    /// <summary>
    /// Po turze (zdarzenie <c>TurnCompleted</c>, przed <see cref="ApplyPendingSkills"/>): liczy, czy dołączone umiejętności były użyte —
    /// polecenie umiejętności albo fragment jej wiedzy w <c>szukaj_wiedzy</c>. Nieużywaną przez <see cref="UnusedTurnsBeforeDisable"/>
    /// polecenia z rzędu odznacza (zwalnia kontekst) i pisze o tym w rozmowie. W wątku okna.
    /// </summary>
    private void TrackAddedSkills(TurnResult turn)
    {
        if (turn.Calls.Any(c => c.Tool == LokalneAI.Harness.Tools.BuiltInTools.EnableSkillsName && c.Success) || _retryCommand != null)
        {
            return; // tura, która włączyła umiejętność (zaznaczy ją dopiero ApplyPendingSkills), i czekające ponowienie się nie liczą
        }

        _catalogAdded.IntersectWith(SelectedProfiles); // odznaczone ręcznie przez użytkownika — już nie śledzimy
        if (_catalogAdded.Count == 0)
        {
            return;
        }

        var idle = new List<string>();
        foreach (var name in _catalogAdded)
        {
            var tools = ReadTools(ProfilesFolder.FolderOf(name)).Select(t => t.Key).ToHashSet(StringComparer.Ordinal);
            var used = turn.Calls.Any(c => tools.Contains(c.Tool)
                || (c.Tool == LokalneAI.Harness.Tools.BuiltInTools.KnowledgeName && (c.Result ?? "").Contains("[" + name + "/", StringComparison.OrdinalIgnoreCase)));
            _unusedTurns[name] = used ? 0 : _unusedTurns.GetValueOrDefault(name) + 1;
            if (_unusedTurns[name] >= UnusedTurnsBeforeDisable)
            {
                idle.Add(name);
            }
        }

        if (idle.Count == 0 || _pendingSkills != null)
        {
            return;
        }

        var result = RequestSkills(string.Join(", ", idle), "usun", null);
        if (result.Success)
        {
            foreach (var name in idle)
            {
                _catalogAdded.Remove(name);
                _unusedTurns.Remove(name);
            }

            Panel.AddInfo("Wyłączam umiejętność " + string.Join(", ", idle) + " — nieużywana od " + UnusedTurnsBeforeDisable + " poleceń (zwalnia kontekst). Włączysz ją z listy albo model poprosi o nią znowu.");
        }
    }

    /// <summary>Wyłączenie zlecone przez model (<c>wylacz_umiejetnosci</c>): tylko dołączone w tej rozmowie, po turze. W wątku okna.</summary>
    private bool RemoveAddedSkills(IReadOnlyList<string> skills, string reason)
    {
        var names = skills.Where(_catalogAdded.Contains).ToList();
        if (names.Count == 0)
        {
            return false;
        }

        var result = RequestSkills(string.Join(", ", names), "usun", null);
        if (!result.Success)
        {
            return false;
        }

        foreach (var name in names)
        {
            _catalogAdded.Remove(name);
            _unusedTurns.Remove(name);
        }

        Panel.AddInfo("Amadeusz wyłącza umiejętność " + string.Join(", ", names) + " (zwalnia kontekst)"
            + (string.IsNullOrWhiteSpace(reason) ? "." : ": " + Shorten(reason.Trim(), 200)));
        return true;
    }

    /// <summary>Polecenia umiejętności z <c>narzedzia.json</c>: nazwa i opis.</summary>
    private static List<KeyValuePair<string, string>> ReadTools(string folder)
    {
        var result = new List<KeyValuePair<string, string>>();
        try
        {
            var file = Path.Combine(folder, "narzedzia.json");
            if (!File.Exists(file))
            {
                return result;
            }

            using var document = JsonDocument.Parse(File.ReadAllText(file, Encoding.UTF8));
            if (document.RootElement.TryGetProperty("narzedzia", out var tools) && tools.ValueKind == JsonValueKind.Array)
            {
                foreach (var tool in tools.EnumerateArray())
                {
                    if (tool.TryGetProperty("nazwa", out var name) && name.GetString() is { Length: > 0 } toolName)
                    {
                        result.Add(new KeyValuePair<string, string>(toolName, tool.TryGetProperty("opis", out var opis) ? opis.GetString() ?? "" : ""));
                    }
                }
            }
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            // Uszkodzony plik — umiejętność zostaje w katalogu z samym opisem.
        }

        return result;
    }

    /// <summary>Początek karty umiejętności (pojęcia, nazwy programów) — dodatkowe słowa do wyszukiwania.</summary>
    private static string ReadCard(string folder)
    {
        try
        {
            var file = Path.Combine(folder, "karta.md");
            if (!File.Exists(file))
            {
                return "";
            }

            var text = File.ReadAllText(file, Encoding.UTF8);
            return text.Length <= 1500 ? text : text[..1500];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    /// <summary>
    /// Prośba modelu o włączenie: przycisk w rozmowie (kontrola bez klikania zatwierdza sama). Po zgodzie zaznacza umiejętności
    /// po turze i zapamiętuje polecenie do ponowienia. W wątku okna.
    /// </summary>
    private async Task<bool> AskToEnableSkillsAsync(IReadOnlyList<string> skills, string reason, CancellationToken cancellationToken)
    {
        var list = string.Join(", ", skills);
        var tokens = skills.Sum(s => EstimatePromptTokens(ProfilesFolder.FolderOf(s)));
        var question = "Do tego polecenia potrzebna jest umiejętność " + list + ", której nie masz zaznaczonej."
            + (string.IsNullOrWhiteSpace(reason) ? "" : "\nAmadeusz: " + Shorten(reason.Trim(), 300))
            + (tokens > 0 ? "\nZajmie ok. " + tokens.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("pl-PL")) + " tokenów kontekstu; program sam ją wyłączy, gdy przez " + UnusedTurnsBeforeDisable + " polecenia nie będzie używana." : "")
            + "\nWłączyć ją (dojdzie do zaznaczonych) i ponowić polecenie?";
        var approved = AutoConfirm || await Panel.AskAsync(question, "Tak, włącz i ponów", "Nie", cancellationToken);
        if (!approved)
        {
            return false;
        }

        var result = RequestSkills(list, "dodaj", null);
        if (!result.Success)
        {
            Panel.AddInfo("Nie włączyłem: " + result.Text);
            return false;
        }

        foreach (var name in skills.Where(s => !SelectedProfiles.Contains(s, StringComparer.OrdinalIgnoreCase)))
        {
            _catalogAdded.Add(name);
            _unusedTurns[name] = 0;
        }

        var command = Panel.Entries.LastOrDefault(e => e.Kind == PanelEntryKind.User)?.Text;
        _retryCommand = string.IsNullOrWhiteSpace(command) ? null : (command, skills.ToList());
        return true;
    }

    /// <summary>
    /// Po turze (po <see cref="ApplyPendingSkills"/>, które już zaznaczyło umiejętności i przebudowało sesję): ponawia polecenie
    /// użytkownika z nową sesją i całą rozmową. Kolejne ponowienia z rzędu — najwyżej <see cref="MaxSkillRetries"/>.
    /// </summary>
    private void RetryAfterSkillSwitch()
    {
        if (_retryCommand is not { } retry)
        {
            _skillRetries = 0;
            return;
        }

        _retryCommand = null;
        if (++_skillRetries > MaxSkillRetries)
        {
            _skillRetries = 0;
            Panel.AddInfo("Umiejętności włączone (" + string.Join(", ", SelectedProfiles) + "), ale to już trzecie ponowienie z rzędu — wyślij polecenie jeszcze raz sam.");
            return;
        }

        var now = string.Join(", ", SelectedProfiles);
        var message = "Włączono umiejętność " + string.Join(", ", retry.Skills) + " (zaznaczone teraz: " + now + ") — masz jej polecenia. "
            + "Wykonaj teraz moje polecenie: " + retry.Command;
        _retryRun = Dispatcher.InvokeAsync(
            () => Panel.SendAsync(message, null, retry.Command, "Ponowione automatycznie po włączeniu umiejętności " + string.Join(", ", retry.Skills) + "."),
            DispatcherPriority.Background).Task.Unwrap();
    }

    /// <summary>
    /// Katalog sesji: wpisy na chwilę tworzenia sesji, pytanie o zgodę przez okno i wyłączanie umiejętności dołączonych
    /// w tej rozmowie (<paramref name="removable"/> — stan na chwilę tworzenia sesji).
    /// </summary>
    private sealed class CodeSkillCatalog(HarnessView view, IReadOnlyList<SkillCatalogEntry> skills, IReadOnlyList<string> removable) : ISkillCatalog, ISkillRemoval
    {
        public IReadOnlyList<SkillCatalogEntry> Skills { get; } = skills;

        public IReadOnlyList<string> Removable { get; } = removable;

        public Task<bool> RequestAsync(IReadOnlyList<string> names, string reason, CancellationToken cancellationToken)
            => view.Dispatcher.InvokeAsync(() => view.AskToEnableSkillsAsync(names, reason, cancellationToken)).Task.Unwrap();

        public Task<bool> RemoveAsync(IReadOnlyList<string> names, string reason, CancellationToken cancellationToken)
            => view.Dispatcher.InvokeAsync(() => view.RemoveAddedSkills(names, reason)).Task;
    }
}
