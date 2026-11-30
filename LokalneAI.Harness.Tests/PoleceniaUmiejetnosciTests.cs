using System.Text;
using LokalneAI.Harness.Profiles;

namespace LokalneAI.Harness.Tests;

/// <summary>
/// docs\polecenia-umiejetnosci.md (spis poleceń umiejętności dla programistów wtyczek, docs\wtyczki.md) jest generowany z folderów
/// <c>profile\</c> przez <c>LokalneAI.Eval polecenia</c>. Test generuje go w pamięci i porównuje z plikiem w repozytorium —
/// zmiana w <c>profil.json</c> albo <c>narzedzia.json</c> bez odtworzenia pliku nie przejdzie.
/// </summary>
public class PoleceniaUmiejetnosciTests
{
    [Fact]
    public void Plik_ZgodnyZUmiejetnosciami()
    {
        var path = Path.Combine(Paths.Root, SkillReference.RelativePath);
        Assert.True(File.Exists(path), "Brak " + SkillReference.RelativePath + ". Uruchom w repozytorium: " + SkillReference.RegenerateCommand);

        var expected = SkillReference.Generate(Path.Combine(Paths.Root, "profile"));
        var actual = File.ReadAllText(path, Encoding.UTF8).Replace("\r\n", "\n");
        if (expected == actual)
        {
            return;
        }

        var expectedLines = expected.Split('\n');
        var actualLines = actual.Split('\n');
        var line = 0;
        while (line < expectedLines.Length && line < actualLines.Length && expectedLines[line] == actualLines[line])
        {
            line++;
        }

        Assert.Fail(SkillReference.RelativePath + " jest nieaktualny (pierwsza różnica w linii " + (line + 1) + "). Po zmianie umiejętności uruchom w repozytorium: "
            + SkillReference.RegenerateCommand + " — i dodaj odtworzony plik do tej samej zmiany.");
    }

    [Fact]
    public void Plik_OpisujeKazdaUmiejetnoscIPolecenie()
    {
        var text = SkillReference.Generate(Path.Combine(Paths.Root, "profile"));
        foreach (var folder in Directory.GetDirectories(Path.Combine(Paths.Root, "profile")).Where(d => File.Exists(Path.Combine(d, "narzedzia.json"))))
        {
            var name = Path.GetFileName(folder);
            Assert.Contains("\n## " + name + "\n", text);
            foreach (var tool in HarnessProfile.Load(folder).Tools.Where(t => !t.IsBuiltIn))
            {
                Assert.Contains("| `" + tool.Name + "` |", text);
            }
        }

        Assert.Contains("(ukryta)", text);                                   // whiteboard — tylko zakładka Whiteboard
        Assert.DoesNotContain("\r", text);                                    // te same bajty na każdym komputerze
        Assert.Equal(text, SkillReference.Generate(Path.Combine(Paths.Root, "profile")));
    }
}
