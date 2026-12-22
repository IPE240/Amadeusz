using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using LokalneAI.Harness.Profiles;
using LokalneAI.Harness.Tools;

namespace LokalneAI.Harness.Tests;

/// <summary>
/// Skrypt Pythona programu biura (droga D w docs/wtyczki.md, pole <c>skrypt</c> w profil.json): kontrakt 1 na standardowym wejściu,
/// ścieżki tylko z dozwolonych folderów, parametry-ścieżki z <c>sciezki</c> w narzedzia.json pod strażnikiem i styk z podglądem CFD
/// (umiejętność cfd, skrypt C:\ODS\cfd_prezentacja\amadeusz.py).
/// </summary>
public class ProgramScriptExecutorTests : IDisposable
{
    private readonly string _work = Path.Combine(Path.GetTempPath(), "lai_skrypt_" + Guid.NewGuid().ToString("N"));

    public ProgramScriptExecutorTests() => Directory.CreateDirectory(_work);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_work, true);
        }
        catch (IOException)
        {
        }
    }

    private static readonly ToolDefinition Check = new ToolDefinition("cfd_sprawdz", "Sprawdza folder.",
        "{\"type\":\"object\",\"properties\":{\"folder\":{\"type\":\"string\"},\"model\":{\"type\":\"string\"}},\"required\":[\"folder\"]}")
    {
        PathParameters = new List<string> { "model" },
    };

    private static ToolCall Call(object args) => new ToolCall(Check, Paths.Json(JsonSerializer.Serialize(args)), 1, 1);

    private ProgramScriptExecutor Executor(string script, params string[] roots)
        => new ProgramScriptExecutor(new ProgramScriptOptions { ScriptPath = script, ProgramName = "próba", AllowedRoots = roots.ToList(), Timeout = TimeSpan.FromSeconds(60) });

    private string Script(string body)
    {
        var path = Path.Combine(_work, "skrypt_" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".py");
        File.WriteAllText(path, body, new UTF8Encoding(false));
        return path;
    }

    [Fact]
    public void Srodowisko_wirtualne_nie_jest_brane_za_Pythona_komputera()
    {
        var venvScripts = Path.Combine(_work, "projekt", ".venv", "Scripts");
        var system = Path.Combine(_work, "Python312");
        Directory.CreateDirectory(venvScripts);
        Directory.CreateDirectory(system);
        File.WriteAllText(Path.Combine(_work, "projekt", ".venv", "pyvenv.cfg"), "home = C:\\Python312\n");

        Assert.True(ProgramScriptExecutor.IsVirtualEnvironment(venvScripts));
        Assert.False(ProgramScriptExecutor.IsVirtualEnvironment(system));
    }

    [Theory]
    [InlineData(@"C:\ODS\cfd_prezentacja\amadeusz.py", true)]
    [InlineData(@"D:\programy\a b\skrypt.PY", true)]
    [InlineData(@"amadeusz.py", false)]
    [InlineData(@"\\serwer\udzial\amadeusz.py", false)]
    [InlineData(@"C:\ODS\..\Windows\x.py", false)]
    [InlineData(@"C:\ODS\skrypt.ps1", false)]
    [InlineData(@"C:\ODS\*.py", false)]
    [InlineData("", false)]
    public void Sciezka_skryptu_tylko_pelna_lokalna_i_py(string path, bool ok)
        => Assert.Equal(ok, ProgramScriptExecutor.IsValidScriptPath(path));

    [Fact]
    public void Zla_sciezka_skryptu_nie_tworzy_wykonawcy()
        => Assert.Throws<ArgumentException>(() => Executor(@"\\serwer\x.py"));

    [Fact]
    public void Sciezka_poza_dozwolonymi_daje_blad_ktory_sesja_zamienia_w_pytanie_o_dostep()
    {
        var outside = Path.Combine(Path.GetTempPath(), "lai_obcy_" + Guid.NewGuid().ToString("N"));
        var executor = Executor(Script("print('x')"), _work);

        var problem = executor.CheckPaths(Call(new { folder = outside }));

        Assert.NotNull(problem);
        Assert.Equal(new[] { outside }, FolderAccess.MissingFolders(problem));
        Assert.True(executor.AllowFolder(outside));
        Assert.Null(executor.CheckPaths(Call(new { folder = outside })));
    }

    [Fact]
    public void Parametr_z_listy_sciezki_tez_jest_sprawdzany()
    {
        var outside = Path.Combine(Path.GetTempPath(), "lai_obcy_" + Guid.NewGuid().ToString("N"), "model.rf6");
        var executor = Executor(Script("print('x')"), _work);

        Assert.NotNull(executor.CheckPaths(Call(new { folder = _work, model = outside })));
        Assert.Null(executor.CheckPaths(Call(new { folder = _work, model = Path.Combine(_work, "model.rf6") })));
    }

    [Theory]
    [InlineData("dane")]
    [InlineData(@"..\dane")]
    [InlineData("C:dane")]
    public void Sciezka_niepelna_jest_odrzucana(string path)
        => Assert.Contains("nie jest pełną ścieżką", Executor(Script("print('x')"), _work).CheckPaths(Call(new { folder = path })));

    [Fact]
    public void Strażnik_sprawdza_parametr_z_listy_sciezki_jak_wlasne()
    {
        var guard = new SafetyGuard(new SafetyOptions { WorkingFolder = _work });
        var secret = Environment.ExpandEnvironmentVariables(@"%APPDATA%\LokalneAI\klucze.json");

        Assert.True(SafetyGuard.IsPathParameter(Call(new { folder = _work }), "model"));
        Assert.False(SafetyGuard.IsPathParameter(Call(new { folder = _work }), "tytul"));
        Assert.Equal(SafetyVerdictKind.Block, guard.Check(Call(new { folder = _work, model = secret }), _work, false).Kind);
        Assert.Equal(SafetyVerdictKind.Allow, guard.Check(Call(new { folder = _work, model = Path.Combine(_work, "m.rf6") }), _work, false).Kind);
    }

    [Fact]
    public async Task Skrypt_dostaje_kontrakt_1_na_wejsciu_i_oddaje_tekst()
    {
        if (ProgramScriptExecutor.FindPython() == null)
        {
            return; // brak Pythona na tym komputerze — nie ma czego sprawdzić
        }

        var script = Script("import sys, json\nz = json.loads(sys.stdin.readline())\nprint('WYNIK: ' + z['polecenie'] + ' ' + z['argumenty']['folder'] + ' ' + str(z['kontrakt']) + ' żółć')\n");

        var result = await Executor(script, _work).ExecuteAsync(Call(new { folder = _work }), CancellationToken.None);

        Assert.True(result.Success, result.Text);
        Assert.Equal("WYNIK: cfd_sprawdz " + _work + " 1 żółć", result.Text);
    }

    [Fact]
    public async Task Kod_wyjscia_inny_niz_0_to_blad_z_tekstem_skryptu()
    {
        if (ProgramScriptExecutor.FindPython() == null)
        {
            return; // brak Pythona na tym komputerze — nie ma czego sprawdzić
        }

        var script = Script("import sys\nprint('BŁĄD: nie ma wyników.\\nZRÓB: zapytaj o folder.')\nsys.exit(1)\n");

        var result = await Executor(script, _work).ExecuteAsync(Call(new { folder = _work }), CancellationToken.None);

        Assert.False(result.Success);
        Assert.StartsWith("BŁĄD: nie ma wyników.", result.Text);
        Assert.DoesNotContain("Traceback", result.Text);
    }

    [Fact]
    public async Task Wyjatek_w_skrypcie_wraca_z_koncowka_bledu()
    {
        if (ProgramScriptExecutor.FindPython() == null)
        {
            return; // brak Pythona na tym komputerze — nie ma czego sprawdzić
        }

        var script = Script("raise RuntimeError('zepsute')\n");

        var result = await Executor(script, _work).ExecuteAsync(Call(new { folder = _work }), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains("zepsute", result.Text);
        Assert.Contains("Nie zgaduj wyniku", result.Text);
    }

    [Fact]
    public async Task Za_dlugi_skrypt_jest_zatrzymany()
    {
        if (ProgramScriptExecutor.FindPython() == null)
        {
            return; // brak Pythona na tym komputerze — nie ma czego sprawdzić
        }

        var script = Script("import time\ntime.sleep(30)\n");
        var executor = new ProgramScriptExecutor(new ProgramScriptOptions { ScriptPath = script, AllowedRoots = { _work }, Timeout = TimeSpan.FromSeconds(2) });

        var result = await executor.ExecuteAsync(Call(new { folder = _work }), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains("zatrzymany", result.Text);
    }

    [Fact]
    public async Task Brak_skryptu_to_blad_dla_modelu_bez_uruchamiania()
    {
        var result = await Executor(Path.Combine(_work, "nie_ma.py"), _work).ExecuteAsync(Call(new { folder = _work }), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains("nie jest zainstalowany", result.Text);
    }

    /// <summary>
    /// Styk z podglądem CFD: skrypt, nazwy poleceń i parametry-ścieżki umiejętności cfd. Gdy repozytorium cfd_prezentacja leży
    /// na tym komputerze, nazwy z narzedzia.json muszą być tymi samymi, które zna skrypt (słownik POLECENIA w amadeusz.py).
    /// </summary>
    [Fact]
    public void Umiejetnosc_cfd_mowi_do_skryptu_poleceniami_ktore_skrypt_zna()
    {
        var profile = HarnessProfile.Load(Paths.Profile("cfd"));
        var names = profile.Tools.Where(t => !t.IsBuiltIn).Select(t => t.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();

        Assert.Equal(@"C:\ODS\cfd_prezentacja\amadeusz.py", profile.Settings.ProgramScript);
        Assert.Equal(900, profile.Settings.ProgramScriptTimeoutSeconds);
        Assert.Equal(new[] { "cfd_cisnienie", "cfd_instaluj", "cfd_otworz", "cfd_sektor", "cfd_sektory_wzor", "cfd_sprawdz", "cfd_wybierz_folder", "cfd_wybierz_plik", "cfd_zbuduj_podglad" }, names);
        Assert.Equal(new[] { "cfd_instaluj" }, profile.Tools.Where(t => t.Mutates).Select(t => t.Name).ToArray());
        Assert.Contains("sektory", profile.FindTool("cfd_zbuduj_podglad").PathParameters);
        Assert.All(profile.Tools.Where(t => t.Parameters.TryGetProperty("properties", out var p) && p.TryGetProperty("model", out _)),
            t => Assert.Contains("model", t.PathParameters));
        Assert.Empty(profile.Settings.CloudProviders);
        Assert.False(profile.Settings.Internet);

        if (File.Exists(profile.Settings.ProgramScript))
        {
            var source = File.ReadAllText(profile.Settings.ProgramScript, Encoding.UTF8);
            var match = Regex.Match(source, @"POLECENIA = \{f\.__name__: f for f in \(([^)]*)\)\}");
            Assert.True(match.Success, "amadeusz.py nie ma słownika POLECENIA");
            Assert.Equal(names, match.Groups[1].Value.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).OrderBy(n => n, StringComparer.Ordinal).ToArray());
        }
    }
}
