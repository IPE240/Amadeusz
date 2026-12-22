using System.Globalization;
using System.Text;
using System.Text.Json;
using LokalneAI.Harness.Session;

/// <summary>
/// <c>LokalneAI.Eval katalog</c>: co dostałby model z wyszukiwarki niewłączonych umiejętności (<c>znajdz_umiejetnosc</c>) i jaką
/// podpowiedź program dokłada sam do polecenia — z punktacją BM25, do strojenia progu „mocnego trafienia”.
/// </summary>
internal static class SkillCatalogEval
{
    public static int Run(string profiles, string phrases, string enabled)
    {
        var on = new HashSet<string>((enabled ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), StringComparer.OrdinalIgnoreCase) { "whiteboard" };
        var entries = Directory.GetDirectories(profiles)
            .Where(d => File.Exists(Path.Combine(d, "profil.json")) && !on.Contains(Path.GetFileName(d)))
            .OrderBy(d => d, StringComparer.OrdinalIgnoreCase)
            .Select(Entry)
            .ToList();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var index = new SkillSearchIndex(entries);
        Console.WriteLine($"Katalog: {entries.Count} umiejętności, indeks w {clock.ElapsedMilliseconds} ms");
        foreach (var phrase in phrases.Split("||", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var keywords = SkillSearchIndex.Keywords(phrase);
            Console.WriteLine();
            Console.WriteLine($"=== „{phrase}” → słowa: {keywords}");
            foreach (var hit in index.Search(keywords, 5))
            {
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "  {0,6:0.00}  {1}/{2} {3}  [{4}] {5} › {6}",
                    hit.Score, hit.Matched, hit.Terms, SkillSearchIndex.IsStrong(hit, KnowledgeIndexTerms(keywords)) ? "MOCNE" : "     ", hit.Id, hit.Skill.Name, hit.Heading));
            }

            var hint = index.Hint(phrase, new HashSet<string> { "pokaz_zawartosc", "utworz_folder", "kopiuj", "przenies", "otworz_w_eksploratorze" });
            Console.WriteLine(hint == null ? "  (bez podpowiedzi programu)" : "  PODPOWIEDŹ (~" + (hint.Length / 4) + " tok.):\n    " + hint.Replace("\n", "\n    "));
        }

        return 0;
    }

    private static bool KnowledgeIndexTerms(string text) => LokalneAI.Harness.Tools.KnowledgeIndex.Terms(text).Any(t => t.Any(char.IsDigit));

    private static SkillCatalogEntry Entry(string folder)
    {
        var name = Path.GetFileName(folder);
        string description = "";
        var tools = new List<KeyValuePair<string, string>>();
        using (var profile = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "profil.json"), Encoding.UTF8)))
        {
            if (profile.RootElement.TryGetProperty("opis", out var opis))
            {
                description = opis.GetString() ?? "";
            }
        }

        var file = Path.Combine(folder, "narzedzia.json");
        if (File.Exists(file))
        {
            using var document = JsonDocument.Parse(File.ReadAllText(file, Encoding.UTF8));
            if (document.RootElement.TryGetProperty("narzedzia", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                foreach (var tool in list.EnumerateArray())
                {
                    if (tool.TryGetProperty("nazwa", out var n) && n.GetString() is { Length: > 0 } toolName)
                    {
                        tools.Add(new KeyValuePair<string, string>(toolName, tool.TryGetProperty("opis", out var o) ? o.GetString() ?? "" : ""));
                    }
                }
            }
        }

        return new SkillCatalogEntry(name, description, tools) { Folder = folder };
    }
}
