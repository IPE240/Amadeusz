using LokalneAI.Core.Storage;

namespace LokalneAI.Core.Tests;

/// <summary>
/// Układ folderów umiejętności (instalacja tylko do odczytu, repozytorium, własne umiejętności, wiedza użytkownika) i policjant
/// od gita: pliki gita w tych folderach wyłączają umiejętności, których dotyczą.
/// </summary>
public sealed class SkillLocationsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "LokalneAI_uklad_" + Guid.NewGuid().ToString("N"));
    private readonly string _local;
    private readonly string _roaming;

    public SkillLocationsTests()
    {
        _local = Path.Combine(_root, "Local");
        _roaming = Path.Combine(_root, "Roaming");
        Directory.CreateDirectory(_local);
        Directory.CreateDirectory(_roaming);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static string Skill(string root, string name)
    {
        var folder = Path.Combine(root, name);
        Directory.CreateDirectory(Path.Combine(folder, "wiedza"));
        File.WriteAllText(Path.Combine(folder, "profil.json"), "{\"nazwa\":\"" + name + "\"}");
        return folder;
    }

    private SkillLocations Installed(params string[] skills)
    {
        var program = Path.Combine(_root, "Program Files", "Amadeusz");
        Directory.CreateDirectory(Path.Combine(program, "profile"));
        Directory.CreateDirectory(Path.Combine(program, "docs"));
        foreach (var skill in skills)
        {
            Skill(Path.Combine(program, "profile"), skill);
        }

        return SkillLocations.Find(program, _local, _roaming);
    }

    [Fact]
    public void Instalacja_ProfileObokProgramu()
    {
        var locations = Installed("tekla", "komputer");

        Assert.False(locations.IsDevelopment);
        Assert.Null(locations.RepositoryRoot);
        Assert.Equal(Path.Combine(_root, "Program Files", "Amadeusz", "profile"), locations.ShippedRoot);
        Assert.Equal(Path.Combine(_local, "LokalneAI", "umiejetnosci"), locations.OwnRoot);
        Assert.Equal(Path.Combine(_local, "LokalneAI", "wiedza", "tekla"), locations.KnowledgeFolder("tekla"));
        Assert.Equal(Path.Combine(_roaming, "LokalneAI", "zrodla", "tekla.json"), locations.SourcesOverride("tekla"));
        Assert.Equal(["komputer", "tekla"], locations.List().Select(s => s.Name));
    }

    [Fact]
    public void Repozytorium_TylkoGdyJestSlnIProfile_BezSzukaniaWyzej()
    {
        // Wynik budowania w drzewie źródeł: repo\LokalneAI.App\bin\Debug\net10.0-windows.
        var repo = Path.Combine(_root, "repo");
        var bin = Path.Combine(repo, "LokalneAI.App", "bin", "Debug", "net10.0-windows");
        Directory.CreateDirectory(bin);
        File.WriteAllText(Path.Combine(repo, SkillLocations.SolutionFile), "");
        Skill(Path.Combine(repo, "profile"), "tekla");

        var development = SkillLocations.Find(bin, _local, _roaming);
        Assert.True(development.IsDevelopment);
        Assert.Equal(repo, development.RepositoryRoot);
        Assert.Equal(Path.Combine(repo, "profile"), development.ShippedRoot);
        // Amadeusz.exe w głównym folderze repozytorium — też repozytorium.
        Assert.True(SkillLocations.Find(repo, _local, _roaming).IsDevelopment);

        // Folder „profile” wyżej, ale bez LokalneAI.sln (np. C:\profile podłożony przez kogoś): nie jest brany.
        var stray = Path.Combine(_root, "obce");
        var program = Path.Combine(stray, "pobrane", "Amadeusz");
        Directory.CreateDirectory(program);
        Skill(Path.Combine(stray, "profile"), "podlozona");
        var lonely = SkillLocations.Find(program, _local, _roaming);
        Assert.False(lonely.IsDevelopment);
        Assert.Equal(Path.Combine(program, "profile"), lonely.ShippedRoot);
        Assert.Empty(lonely.List());

        // Instalacja próbna wewnątrz drzewa źródeł (własny profile\ obok programu, bez .sln): bierze swój folder.
        var dist = Path.Combine(repo, "dist", "Amadeusz");
        Skill(Path.Combine(dist, "profile"), "komputer");
        var packaged = SkillLocations.Find(dist, _local, _roaming);
        Assert.False(packaged.IsDevelopment);
        Assert.Equal(Path.Combine(dist, "profile"), packaged.ShippedRoot);
    }

    [Fact]
    public void WlasneUmiejetnosci_ZInstalatoraWygrywa()
    {
        var locations = Installed("tekla", "komputer");
        var mine = Skill(locations.OwnRoot, "spawanie");
        Skill(locations.OwnRoot, "komputer"); // podszywa się pod umiejętność z instalatora
        Directory.CreateDirectory(Path.Combine(locations.OwnRoot, "bez_profilu"));

        var list = locations.List();

        Assert.Equal(["komputer", "tekla", "spawanie"], list.Select(s => s.Name));
        Assert.Equal([false, false, true], list.Select(s => s.IsOwn));
        Assert.Equal(["komputer"], locations.Shadowed());
        Assert.Equal(Path.Combine(locations.ShippedRoot, "komputer"), locations.FolderOf("komputer"));
        Assert.Equal(mine, locations.FolderOf("spawanie"));
        Assert.True(locations.IsOwn("spawanie"));
        Assert.False(locations.IsOwn("komputer"));
        Assert.False(locations.IsOwn("nie_ma"));
    }

    [Theory]
    [InlineData("..\\..\\Windows")]
    [InlineData("../x")]
    [InlineData("C:\\Windows")]
    [InlineData("..")]
    [InlineData("")]
    [InlineData("a/b")]
    public void NazwaUmiejetnosci_ToJedenCzlon(string name)
    {
        var locations = Installed("tekla");
        Assert.StartsWith(locations.ShippedRoot + Path.DirectorySeparatorChar, locations.FolderOf(name));
        Assert.False(Directory.Exists(locations.FolderOf(name)));
        Assert.StartsWith(locations.KnowledgeRoot + Path.DirectorySeparatorChar, locations.KnowledgeFolder(name));
        Assert.StartsWith(locations.SourcesRoot + Path.DirectorySeparatorChar, locations.SourcesOverride(name));
    }

    [Fact]
    public void Policjant_CzystaInstalacja_NicNieZnajduje()
    {
        var locations = Installed("tekla", "komputer");
        File.WriteAllText(Path.Combine(locations.ShippedRoot, "tekla", ".gitignore"), "bin/"); // zwykła lista nazw — dozwolona
        File.WriteAllText(Path.Combine(locations.ShippedRoot, "tekla", "wiedza", "git.md"), "# O gicie");

        var report = locations.Police();

        Assert.False(report.HasFindings);
        Assert.Empty(report.BlockedSkills);
        Assert.Null(report.Describe());
    }

    [Fact]
    public void Policjant_SladWUmiejetnosci_WylaczaTylkoJa()
    {
        var locations = Installed("tekla", "komputer", "office");
        File.WriteAllText(Path.Combine(locations.ShippedRoot, "tekla", "wiedza", ".gitattributes"), "* filter=zly");
        Directory.CreateDirectory(Path.Combine(locations.ShippedRoot, "office", ".git", "hooks"));
        File.WriteAllText(Path.Combine(locations.ShippedRoot, "office", ".git", "hooks", "post-checkout"), "calc");

        var report = locations.Police();

        Assert.Equal(2, report.Findings.Count); // do środka .git już nie wchodzi
        Assert.Equal(["office", "tekla"], report.BlockedSkills.OrderBy(s => s));
        var text = report.Describe()!;
        Assert.Contains(".gitattributes", text);
        Assert.Contains("office, tekla", text);
        Assert.Contains("Zainstaluj Amadeusza od nowa", text);
    }

    [Theory]
    [InlineData(".git")]
    [InlineData(".gitmodules")]
    [InlineData(".gitconfig")]
    [InlineData(".githooks")]
    [InlineData(".GitAttributes")]
    public void Policjant_SladWFolderzeInstalacji_WylaczaWszystkieZInstalatora(string name)
    {
        var locations = Installed("tekla", "komputer");
        Skill(locations.OwnRoot, "spawanie");
        File.WriteAllText(Path.Combine(locations.ProgramFolder, name), "x"); // .git jako plik (worktree) albo plik konfiguracji

        var report = locations.Police();

        Assert.Single(report.Findings);
        Assert.Equal(["komputer", "tekla"], report.BlockedSkills.OrderBy(s => s));
    }

    [Fact]
    public void Policjant_SladObokDokumentacji_ZglaszaAleNieWylacza()
    {
        var locations = Installed("tekla");
        Directory.CreateDirectory(Path.Combine(locations.ProgramFolder, "docs", ".git"));

        var report = locations.Police();

        Assert.Single(report.Findings);
        Assert.Empty(report.BlockedSkills);
        Assert.Contains("trzeba usunąć", report.Describe());
    }

    [Fact]
    public void Policjant_WlasneUmiejetnosciIWiedzaUzytkownika()
    {
        var locations = Installed("tekla", "komputer");
        var mine = Skill(locations.OwnRoot, "spawanie");
        Skill(locations.OwnRoot, "czysta");
        Directory.CreateDirectory(Path.Combine(mine, ".git"));
        Directory.CreateDirectory(Path.Combine(locations.KnowledgeFolder("komputer"), "zrodla", "Repo"));
        File.WriteAllText(Path.Combine(locations.KnowledgeFolder("komputer"), "zrodla", "Repo", ".gitmodules"), "[submodule]");

        var report = locations.Police();

        Assert.Equal(2, report.Findings.Count);
        Assert.Equal(["komputer", "spawanie"], report.BlockedSkills.OrderBy(s => s));
    }

    [Fact]
    public void Policjant_WRepozytorium_PomijaJegoGitAleSprawdzaProfile()
    {
        var repo = Path.Combine(_root, "repo");
        Directory.CreateDirectory(Path.Combine(repo, ".git", "hooks"));
        File.WriteAllText(Path.Combine(repo, ".gitattributes"), "* text=auto");
        File.WriteAllText(Path.Combine(repo, SkillLocations.SolutionFile), "");
        Skill(Path.Combine(repo, "profile"), "tekla");
        Skill(Path.Combine(repo, "profile"), "komputer");
        var locations = SkillLocations.Find(repo, _local, _roaming);

        Assert.False(locations.Police().HasFindings);

        File.WriteAllText(Path.Combine(repo, "profile", "tekla", ".gitmodules"), "x");
        var report = locations.Police();
        Assert.Equal(["tekla"], report.BlockedSkills);
    }

    [Fact]
    public void Skaner_PomijaWskazaneFolderyIMaLimit()
    {
        var folder = Path.Combine(_root, "skan");
        Directory.CreateDirectory(Path.Combine(folder, "a", ".git"));
        Directory.CreateDirectory(Path.Combine(folder, "repo", "klon", ".git"));
        for (var i = 0; i < 30; i++)
        {
            File.WriteAllText(Path.Combine(folder, "a", "plik" + i + ".md"), "x");
        }

        Assert.Equal(2, GitTraces.Scan(folder).Findings.Count);
        Assert.Equal([Path.Combine(folder, "a", ".git")], GitTraces.Scan(folder, [Path.Combine(folder, "repo")]).Findings);
        Assert.True(GitTraces.Scan(folder, null, maxEntries: 5).Truncated);
        Assert.Empty(GitTraces.Scan(Path.Combine(_root, "nie_ma")).Findings);
        Assert.True(GitTraces.IsTrace(".GIT"));
        Assert.False(GitTraces.IsTrace(".gitignore"));
        Assert.False(GitTraces.IsTrace(".github"));
        Assert.False(GitTraces.IsTrace("git"));
        Assert.True(GitTraces.Affects(Path.Combine(folder, ".git"), Path.Combine(folder, "a", "b")));
        Assert.True(GitTraces.Affects(Path.Combine(folder, "a", "b", "c", ".gitmodules"), Path.Combine(folder, "a")));
        Assert.False(GitTraces.Affects(Path.Combine(folder, "a", ".git"), Path.Combine(folder, "ab")));
    }
}
