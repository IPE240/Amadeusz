using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using LokalneAI.Core.Storage;
using LokalneAI.Harness.Tools;

namespace LokalneAI.App;

/// <summary>
/// Ustawienia → „Umiejętności”: lista umiejętności (z instalatora — <c>profile\</c> obok programu, tylko do odczytu — i własnych
/// z <c>%LOCALAPPDATA%\LokalneAI\umiejetnosci</c>) z opisem, pochodzeniem i stanem wiedzy, a przy każdej „Źródła wiedzy…”
/// (repozytoria i pliki na dysku), „Otwórz folder” i „Aktualizuj” (pobranie dokumentacji do folderu wiedzy użytkownika).
/// Po zmianie zakładka Code buduje sesję od nowa (<see cref="Changed"/>). Program niczego nie zapisuje w folderze instalacji.
/// </summary>
public sealed class SkillsViewModel : ObservableObject
{
    private readonly AppSettings _settings;
    private readonly Action _saveSettings;
    private string _status = "";
    private bool _busy;

    public SkillsViewModel(AppSettings settings, Action saveSettings)
    {
        _settings = settings;
        _saveSettings = saveSettings;
        SyncAllCommand = new RelayCommand(SyncAllAsync, () => !_busy);
        OpenRootCommand = new RelayCommand(OpenOwnRoot);
        HowToCommand = new RelayCommand(OpenHowTo);
        Reload();
    }

    /// <summary>Folder własnych umiejętności użytkownika (<c>%LOCALAPPDATA%\LokalneAI\umiejetnosci</c>) — otwiera go „Otwórz folder umiejętności”.</summary>
    public string SkillsRoot => ProfilesFolder.Locations.OwnRoot;

    /// <summary>Uwagi: pliki gita znalezione w folderach Amadeusza (wyłączone umiejętności) i pominięte własne umiejętności; puste = nic.</summary>
    public string Warning { get; private set; } = "";

    /// <summary>Gdzie leżą umiejętności — do opisu sekcji.</summary>
    public string LocationsText
        => "Umiejętności " + (ProfilesFolder.Locations.IsDevelopment ? "z repozytorium" : "z instalatora") + ": " + ProfilesFolder.Find()
            + (ProfilesFolder.Locations.IsDevelopment ? "" : " (tylko do odczytu)") + ". Własne umiejętności: " + SkillsRoot
            + ". Pobrana wiedza i własne notatki: " + ProfilesFolder.Locations.KnowledgeRoot + "\\<umiejętność>.";

    /// <summary>Tworzy (gdy trzeba) i otwiera folder własnych umiejętności; folderu instalacji program nie zmienia.</summary>
    private void OpenOwnRoot()
    {
        try
        {
            Directory.CreateDirectory(SkillsRoot);
            OpenFolder(SkillsRoot);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Status = "Nie utworzyłem folderu własnych umiejętności: " + e.Message;
        }
    }

    public ObservableCollection<SkillRow> Rows { get; } = [];

    public RelayCommand SyncAllCommand { get; }

    public RelayCommand OpenRootCommand { get; }

    /// <summary>„Jak dodać nowe umiejętności”: instrukcja w przeglądarce (<see cref="WriteHowTo"/>).</summary>
    public RelayCommand HowToCommand { get; }

    /// <summary>
    /// Zapisuje instrukcję dodawania umiejętności (zasób programu) do <c>%LOCALAPPDATA%\LokalneAI\pomoc\</c> ze ścieżkami tego
    /// komputera (folder własnych umiejętności, folder wiedzy użytkownika, folder umiejętności z instalatora) i zwraca ścieżkę pliku.
    /// </summary>
    public static string WriteHowTo(string skillsRoot)
    {
        using var stream = typeof(SkillsViewModel).Assembly.GetManifestResourceStream("LokalneAI.App.JakDodacUmiejetnosc.html")
            ?? throw new InvalidOperationException("W programie brakuje instrukcji (zasób JakDodacUmiejetnosc.html).");
        using var reader = new StreamReader(stream, System.Text.Encoding.UTF8);
        var html = reader.ReadToEnd()
            .Replace("{{FOLDER}}", System.Net.WebUtility.HtmlEncode(skillsRoot), StringComparison.Ordinal)
            .Replace("{{WIEDZA}}", System.Net.WebUtility.HtmlEncode(ProfilesFolder.Locations.KnowledgeRoot), StringComparison.Ordinal)
            .Replace("{{INSTALACJA}}", System.Net.WebUtility.HtmlEncode(ProfilesFolder.Find()), StringComparison.Ordinal);
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LokalneAI", "pomoc");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "jak-dodac-umiejetnosc.html");
        File.WriteAllText(path, html, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        return path;
    }

    private void OpenHowTo()
    {
        try
        {
            Process.Start(new ProcessStartInfo(WriteHowTo(SkillsRoot)) { UseShellExecute = true });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Status = "Nie otworzyłem instrukcji: " + e.Message;
        }
    }

    /// <summary>Do nagłówka sekcji: „8 umiejętności”.</summary>
    public string Summary => Rows.Count == 1 ? "1 umiejętność" : Rows.Count + " umiejętności";

    public string Status
    {
        get => _status;
        private set => SetProperty(ref _status, value);
    }

    /// <summary>Zmieniła się wiedza albo jej źródła — zakładka Code zbuduje sesję od nowa.</summary>
    public event EventHandler? Changed;

    /// <summary>Folder z kopiami repozytoriów (<c>%LOCALAPPDATA%\LokalneAI\repo</c>).</summary>
    public static string RepoCache => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LokalneAI", "repo");

    public void Reload()
    {
        Rows.Clear();
        foreach (var skill in ProfilesFolder.Entries())
        {
            Rows.Add(new SkillRow(this, skill.Name, skill.Folder));
        }

        Warning = ProfilesFolder.WarningText();
        OnPropertyChanged(nameof(Warning));
        OnPropertyChanged(nameof(Summary));
    }

    internal List<string> DiskPaths(string skill)
        => _settings.DiskKnowledge is { } map && map.TryGetValue(skill, out var list) ? list.ToList() : [];

    internal void OpenSources(SkillRow row)
    {
        var window = new SourcesWindow(row.Name, DiskPaths(row.Name), updated =>
        {
            _settings.DiskKnowledge ??= [];
            if (updated.Count == 0)
            {
                _settings.DiskKnowledge.Remove(row.Name);
            }
            else
            {
                _settings.DiskKnowledge[row.Name] = updated;
            }

            _saveSettings();
        })
        { Owner = Application.Current?.MainWindow };
        window.ShowDialog();
        row.Refresh();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    internal static void OpenFolder(string folder)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + folder + "\"") { UseShellExecute = true });
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception)
        {
            MessageBox.Show(e.Message, "Eksplorator");
        }
    }

    /// <summary>Pobiera dokumentację umiejętności z jej źródeł (użytkownika albo <c>zrodla.json</c>) do folderu wiedzy użytkownika.</summary>
    internal async Task SyncAsync(SkillRow row)
    {
        if (!row.HasSources)
        {
            Status = "Umiejętność " + row.Name + " nie ma źródeł w repozytoriach — dodaj je przyciskiem „Źródła wiedzy…”.";
            return;
        }

        _busy = true;
        row.IsSyncing = true;
        Status = "Aktualizuję wiedzę umiejętności " + row.Name + "…";
        try
        {
            var result = await Task.Run(() => KnowledgeSync.SyncAsync(ProfilesFolder.SyncOptions(row.Name)));
            Status = "Wiedza umiejętności " + row.Name + ": " + result + ". Następne polecenie w zakładce Code użyje nowych plików.";
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception e)
        {
            Status = "Aktualizacja wiedzy " + row.Name + " nie powiodła się: " + e.Message;
        }
        finally
        {
            row.IsSyncing = false;
            row.Refresh();
            _busy = false;
        }
    }

    private async Task SyncAllAsync()
    {
        var withSources = Rows.Where(r => r.HasSources).ToList();
        if (withSources.Count == 0)
        {
            Status = "Żadna umiejętność nie ma źródeł w repozytoriach.";
            return;
        }

        foreach (var row in withSources)
        {
            await SyncAsync(row);
        }
    }
}

/// <summary>Wiersz sekcji „Umiejętności”.</summary>
public sealed class SkillRow : ObservableObject
{
    private readonly SkillsViewModel _owner;
    private bool _isSyncing;

    public SkillRow(SkillsViewModel owner, string name, string folder)
    {
        _owner = owner;
        Name = name;
        Folder = folder;
        Description = CloudViewModel.SafeDescription(folder) ?? "";
        SourcesCommand = new RelayCommand(() => _owner.OpenSources(this));
        OpenFolderCommand = new RelayCommand(() => SkillsViewModel.OpenFolder(Folder));
        SyncCommand = new RelayCommand(() => _owner.SyncAsync(this), () => !IsSyncing && HasSources);
    }

    public string Name { get; }

    public string Folder { get; }

    public string Description { get; }

    /// <summary>„z instalatora” (albo „z repozytorium” przy pracy z drzewa źródeł) lub „własna”.</summary>
    public string Origin => ProfilesFolder.OriginText(Name);

    /// <summary>Podpowiedź przy pochodzeniu: gdzie leży umiejętność i czy jej polecenia działają.</summary>
    public string OriginTip => ProfilesFolder.IsOwn(Name)
        ? "Własna umiejętność z folderu " + Folder + ". Działa jako wiedza i zasady; poleceń własnych umiejętności program nie wykonuje."
        : "Umiejętność " + Origin + ": " + Folder + ". Plików w tym folderze program nie zmienia — własne notatki wkładaj do "
            + ProfilesFolder.Locations.KnowledgeFolder(Name) + ".";

    public RelayCommand SourcesCommand { get; }

    public RelayCommand OpenFolderCommand { get; }

    public RelayCommand SyncCommand { get; }

    /// <summary>Czy umiejętność ma repozytoria albo adresy w źródłach (plik użytkownika albo <c>zrodla.json</c>).</summary>
    public bool HasSources => SafeSources().Count > 0;

    public bool IsSyncing
    {
        get => _isSyncing;
        set => SetProperty(ref _isSyncing, value);
    }

    /// <summary>„2 źródła · 1 plik z dysku · aktualizacja 17.11 20:05” albo „bez źródeł”.</summary>
    public string SourcesSummary
    {
        get
        {
            var parts = new List<string>();
            var sources = SafeSources().Count;
            if (sources > 0)
            {
                parts.Add(sources == 1 ? "1 źródło" : sources + " źródła");
                var last = KnowledgeSync.LastSyncIn(ProfilesFolder.Locations.KnowledgeFolder(Name));
                parts.Add(last is null ? "jeszcze nie pobrane" : "aktualizacja " + last.Value.ToString("dd.MM HH:mm"));
            }

            var disk = _owner.DiskPaths(Name).Count;
            if (disk > 0)
            {
                parts.Add(disk == 1 ? "1 ścieżka na dysku" : disk + " ścieżki na dysku");
            }

            return parts.Count == 0 ? "bez źródeł (sama wiedza z folderu)" : string.Join(" · ", parts);
        }
    }

    public void Refresh()
    {
        OnPropertyChanged(nameof(SourcesSummary));
        OnPropertyChanged(nameof(HasSources));
    }

    private IList<KnowledgeSource> SafeSources() => ProfilesFolder.SafeSources(Name);
}
