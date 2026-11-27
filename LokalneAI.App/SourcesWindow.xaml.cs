using System.Collections.ObjectModel;
using System.Windows;
using LokalneAI.Core.Storage;
using LokalneAI.Harness.Tools;

namespace LokalneAI.App;

/// <summary>
/// Repozytoria i adresy, z których umiejętność pobiera dokumentację, bez ręcznej edycji JSON-a. Pokazuje źródła użytkownika
/// (<c>%APPDATA%\LokalneAI\zrodla\&lt;umiejętność&gt;.json</c>), a gdy ich nie ma — <c>zrodla.json</c> umiejętności; zapisuje zawsze
/// do pliku użytkownika (folderu umiejętności nie zmienia). „Zapisz i pobierz” od razu ściąga pliki do
/// <c>%LOCALAPPDATA%\LokalneAI\wiedza\&lt;umiejętność&gt;\zrodla\</c>; potem aktualizują się same co 6 godzin.
/// </summary>
public partial class SourcesWindow : Window
{
    private readonly ObservableCollection<SourceRow> _rows = new();
    private readonly List<KnowledgeSource> _original;
    private readonly string _profileName;
    private readonly ObservableCollection<string> _diskPaths = new();
    private readonly Action<List<string>>? _saveDiskPaths;

    /// <summary>
    /// <paramref name="diskPaths"/> i <paramref name="saveDiskPaths"/>: pliki i foldery na dysku tej umiejętności
    /// (<see cref="AppSettings.DiskKnowledge"/>); null = bez tej sekcji (np. kontrola bez klikania).
    /// </summary>
    public SourcesWindow(string profileName, IEnumerable<string>? diskPaths = null, Action<List<string>>? saveDiskPaths = null)
    {
        InitializeComponent();
        _profileName = profileName;
        _saveDiskPaths = saveDiskPaths;
        foreach (var path in diskPaths ?? [])
        {
            _diskPaths.Add(path);
        }

        DiskList.ItemsSource = _diskPaths;
        Title = "Źródła wiedzy — umiejętność " + profileName;
        IntroText.Text = "Wklej adres repozytorium (ten sam co do „git clone”, np. https://github.com/Firma/Repo.git) i wzorce plików "
            + "z dokumentacją: README.md; docs/**/*.md (** = z podfolderami; puste pole = wszystkie pliki .md). Gałąź może zostać pusta. Pliki trafią do "
            + System.IO.Path.Combine(ProfilesFolder.Locations.KnowledgeFolder(profileName), "zrodla")
            + ", a asystent przeszuka je, gdy czegoś nie wie. Repozytoria prywatne działają, jeśli git na tym komputerze ma do nich dostęp. "
            + "Pojedynczy plik z internetu: wklej jego adres i zostaw pole Pliki puste. Dozwolone są tylko adresy https:// z github.com "
            + "i raw.githubusercontent.com oraz pliki .md, .txt, .json, .csv, .tsv. Lista zapisuje się w Twoich ustawieniach ("
            + ProfilesFolder.Locations.SourcesOverride(profileName) + ") i zastępuje źródła, z którymi umiejętność przyszła.";
        _original = ProfilesFolder.SafeSources(profileName).ToList();
        foreach (var source in _original)
        {
            _rows.Add(new SourceRow
            {
                Adres = source.Repo ?? source.Url ?? "",
                Galaz = source.Branch ?? "",
                Pliki = string.Join("; ", source.Files),
                Original = source,
            });
        }

        if (_rows.Count == 0)
        {
            _rows.Add(new SourceRow());
        }

        Grid.ItemsSource = _rows;
    }

    private void CloseWindow_Click(object sender, RoutedEventArgs e) => Close();

    private void AddDiskPath_Click(object sender, RoutedEventArgs e) => AddDiskPath(DiskPathBox.Text);

    private void BrowseDiskFile_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Plik wiedzy albo glosariusz",
            Filter = "Wiedza i glosariusze (*.txt;*.md;*.tsv;*.csv)|*.txt;*.md;*.tsv;*.csv|Wszystkie pliki|*.*",
        };
        if (dialog.ShowDialog(this) == true)
        {
            AddDiskPath(dialog.FileName);
        }
    }

    private void BrowseDiskFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Folder z wiedzą (pliki .md, .txt, .tsv, .csv)" };
        if (dialog.ShowDialog(this) == true)
        {
            AddDiskPath(dialog.FolderName);
        }
    }

    private void RemoveDiskPath_Click(object sender, RoutedEventArgs e)
    {
        if (DiskList.SelectedItem is string path)
        {
            _diskPaths.Remove(path);
            _saveDiskPaths?.Invoke(_diskPaths.ToList());
            StatusText.Text = "Usunięto ścieżkę. Nowa sesja asystenta już jej nie użyje (kopia na tym komputerze zostaje).";
        }
    }

    /// <summary>Dodaje ścieżkę, zapisuje ją i od razu sprawdza: ile plików, ile par glosariusza (przy okazji robi kopię).</summary>
    private async void AddDiskPath(string? raw)
    {
        var path = (raw ?? "").Trim().Trim('"');
        if (path.Length == 0)
        {
            StatusText.Text = "Wpisz albo wybierz ścieżkę do pliku lub folderu.";
            return;
        }

        if (_saveDiskPaths is null)
        {
            return;
        }

        if (!_diskPaths.Contains(path, StringComparer.OrdinalIgnoreCase))
        {
            _diskPaths.Add(path);
            _saveDiskPaths(_diskPaths.ToList());
        }

        DiskPathBox.Text = "";
        StatusText.Text = "Sprawdzam " + path + "…";
        try
        {
            var (files, terms, notes) = await Task.Run(() =>
            {
                var result = DiskKnowledge.Collect(_profileName, [path], timeout: TimeSpan.FromSeconds(10));
                var glossary = new Glossary();
                foreach (var file in result.Files)
                {
                    glossary.AddFile(file.Path, file.Source);
                }

                return (result.Files.Count, glossary.Count, result.Notes);
            });
            StatusText.Text = "Zapisano. " + (files == 0 ? "" : "Plików: " + files + (terms > 0 ? ", w tym glosariusz: " + terms + " par terminów" : "") + ". ")
                + string.Join(" ", notes) + " Nowa sesja asystenta użyje tej wiedzy.";
        }
        catch (Exception ex)
        {
            StatusText.Text = "Zapisano ścieżkę, ale nie mogę jej odczytać: " + ex.Message;
        }
    }

    private void Add_Click(object sender, RoutedEventArgs e) => _rows.Add(new SourceRow());

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is SourceRow row)
        {
            _rows.Remove(row);
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        Grid.CommitEdit();
        Grid.CommitEdit();
        var sources = _rows.Where(r => !string.IsNullOrWhiteSpace(r.Adres)).Select(ToSource).ToList();
        foreach (var source in sources)
        {
            if (KnowledgeSync.Validate(source) is { } problem)
            {
                StatusText.Text = "Nie zapisałem. " + (source.Repo ?? source.Url) + ": " + problem + ".";
                return;
            }
        }

        try
        {
            // Plik użytkownika — zastępuje zrodla.json umiejętności; folder programu zostaje nietknięty.
            KnowledgeSync.WriteSourcesFile(ProfilesFolder.Locations.SourcesOverride(_profileName), sources);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            StatusText.Text = "Nie zapisałem listy źródeł: " + ex.Message;
            return;
        }

        if (sources.Count == 0)
        {
            StatusText.Text = "Zapisano: umiejętność nie ma źródeł.";
            return;
        }

        SaveButton.IsEnabled = false;
        StatusText.Text = "Pobieram dokumentację…";
        try
        {
            var result = await Task.Run(() => KnowledgeSync.SyncAsync(ProfilesFolder.SyncOptions(_profileName)));
            StatusText.Text = "Gotowe: " + result + ". Nowa sesja asystenta użyje nowych plików.";
        }
        catch (Exception ex)
        {
            StatusText.Text = "Zapisano, ale pobieranie nie powiodło się: " + ex.Message;
        }
        finally
        {
            SaveButton.IsEnabled = true;
        }
    }

    /// <summary>Wiersz z okna → źródło. Adres z wzorcami plików albo bez rozszerzenia pliku to repozytorium git; reszta to pojedynczy plik.</summary>
    internal static KnowledgeSource ToSource(SourceRow row)
    {
        var address = row.Adres.Trim();
        // Link do pliku na stronie GitHuba (…/blob/gałąź/plik) → surowy plik.
        var blob = System.Text.RegularExpressions.Regex.Match(address, @"^https://github\.com/([^/]+)/([^/]+)/blob/(.+)$");
        if (blob.Success)
        {
            address = "https://raw.githubusercontent.com/" + blob.Groups[1].Value + "/" + blob.Groups[2].Value + "/" + blob.Groups[3].Value;
        }

        var files = (row.Pliki ?? "").Split(new[] { ';', ',', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(f => f.Trim()).Where(f => f.Length > 0).ToList();
        var lastSegment = address.TrimEnd('/').Split('/').Last();
        var looksLikeFile = !address.EndsWith(".git", StringComparison.OrdinalIgnoreCase)
            && (address.Contains("raw.githubusercontent.com", StringComparison.OrdinalIgnoreCase) || System.IO.Path.HasExtension(lastSegment))
            && files.Count == 0;
        var source = new KnowledgeSource
        {
            Type = looksLikeFile ? "url" : "git",
            Repo = looksLikeFile ? null : address,
            Url = looksLikeFile ? address : null,
            Branch = string.IsNullOrWhiteSpace(row.Galaz) ? null : row.Galaz.Trim(),
            TokenEnv = row.Original?.TokenEnv,
            Target = row.Original?.Target,
        };
        foreach (var file in files)
        {
            source.Files.Add(file);
        }

        return source;
    }
}

/// <summary>Wiersz tabeli źródeł.</summary>
public sealed class SourceRow
{
    public string Adres { get; set; } = "";

    public string Galaz { get; set; } = "";

    public string Pliki { get; set; } = "";

    /// <summary>Źródło z pliku (zachowuje pola, których okno nie pokazuje: token_env, cel).</summary>
    internal KnowledgeSource? Original { get; set; }
}
