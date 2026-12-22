using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using LokalneAI.Harness.Tools;

namespace LokalneAI.Harness.Profiles
{
    /// <summary>
    /// Spis poleceń wszystkich umiejętności z folderu <c>profile\</c> jako Markdown — plik <c>docs\polecenia-umiejetnosci.md</c>
    /// dla programistów wtyczek (docs\wtyczki.md). Czyta tylko <c>profil.json</c> i <c>narzedzia.json</c> (bez wiedzy), wynik zależy
    /// wyłącznie od tych plików: foldery po nazwie (porządek porządkowy), polecenia i parametry w kolejności z pliku, końce linii <c>\n</c>.
    /// Zapisuje go <c>LokalneAI.Eval polecenia</c>, a test <c>PoleceniaUmiejetnosciTests</c> porównuje plik w repozytorium z wynikiem.
    /// </summary>
    internal static class SkillReference
    {
        /// <summary>Ścieżka pliku względem folderu repozytorium.</summary>
        internal static readonly string RelativePath = Path.Combine("docs", "polecenia-umiejetnosci.md");

        /// <summary>Polecenie, które odtwarza plik (do nagłówka i komunikatu testu).</summary>
        internal const string RegenerateCommand = "dotnet run --project LokalneAI.Eval -- polecenia";

        /// <summary>
        /// Umiejętności ukryte na liście zakładki Code — lustro <c>ProfilesFolder.Hidden</c> w <c>LokalneAI.App</c> (tablica ma własną
        /// zakładkę). Zmiana tam = zmiana tu.
        /// </summary>
        internal static readonly string[] HiddenSkills = { "whiteboard" };

        /// <summary>Narzędzia wbudowane w kolejności opisu i to, kiedy sesja je dokłada.</summary>
        private static readonly string[][] BuiltIns =
        {
            new[] { BuiltInTools.KnowledgeName, "`narzedzia_wbudowane` w `profil.json`" },
            new[] { BuiltInTools.CalculatorName, "`narzedzia_wbudowane` w `profil.json`" },
            new[] { BuiltInTools.WebSearchName, "`\"internet\": true` w `profil.json`, `HarnessProfile.WithInternet()` i `SessionOptions.Web`" },
            new[] { BuiltInTools.WebFetchName, "jak wyżej" },
            new[] { BuiltInTools.DelegateName, "`SessionOptions.SubAgents` (gospodarz podagentów)" },
            new[] { BuiltInTools.FindSkillName, "`SessionOptions.SkillCatalog` (katalog niewłączonych umiejętności)" },
            new[] { BuiltInTools.EnableSkillsName, "jak wyżej" },
            new[] { BuiltInTools.ReadSkillName, "jak wyżej" },
            new[] { BuiltInTools.DisableSkillsName, "`SessionOptions.SkillCatalog` implementujący `ISkillRemoval`" },
        };

        /// <summary>Folder repozytorium: w górę od <paramref name="start"/> do folderu z <c>LokalneAI.sln</c> i <c>profile\</c>; null = nie ma.</summary>
        internal static string FindRepository(string start)
        {
            var dir = string.IsNullOrEmpty(start) ? null : new DirectoryInfo(start);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "LokalneAI.sln")) && Directory.Exists(Path.Combine(dir.FullName, "profile")))
                {
                    return dir.FullName;
                }

                dir = dir.Parent;
            }

            return null;
        }

        /// <summary>Treść pliku dla umiejętności z <paramref name="profilesFolder"/> (folder <c>profile\</c>).</summary>
        internal static string Generate(string profilesFolder)
        {
            var skills = Directory.GetDirectories(profilesFolder)
                .Where(d => File.Exists(Path.Combine(d, "narzedzia.json")))
                .Select(d => new Skill(d))
                .OrderBy(s => s.Name, StringComparer.Ordinal)
                .ToList();

            var md = new StringBuilder();
            void Line(string text = "") => md.Append(text).Append('\n');

            Line("# Polecenia umiejętności (dokumentacja generowana)");
            Line();
            Line("> **Plik generowany — nie edytuj go ręcznie.** Źródło: foldery `profile\\<umiejętność>\\` (`profil.json`, `narzedzia.json`).");
            Line("> Po zmianie umiejętności odtwórz go w repozytorium: `" + RegenerateCommand + "`. Test `PoleceniaUmiejetnosciTests`");
            Line("> porównuje ten plik z umiejętnościami i nie przechodzi, gdy jest nieaktualny.");
            Line();
            Line("Spis dla programisty wtyczki ([wtyczki.md](wtyczki.md)): jakie polecenia model może wywołać w każdej umiejętności, z jakimi");
            Line("parametrami, i co umiejętność pozwala (chmura, internet). **Polecenia gospodarza** wykonuje program, który osadza bibliotekę");
            Line("(wykonawca `IToolExecutor`) — biblioteka tylko sprawdza argumenty ze schematem i przepuszcza wywołanie przez strażnika");
            Line("bezpieczeństwa. **Narzędzia wbudowane** wykonuje sama biblioteka. Format plików umiejętności: [profile.md](profile.md).");
            Line();
            Line("- **Zmienia** — pole `zmienia_model`: sesja woła `SessionOptions.ConfirmMutation` przed każdym wywołaniem. Wykonawca, który");
            Line("  implementuje `IConfirmingExecutor` (pliki i PowerShell, Office, OCR i PDF), ocenia każde wywołanie sam po argumentach — wtedy");
            Line("  to pole się nie liczy. Program bez okna zgody odmawia każdej zmiany (`ConfirmMutation` zwraca `false`).");
            Line("- **Kończy turę** — pole `konczy_ture`: w trybie `zakonczenie: mieszane` udane wywołanie kończy turę bez kolejnego kroku modelu.");
            Line("- **chmura** — dostawcy w chmurze, którym wolno wysłać rozmowę z tą umiejętnością; bez pola — tylko modele lokalne.");
            Line("  Kilka umiejętności naraz = część wspólna (`HarnessProfile.Combine`).");
            Line("- **narzedzia_sql** — polecenia, których argument `sql` przechodzi dodatkowo przez `SqlGuard` i reguły SQL umiejętności;");
            Line("  wykonuje je `PostgresReadOnlyExecutor` (transakcja READ ONLY).");
            Line();

            Line("## Spis");
            Line();
            Line("| Umiejętność | Polecenia gospodarza | Wbudowane | chmura | internet |");
            Line("|---|---|---|---|---|");
            foreach (var skill in skills)
            {
                Line("| [" + skill.Name + "](#" + skill.Name + ")" + (skill.Hidden ? " (ukryta)" : "")
                    + " | " + skill.HostTools.Count
                    + " | " + Codes(skill.Settings.BuiltInTools)
                    + " | " + Cloud(skill.Settings.CloudProviders)
                    + " | " + YesNo(skill.Settings.Internet) + " |");
            }

            Line();
            Line("## Narzędzia wbudowane");
            Line();
            Line("Wykonuje je biblioteka (`BuiltInTools`); program-gospodarz ich nie obsługuje. Umiejętność włącza `szukaj_wiedzy`");
            Line("i `kalkulator` polem `narzedzia_wbudowane`; pozostałe dokłada sesja według opcji gospodarza.");
            Line();
            Line("| Narzędzie | Opis | Parametry | Kiedy model je ma |");
            Line("|---|---|---|---|");
            foreach (var builtIn in BuiltIns)
            {
                var tool = BuiltInTools.Get(builtIn[0]);
                Line("| `" + tool.Name + "` | " + Cell(tool.Description) + " | " + Parameters(tool.Parameters) + " | " + builtIn[1] + " |");
            }

            foreach (var skill in skills)
            {
                Line();
                Line("## " + skill.Name);
                Line();
                if (skill.Hidden)
                {
                    Line("> Umiejętność ukryta: nie ma jej na liście zakładki Code; okno Amadeusza używa jej tylko w zakładce Whiteboard.");
                    Line();
                }

                Line(string.IsNullOrWhiteSpace(skill.Description) ? "(bez opisu w `profil.json`)" : Cell(skill.Description));
                Line();
                Line("Folder: [profile/" + skill.Name + "](../profile/" + skill.Name + ").");
                Line();
                Line("| Ustawienie | Wartość |");
                Line("|---|---|");
                Line("| `chmura` | " + Cloud(skill.Settings.CloudProviders) + " |");
                Line("| `internet` | " + YesNo(skill.Settings.Internet) + " |");
                Line("| `modele` | " + Codes(skill.Settings.Models) + " |");
                Line("| `zakonczenie` | " + Finish(skill.Settings.Finish) + " |");
                Line("| `max_krokow` | " + skill.Settings.MaxSteps + " |");
                Line("| `narzedzia_wbudowane` | " + Codes(skill.Settings.BuiltInTools) + " |");
                Line("| `narzedzia_sql` | " + Codes(skill.Settings.SqlTools) + " |");
                if (skill.Settings.ForbiddenRelations.Count > 0)
                {
                    Line("| `sql_zabronione` | " + Codes(skill.Settings.ForbiddenRelations) + " |");
                }

                if (skill.Settings.SqlRules.Count > 0)
                {
                    Line("| `sql_reguly` | " + string.Join("; ", skill.Settings.SqlRules.Select(r => "`" + r.When + "` wymaga `" + (r.Requires ?? r.RequiresPattern) + "`")) + " |");
                }

                if (skill.Settings.CheckNumbers)
                {
                    Line("| `sprawdzaj_liczby` | tak |");
                }

                if (!string.IsNullOrWhiteSpace(skill.Settings.Credential))
                {
                    Line("| `poswiadczenie` | `" + skill.Settings.Credential + "` (nazwa wpisu PostgreSQL w Menedżerze poświadczeń okna Amadeusza) |");
                }

                if (!string.IsNullOrWhiteSpace(skill.Settings.ProgramPipe))
                {
                    Line("| `rura` | `" + skill.Settings.ProgramPipe + "` (polecenia wykonuje program " + (skill.Settings.ProgramName ?? skill.Settings.ProgramPipe)
                        + " przez rurę nazwaną na tym komputerze — `ProgramPipeExecutor`) |");
                }

                Line();
                if (skill.HostTools.Count == 0)
                {
                    Line("Bez poleceń gospodarza: sama wiedza i zasady" + (skill.Settings.BuiltInTools.Count > 0 ? " (narzędzia wbudowane wyżej)." : "."));
                    continue;
                }

                Line("| Polecenie | Opis | Parametry | Zmienia | Kończy turę |");
                Line("|---|---|---|---|---|");
                foreach (var tool in skill.HostTools)
                {
                    Line("| `" + tool.Name + "` | " + Cell(tool.Description) + " | " + Parameters(tool.Parameters)
                        + " | " + YesNo(tool.Mutates) + " | " + YesNo(tool.FinishesTurn) + " |");
                }
            }

            return md.ToString();
        }

        private static string Parameters(JsonElement schema)
        {
            if (schema.ValueKind != JsonValueKind.Object || !schema.TryGetProperty("properties", out var properties)
                || properties.ValueKind != JsonValueKind.Object || !properties.EnumerateObject().Any())
            {
                return "—";
            }

            var required = new HashSet<string>(StringComparer.Ordinal);
            if (schema.TryGetProperty("required", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in list.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.String))
                {
                    required.Add(item.GetString());
                }
            }

            var parts = new List<string>();
            foreach (var property in properties.EnumerateObject())
            {
                var info = new List<string> { "`" + TypeOf(property.Value) + "`" };
                if (required.Contains(property.Name))
                {
                    info.Add("wymagany");
                }

                if (property.Value.ValueKind == JsonValueKind.Object)
                {
                    if (property.Value.TryGetProperty("enum", out var values) && values.ValueKind == JsonValueKind.Array)
                    {
                        info.Add("jedna z: " + string.Join(", ", values.EnumerateArray().Select(v => "`" + (v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText()) + "`")));
                    }

                    if (property.Value.TryGetProperty("minimum", out var minimum))
                    {
                        info.Add("od " + minimum.GetRawText());
                    }

                    if (property.Value.TryGetProperty("maximum", out var maximum))
                    {
                        info.Add("do " + maximum.GetRawText());
                    }
                }

                var description = property.Value.ValueKind == JsonValueKind.Object && property.Value.TryGetProperty("description", out var d)
                    && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
                parts.Add("`" + property.Name + "` (" + string.Join(", ", info) + ")" + (string.IsNullOrWhiteSpace(description) ? "" : " — " + Cell(description)));
            }

            return string.Join("<br>", parts);
        }

        private static string TypeOf(JsonElement property)
        {
            if (property.ValueKind != JsonValueKind.Object || !property.TryGetProperty("type", out var type))
            {
                return "dowolny";
            }

            var name = type.ValueKind == JsonValueKind.Array
                ? string.Join("/", type.EnumerateArray().Select(t => t.GetString()))
                : type.GetString();
            if (name == "array" && property.TryGetProperty("items", out var items))
            {
                return "array<" + TypeOf(items) + ">";
            }

            return name;
        }

        private static string Cell(string text)
            => (text ?? "").Replace("\r", "").Replace("\n", " ").Replace("|", "\\|").Replace("*", "\\*").Replace("<", "&lt;").Replace(">", "&gt;").Trim();

        private static string Codes(IEnumerable<string> values)
        {
            var list = (values ?? Enumerable.Empty<string>()).ToList();
            return list.Count == 0 ? "—" : string.Join(", ", list.Select(v => "`" + v + "`"));
        }

        private static string Cloud(IList<string> providers)
            => providers == null || providers.Count == 0 ? "— (tylko modele lokalne)" : Codes(providers);

        private static string YesNo(bool value) => value ? "tak" : "nie";

        private static string Finish(FinishMode mode)
        {
            switch (mode)
            {
                case FinishMode.Auto:
                    return "`auto`";
                case FinishMode.Mixed:
                    return "`mieszane`";
                default:
                    return "`model`";
            }
        }

        /// <summary>Jedna umiejętność: ustawienia, opis i polecenia gospodarza (bez indeksu wiedzy — szybko).</summary>
        private sealed class Skill
        {
            public Skill(string folder)
            {
                Name = Path.GetFileName(folder.TrimEnd('\\', '/'));
                Settings = HarnessProfile.LoadSettings(folder);
                HostTools = HarnessProfile.ReadTools(Path.Combine(folder, "narzedzia.json")).ToList();
                Hidden = HiddenSkills.Contains(Name, StringComparer.OrdinalIgnoreCase);
                var settingsFile = Path.Combine(folder, "profil.json");
                if (File.Exists(settingsFile))
                {
                    using (var document = JsonDocument.Parse(File.ReadAllText(settingsFile, Encoding.UTF8)))
                    {
                        Description = document.RootElement.TryGetProperty("opis", out var opis) && opis.ValueKind == JsonValueKind.String ? opis.GetString() : "";
                    }
                }
            }

            public string Name { get; }

            public string Description { get; } = "";

            public ProfileSettings Settings { get; }

            public IReadOnlyList<ToolDefinition> HostTools { get; }

            public bool Hidden { get; }
        }
    }
}
