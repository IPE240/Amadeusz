namespace LokalneAI.Core.Storage;

/// <summary>Jedna umiejętność na liście: nazwa (= nazwa folderu), folder i skąd pochodzi.</summary>
public sealed record SkillEntry(string Name, string Folder, bool IsOwn);

/// <summary>
/// Gdzie leżą umiejętności i ich dane (układ z 2026-11-27, ten sam co w instalatorze):
/// <list type="bullet">
/// <item><b>Z instalatora</b> — <c>profile\</c> obok programu (np. <c>%ProgramFiles%\Amadeusz\profile</c>), tylko do odczytu;
/// program niczego tam nie zapisuje.</item>
/// <item><b>Praca z repozytorium</b> — gdy program działa z wyniku budowania w drzewie źródeł (folder nadrzędny ma
/// <c>LokalneAI.sln</c> i <c>profile\</c>), umiejętności to <c>profile\</c> tego repozytorium. Innego szukania w górę nie ma.</item>
/// <item><b>Własne umiejętności</b> użytkownika — <c>%LOCALAPPDATA%\LokalneAI\umiejetnosci\&lt;nazwa&gt;\</c> (ten sam format plików).
/// Umiejętność z instalatora wygrywa z własną o tej samej nazwie.</item>
/// <item><b>Wiedza użytkownika</b> do umiejętności — <c>%LOCALAPPDATA%\LokalneAI\wiedza\&lt;nazwa&gt;\</c>: w <c>zrodla\</c> wiedza pobrana
/// z repozytoriów, poza nim własne notatki <c>.md</c>/<c>.txt</c>.</item>
/// <item><b>Źródła wiedzy użytkownika</b> — <c>%APPDATA%\LokalneAI\zrodla\&lt;nazwa&gt;.json</c>, używane zamiast <c>zrodla.json</c> umiejętności.</item>
/// </list>
/// </summary>
public sealed class SkillLocations
{
    /// <summary>Plik rozwiązania, po którym poznaje się drzewo źródeł.</summary>
    public const string SolutionFile = "LokalneAI.sln";

    private SkillLocations(string programFolder, string shippedRoot, string? repositoryRoot, string localData, string roamingData)
    {
        ProgramFolder = programFolder;
        ShippedRoot = shippedRoot;
        RepositoryRoot = repositoryRoot;
        OwnRoot = Path.Combine(localData, "LokalneAI", "umiejetnosci");
        KnowledgeRoot = Path.Combine(localData, "LokalneAI", "wiedza");
        SourcesRoot = Path.Combine(roamingData, "LokalneAI", "zrodla");
    }

    /// <summary>Folder programu (<c>AppContext.BaseDirectory</c>).</summary>
    public string ProgramFolder { get; }

    /// <summary>Folder umiejętności z instalatora albo z repozytorium (<c>profile\</c>); może nie istnieć.</summary>
    public string ShippedRoot { get; }

    /// <summary>Folder repozytorium przy pracy z drzewa źródeł; null = program zainstalowany.</summary>
    public string? RepositoryRoot { get; }

    /// <summary>Czy program działa z drzewa źródeł (umiejętności z repozytorium, zapisywalne).</summary>
    public bool IsDevelopment => RepositoryRoot is not null;

    /// <summary>Folder własnych umiejętności użytkownika (<c>%LOCALAPPDATA%\LokalneAI\umiejetnosci</c>).</summary>
    public string OwnRoot { get; }

    /// <summary>Folder wiedzy użytkownika (<c>%LOCALAPPDATA%\LokalneAI\wiedza</c>).</summary>
    public string KnowledgeRoot { get; }

    /// <summary>Folder plików źródeł użytkownika (<c>%APPDATA%\LokalneAI\zrodla</c>).</summary>
    public string SourcesRoot { get; }

    /// <summary>
    /// Ustala układ dla programu w <paramref name="programFolder"/>. Kolejność: <c>profile\</c> obok programu (bez
    /// <c>LokalneAI.sln</c> w tym samym folderze) = instalacja; inaczej pierwszy folder w górę z <c>LokalneAI.sln</c> i <c>profile\</c>
    /// = repozytorium; inaczej instalacja z <c>profile\</c> obok programu (choćby go nie było — wtedy lista umiejętności jest pusta).
    /// <paramref name="localData"/> i <paramref name="roamingData"/>: null = foldery użytkownika Windows (testy podają własne).
    /// </summary>
    public static SkillLocations Find(string programFolder, string? localData = null, string? roamingData = null)
    {
        var program = Path.TrimEndingDirectorySeparator(Path.GetFullPath(programFolder));
        localData ??= Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        roamingData ??= Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var beside = Path.Combine(program, "profile");
        string? repository = null;
        if (!Directory.Exists(beside) || File.Exists(Path.Combine(program, SolutionFile)))
        {
            for (var dir = new DirectoryInfo(program); dir is not null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, SolutionFile)) && Directory.Exists(Path.Combine(dir.FullName, "profile")))
                {
                    repository = dir.FullName;
                    break;
                }
            }
        }

        return new SkillLocations(program, repository is null ? beside : Path.Combine(repository, "profile"), repository, localData, roamingData);
    }

    /// <summary>
    /// Umiejętności: najpierw z instalatora (albo repozytorium), potem własne — foldery z <c>profil.json</c>, po nazwie.
    /// Własna o nazwie umiejętności z instalatora jest pomijana (<see cref="Shadowed"/>).
    /// </summary>
    public IReadOnlyList<SkillEntry> List()
    {
        var list = Folders(ShippedRoot).Select(f => new SkillEntry(Path.GetFileName(f), f, false)).ToList();
        var names = list.Select(s => s.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        list.AddRange(Folders(OwnRoot).Where(f => !names.Contains(Path.GetFileName(f))).Select(f => new SkillEntry(Path.GetFileName(f), f, true)));
        return list;
    }

    /// <summary>Własne umiejętności pominięte, bo umiejętność z instalatora ma tę samą nazwę.</summary>
    public IReadOnlyList<string> Shadowed()
    {
        var shipped = Folders(ShippedRoot).Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Folders(OwnRoot).Select(f => Path.GetFileName(f)!).Where(shipped.Contains).ToList();
    }

    /// <summary>
    /// Folder umiejętności o tej nazwie: z instalatora, a gdy takiej nie ma — własnej. Nazwa to jeden człon (bez ukośników i <c>..</c>);
    /// dla nieznanej albo złej nazwy zwraca ścieżkę w folderze z instalatora, której nie ma (wołający dostanie „brak pliku”).
    /// </summary>
    public string FolderOf(string? name)
    {
        var skill = (name ?? "").Trim();
        if (skill.Length == 0 || skill is "." or ".." || skill.IndexOfAny(['\\', '/', ':']) >= 0 || skill.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            return Path.Combine(ShippedRoot, "_nie_ma_takiej_umiejetnosci");
        }

        var shipped = Path.Combine(ShippedRoot, skill);
        if (File.Exists(Path.Combine(shipped, "profil.json")))
        {
            return shipped;
        }

        var own = Path.Combine(OwnRoot, skill);
        return File.Exists(Path.Combine(own, "profil.json")) ? own : shipped;
    }

    /// <summary>Czy umiejętność o tej nazwie jest własna użytkownika (nie z instalatora).</summary>
    public bool IsOwn(string? name)
        => IsInside(OwnRoot, FolderOf(name));

    /// <summary>Folder wiedzy użytkownika do tej umiejętności (<c>…\wiedza\&lt;nazwa&gt;</c>); może nie istnieć.</summary>
    public string KnowledgeFolder(string name) => Path.Combine(KnowledgeRoot, SafeName(name));

    /// <summary>Plik źródeł użytkownika dla tej umiejętności (<c>…\zrodla\&lt;nazwa&gt;.json</c>); może nie istnieć.</summary>
    public string SourcesOverride(string name) => Path.Combine(SourcesRoot, SafeName(name) + ".json");

    /// <summary>
    /// Policjant od gita (<see cref="GitTraces"/>): sprawdza folder programu (tylko w instalacji; w repozytorium jego własny
    /// <c>.git</c> jest na miejscu), folder umiejętności, własne umiejętności i wiedzę użytkownika. Zwraca znaleziska
    /// i nazwy umiejętności, których dotyczą (<see cref="GitPoliceReport.BlockedSkills"/>).
    /// </summary>
    public GitPoliceReport Police(int maxEntries = GitTraces.DefaultMaxEntries)
    {
        var report = new GitPoliceReport();
        var roots = new List<string>();
        if (!IsDevelopment)
        {
            roots.Add(ProgramFolder);
        }

        if (IsDevelopment || !IsInside(ProgramFolder, ShippedRoot))
        {
            roots.Add(ShippedRoot);
        }

        roots.Add(OwnRoot);
        roots.Add(KnowledgeRoot);
        foreach (var root in roots)
        {
            var scan = GitTraces.Scan(root, null, maxEntries);
            report.Findings.AddRange(scan.Findings);
            if (scan.Truncated)
            {
                report.Unchecked.Add(root);
            }
        }

        foreach (var skill in List())
        {
            var folders = new[] { skill.Folder, KnowledgeFolder(skill.Name) };
            if (report.Findings.Any(f => folders.Any(folder => GitTraces.Affects(f, folder))))
            {
                report.BlockedSkills.Add(skill.Name);
            }
        }

        return report;
    }

    private static IEnumerable<string> Folders(string root)
    {
        try
        {
            return Directory.Exists(root)
                ? Directory.GetDirectories(root).Where(d => File.Exists(Path.Combine(d, "profil.json"))).OrderBy(d => Path.GetFileName(d), StringComparer.Ordinal).ToList()
                : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static string SafeName(string? name)
    {
        var text = (name ?? "").Trim();
        return text.Length == 0 || text is "." or ".." || text.IndexOfAny(['\\', '/', ':']) >= 0 || text.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            ? "_"
            : text;
    }

    private static bool IsInside(string parent, string child)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(parent));
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(child));
        return path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>Wynik <see cref="SkillLocations.Police"/>.</summary>
public sealed class GitPoliceReport
{
    /// <summary>Pełne ścieżki znalezionych śladów gita.</summary>
    public List<string> Findings { get; } = [];

    /// <summary>Umiejętności, których nie wolno wczytać (znalezisko w ich folderze, w ich wiedzy albo w folderze nad nimi).</summary>
    public List<string> BlockedSkills { get; } = [];

    /// <summary>Foldery za duże, żeby sprawdzić je w całości.</summary>
    public List<string> Unchecked { get; } = [];

    /// <summary>Czy cokolwiek znaleziono.</summary>
    public bool HasFindings => Findings.Count > 0;

    /// <summary>
    /// Komunikat dla użytkownika po polsku: co znaleziono, które umiejętności są wyłączone i co zrobić. Null, gdy nic nie znaleziono.
    /// </summary>
    public string? Describe(int maxPaths = 12)
    {
        if (!HasFindings)
        {
            return null;
        }

        var lines = new List<string>
        {
            "W folderach Amadeusza są pliki albo foldery gita, których tam być nie może:",
            "",
        };
        lines.AddRange(Findings.Take(maxPaths).Select(f => "  " + f));
        if (Findings.Count > maxPaths)
        {
            lines.Add("  … i " + (Findings.Count - maxPaths) + " więcej (pełna lista: Ustawienia → Umiejętności).");
        }

        lines.Add("");
        lines.Add(BlockedSkills.Count == 0
            ? "Żadna umiejętność nie jest przez to wyłączona, ale te pliki trzeba usunąć."
            : "Wyłączone umiejętności (nie są wczytywane): " + string.Join(", ", BlockedSkills) + ".");
        lines.Add("");
        lines.Add("Takie pliki to instrukcje dla programu git — ktoś mógł je podłożyć. Zainstaluj Amadeusza od nowa z instalatora "
            + "albo usuń te pliki (własne umiejętności i wiedzę: usuń z nich .git, .gitmodules, .gitattributes, .gitconfig, .githooks) i uruchom Amadeusza ponownie.");
        return string.Join(Environment.NewLine, lines);
    }
}
