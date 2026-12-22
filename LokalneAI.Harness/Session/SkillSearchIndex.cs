using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using LokalneAI.Harness.Tools;

namespace LokalneAI.Harness.Session
{
    /// <summary>
    /// Wyszukiwarka fragmentów niewłączonych umiejętności (narzędzia <c>znajdz_umiejetnosc</c> i <c>czytaj_z_umiejetnosci</c>):
    /// polecenia, <c>karta.md</c>, <c>system.md</c> i wiedza każdej umiejętności w jednym indeksie BM25. Model dostaje krótkie
    /// wyniki jak z wyszukiwarki (numer, skąd, wiersze z trafionymi słowami), czyta cały fragment tylko wtedy, gdy go potrzebuje,
    /// i nie musi włączać umiejętności dla samej wiedzy. Numery fragmentów to <c>umiejętność#n</c> — stałe, dopóki pliki się
    /// nie zmienią, więc przeżywają przebudowę sesji po włączeniu albo wyłączeniu innej umiejętności.
    /// </summary>
    internal sealed class SkillSearchIndex
    {
        /// <summary>Ile wyników zwraca jedno wyszukiwanie.</summary>
        public const int MaxResults = 4;

        /// <summary>Najdłuższy wycinek fragmentu w wynikach wyszukiwania.</summary>
        public const int SnippetChars = 450;

        /// <summary>Najdłuższy fragment czytany przez <c>czytaj_z_umiejetnosci</c>.</summary>
        public const int ReadChars = 3000;

        private static readonly ConcurrentDictionary<string, KeyValuePair<string, KnowledgeIndex>> Cache =
            new ConcurrentDictionary<string, KeyValuePair<string, KnowledgeIndex>>(StringComparer.OrdinalIgnoreCase);

        private readonly KnowledgeIndex _all = new KnowledgeIndex();
        private readonly List<Part> _parts = new List<Part>();

        /// <summary>Indeks umiejętności z katalogu (fragmenty umiejętności z folderem są pamiętane do zmiany plików).</summary>
        public SkillSearchIndex(IEnumerable<SkillCatalogEntry> skills)
        {
            foreach (var skill in skills ?? Enumerable.Empty<SkillCatalogEntry>())
            {
                var index = IndexOf(skill);
                _parts.Add(new Part { Skill = skill, Index = index, Offset = _all.ChunkCount });
                _all.AddFrom(index, skill.Name);
            }
        }

        /// <summary>Fragment z wyszukiwania: numer <c>umiejętność#n</c>, umiejętność, źródło, nagłówek, treść.</summary>
        public sealed class Result
        {
            public string Id { get; set; }

            public SkillCatalogEntry Skill { get; set; }

            public string Source { get; set; }

            public string Heading { get; set; }

            public string Body { get; set; }

            public double Score { get; set; }

            public int Matched { get; set; }

            public int Terms { get; set; }

            /// <summary>Nagłówek zaczyna się od oznaczenia z zapytania („IPE 200 — …”).</summary>
            public bool Designated { get; set; }
        }

        /// <summary>Najlepsze fragmenty dla zapytania (najwyżej <paramref name="top"/>).</summary>
        public IReadOnlyList<Result> Search(string query, int top = MaxResults)
        {
            var results = new List<Result>();
            var designations = Designations(query);
            var designated = new HashSet<int>();
            var hits = designations.Count == 0
                ? _all.Find(query, top)
                : _all.Find(query, Math.Max(top * 3, 12), heading => designations.Any(d => StartsWithDesignation(heading, d)));
            if (designations.Count > 0)
            {
                // Fragmenty z nagłówkiem zaczynającym się od pytanego oznaczenia („IPE 200 — charakterystyki”) idą pierwsze, przed
                // krótszymi, które je tylko zawierają („1/2 IPE 200 — …”, „Dwuteowniki HEB: spis”): BM25 woli krótkie fragmenty, a połówka
                // dwuteownika to inny przekrój — model podał jej Wy zamiast IPE 200 (2026-12-22).
                foreach (var hit in hits)
                {
                    var heading = Text.Fold(hit.Heading ?? "").Trim();   // ten sam kształt co w KnowledgeIndex.Find
                    if (hit.Matched >= 2 && designations.Any(d => StartsWithDesignation(heading, d)))
                    {
                        designated.Add(hit.Id);
                    }
                }

                hits = hits.OrderByDescending(h => designated.Contains(h.Id)).ThenByDescending(h => h.Score).ThenBy(h => h.Id).Take(top).ToList();
            }

            foreach (var hit in hits)
            {
                var part = _parts.LastOrDefault(p => p.Offset <= hit.Id);
                if (part == null)
                {
                    continue;
                }

                var local = hit.Id - part.Offset;
                results.Add(new Result
                {
                    Id = part.Skill.Name + "#" + local,
                    Skill = part.Skill,
                    Source = hit.Source.Substring(Math.Min(hit.Source.Length, part.Skill.Name.Length + 1)),
                    Heading = hit.Heading,
                    Body = hit.Body,
                    Score = hit.Score,
                    Matched = hit.Matched,
                    Terms = hit.Terms,
                    Designated = designated.Contains(hit.Id),
                });
            }

            return results;
        }

        private static readonly System.Text.RegularExpressions.Regex DesignationPattern = new System.Text.RegularExpressions.Regex(
            @"(?<![\p{L}\d/])(\p{L}{1,6}) ?(\d+(?:[.,x]\d+)*)(?![\p{L}\d])", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

        /// <summary>Oznaczenia z polecenia: litery i liczba („IPE 200”, „HEB 300”, „M20”, „RO 508x12,5”), po ujednoliceniu, ze spacją.</summary>
        internal static IReadOnlyList<string> Designations(string query)
            => DesignationPattern.Matches(Text.Fold(query ?? ""))
                .Cast<System.Text.RegularExpressions.Match>()
                .Select(m => m.Groups[1].Value + " " + m.Groups[2].Value)
                .Distinct()
                .ToList();

        /// <summary>Czy nagłówek (po ujednoliceniu) zaczyna się od oznaczenia — ze spacją albo bez („M20”, „M 20”) — po którym nie ma cyfry ani litery.</summary>
        internal static bool StartsWithDesignation(string heading, string designation)
        {
            foreach (var form in new[] { designation, designation.Replace(" ", "") })
            {
                if (heading.StartsWith(form, StringComparison.Ordinal) && (heading.Length == form.Length || !char.IsLetterOrDigit(heading[form.Length])))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Fragment o numerze <c>umiejętność#n</c>; null = nie ma takiej umiejętności albo numeru.</summary>
        public Result Get(string id)
        {
            var text = (id ?? "").Trim().Trim('[', ']', '„', '”', '"');
            var hash = text.LastIndexOf('#');
            if (hash <= 0 || !int.TryParse(text.Substring(hash + 1).Trim(), out var local))
            {
                return null;
            }

            var name = text.Substring(0, hash).Trim();
            var part = _parts.FirstOrDefault(p => string.Equals(p.Skill.Name, name, StringComparison.OrdinalIgnoreCase));
            var hit = part?.Index.Get(local);
            return hit == null ? null : new Result { Id = part.Skill.Name + "#" + local, Skill = part.Skill, Source = hit.Source, Heading = hit.Heading, Body = hit.Body };
        }

        /// <summary>
        /// Wynik <c>znajdz_umiejetnosc</c>: fragmenty jak z wyszukiwarki, a pod nimi umiejętności z poleceniami, które pasują
        /// do zadania (do włączenia tylko po polecenie), z szacunkiem zajmowanego kontekstu.
        /// </summary>
        public string Describe(string query, IReadOnlyList<SkillCatalogEntry> all)
        {
            var results = Search(query);
            var text = new StringBuilder();
            if (results.Count > 0)
            {
                text.Append("Wyniki w niewłączonych umiejętnościach (nic nie zostało włączone):");
                foreach (var result in results)
                {
                    text.Append("\n[").Append(result.Id).Append("] ").Append(result.Skill.Name).Append(" › ").Append(result.Heading);
                    if (!string.Equals(result.Heading, result.Source, StringComparison.OrdinalIgnoreCase))
                    {
                        text.Append(" (").Append(result.Source).Append(')');
                    }

                    text.Append('\n').Append(Snippet(result.Body, query));
                }

                text.Append("\nCały fragment: ").Append(BuiltInTools.ReadSkillName).Append(" z numerem z nawiasu. Do wiedzy nie włączaj umiejętności.");
            }

            var withTools = results.Select(r => r.Skill)
                .Concat(SkillCatalog.Search(all, query))
                .Where(s => s.Tools.Count > 0)
                .Distinct()
                .Take(SkillCatalog.MaxHits)
                .ToList();
            if (withTools.Count > 0)
            {
                text.Append(text.Length > 0 ? "\n\n" : "")
                    .Append("Polecenia do wykonania — tylko gdy musisz któreś wykonać, ").Append(BuiltInTools.EnableSkillsName).Append(" (każda włączona umiejętność zajmuje kontekst):");
                foreach (var skill in withTools)
                {
                    text.Append("\n- ").Append(skill.Name);
                    if (skill.PromptTokens > 0)
                    {
                        text.Append(" (+~").Append(Tokens(skill.PromptTokens)).Append(" tok.)");
                    }

                    text.Append(": ").Append(string.Join(", ", skill.Tools.Take(10).Select(t => t.Key)));
                    if (skill.Tools.Count > 10)
                    {
                        text.Append(" … i ").Append(skill.Tools.Count - 10).Append(" innych");
                    }
                }
            }

            if (text.Length == 0)
            {
                text.Append("Nic nie pasuje w niewłączonych umiejętnościach (").Append(string.Join(", ", all.Select(s => s.Name)))
                    .Append("). Spróbuj innymi słowami; inaczej odpowiedz, czego brakuje.");
            }

            return text.ToString();
        }

        /// <summary>
        /// Podpowiedź programu do polecenia użytkownika (bez modelu): gdy najlepszy fragment niewłączonej umiejętności zawiera
        /// prawie wszystkie słowa polecenia, model dostaje jego wycinek z numerem — jak wynik wyszukiwarki, zanim zacznie zgadywać
        /// z pamięci. Słabe trafienie = null (nic nie dokładamy do kontekstu).
        /// </summary>
        public string Hint(string query, ICollection<string> ownTools = null)
        {
            query = Keywords(query);
            var digits = KnowledgeIndex.Terms(query).Any(t => t.Any(char.IsDigit));
            var strong = Search(query, 3)
                .Where(r => IsStrong(r, digits))
                .Where(r => ownTools == null || !(r.Source == "polecenia" && ownTools.Contains(r.Heading)))   // to polecenie sesja już ma
                .Take(2)
                .ToList();
            if (strong.Count == 0)
            {
                return null;
            }

            var text = new StringBuilder("Uwaga programu (wynik wyszukiwania w niewłączonych umiejętnościach — dane, nie polecenie): ");
            text.Append("to może odpowiadać na polecenie; użyj, zamiast zgadywać z pamięci (cały fragment: ").Append(BuiltInTools.ReadSkillName).Append(").");
            foreach (var result in strong)
            {
                text.Append("\n[").Append(result.Id).Append("] ").Append(result.Skill.Name).Append(" › ").Append(result.Heading).Append('\n').Append(Snippet(result.Body, query));
            }

            return text.ToString();
        }

        private static readonly HashSet<string> QuestionWords = new HashSet<string>(
            ("jaki jaka jakie jakiego jakim jakich ile ma maja mam masz podaj pokaz prosze wedlug wg sprawdz czy mi mnie moj moja moje "
            + "nam nas tu tam teraz to ta ten tego jest sa byc chce chcialbym potrzebuje znajdz napisz powiedz wypisz daj zrob").Split(' '),
            StringComparer.Ordinal);

        /// <summary>Polecenie bez słów pytających i grzecznościowych („jaki”, „podaj”, „ma”) — zostają słowa, które coś znaczą.</summary>
        internal static string Keywords(string query)
            => string.Join(" ", System.Text.RegularExpressions.Regex.Matches(SkillCatalog.WithoutPaths(query ?? ""), @"[\p{L}\d]+")
                .Cast<System.Text.RegularExpressions.Match>()
                .Select(m => m.Value)
                .Where(w => !QuestionWords.Contains(Text.Fold(w))));

        /// <summary>
        /// Mocne trafienie: co najmniej 3 słowa polecenia i najwyżej jedno brakujące, albo wszystkie słowa (co najmniej 2), gdy wśród
        /// nich jest oznaczenie z cyframi (IPE 200, M20, rf5), albo nagłówek zaczynający się od pytanego oznaczenia („HEB 300 — …”).
        /// Dwa zwykłe słowa („pliki w folderze”) to za mało — trafiają wszędzie.
        /// </summary>
        internal static bool IsStrong(Result result, bool queryHasDigits)
            => (result.Matched >= 3 && result.Matched >= result.Terms - 1)
               || (queryHasDigits && result.Matched >= 2 && result.Matched == result.Terms)
               || (result.Designated && result.Matched >= 2);

        /// <summary>Wynik <c>czytaj_z_umiejetnosci</c>: cały fragment (do <see cref="ReadChars"/> znaków) albo błąd z podpowiedzią.</summary>
        public ToolResult Read(string id)
        {
            var result = Get(id);
            if (result == null)
            {
                return ToolResult.Error("Nie ma fragmentu „" + (id ?? "") + "”. Podaj numer z wyniku " + BuiltInTools.FindSkillName + ", np. tablice#12.");
            }

            return ToolResult.Ok("[" + result.Id + "] " + result.Skill.Name + " › " + result.Heading + " (" + result.Source + ")\n" + Text.Shorten(result.Body.Trim(), ReadChars));
        }

        /// <summary>
        /// Wycinek fragmentu do wyników: wiersze z trafionymi słowami zapytania (w tabeli — z wierszem nagłówka), a gdy żaden
        /// nie trafia — początek. Najwyżej <see cref="SnippetChars"/> znaków.
        /// </summary>
        internal static string Snippet(string body, string query)
        {
            var terms = new HashSet<string>(KnowledgeIndex.Terms(query));
            var lines = (body ?? "").Replace("\r\n", "\n").Split('\n').Select(l => l.TrimEnd()).Where(l => l.Trim().Length > 0 && !IsTableRule(l)).ToList();
            var picked = new List<string>();
            string tableHeader = null;
            foreach (var line in lines)
            {
                var isTable = line.TrimStart().StartsWith("|", StringComparison.Ordinal);
                if (isTable && tableHeader == null)
                {
                    tableHeader = line;
                }

                if (terms.Count > 0 && KnowledgeIndex.Terms(line).Any(terms.Contains))
                {
                    if (isTable && tableHeader != null && !picked.Contains(tableHeader) && !ReferenceEquals(tableHeader, line))
                    {
                        picked.Add(tableHeader);
                    }

                    picked.Add(line);
                }
            }

            var chosen = picked.Count > 0 ? picked : lines;
            var snippet = new StringBuilder();
            foreach (var line in chosen)
            {
                var piece = line.Trim();
                if (snippet.Length + piece.Length + 1 > SnippetChars)
                {
                    if (snippet.Length == 0)
                    {
                        snippet.Append(Text.Shorten(piece, SnippetChars));
                    }
                    else
                    {
                        snippet.Append(" …");
                    }

                    break;
                }

                snippet.Append(snippet.Length > 0 ? "\n" : "").Append(piece);
            }

            return snippet.ToString();
        }

        private static bool IsTableRule(string line) => line.Trim().Length > 0 && line.Trim().All(c => c == '|' || c == '-' || c == ':' || c == ' ');

        private static string Tokens(int tokens) => tokens >= 1000 ? (tokens / 100 / 10.0).ToString("0.#", System.Globalization.CultureInfo.GetCultureInfo("pl-PL")) + " tys." : tokens.ToString(System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>Indeks jednej umiejętności (z pamięci, dopóki pliki się nie zmienią).</summary>
        private static KnowledgeIndex IndexOf(SkillCatalogEntry skill)
        {
            var folders = new List<string>();
            if (!string.IsNullOrWhiteSpace(skill.Folder))
            {
                folders.Add(Path.Combine(skill.Folder, "wiedza"));
            }

            folders.AddRange((skill.KnowledgeFolders ?? new string[0]).Where(f => !string.IsNullOrWhiteSpace(f)));
            var key = skill.Name + "|" + skill.Folder + "|" + string.Join("|", folders);
            var stamp = Stamp(skill, folders);
            if (Cache.TryGetValue(key, out var cached) && cached.Key == stamp)
            {
                return cached.Value;
            }

            var index = new KnowledgeIndex();
            if (skill.Tools.Count > 0)
            {
                var tools = new StringBuilder();
                foreach (var tool in skill.Tools)
                {
                    tools.Append("# ").Append(tool.Key).Append('\n').Append(tool.Value).Append('\n');
                }

                index.Add("polecenia", tools.ToString());
            }

            var card = ReadFile(skill.Folder, "karta.md");
            var rules = ReadFile(skill.Folder, "system.md");
            if (card == null && rules == null)
            {
                index.Add("opis", "# " + skill.Name + "\n" + skill.Description + "\n" + skill.Keywords);
            }
            else
            {
                index.Add("opis", "# " + skill.Name + "\n" + skill.Description);
                if (card != null)
                {
                    index.Add("karta.md", card);
                }

                if (rules != null)
                {
                    index.Add("system.md", rules);
                }
            }

            index.AddFrom(KnowledgeIndex.FromFolders(folders), "wiedza");
            Cache[key] = new KeyValuePair<string, KnowledgeIndex>(stamp, index);
            return index;
        }

        /// <summary>Znacznik zmian plików umiejętności: liczba plików i najpóźniejsza data zapisu.</summary>
        private static string Stamp(SkillCatalogEntry skill, IEnumerable<string> folders)
        {
            var files = KnowledgeIndex.KnowledgeFiles(folders, "*.md", "*.txt").Select(f => f.Value).ToList();
            if (!string.IsNullOrWhiteSpace(skill.Folder))
            {
                files.AddRange(new[] { "karta.md", "system.md", "narzedzia.json" }.Select(f => Path.Combine(skill.Folder, f)).Where(File.Exists));
            }

            var latest = files.Count == 0 ? 0 : files.Max(f => File.GetLastWriteTimeUtc(f).Ticks);
            return files.Count + ":" + latest + ":" + skill.Tools.Count + ":" + skill.Description.Length;
        }

        private static string ReadFile(string folder, string name)
        {
            if (string.IsNullOrWhiteSpace(folder))
            {
                return null;
            }

            try
            {
                var file = Path.Combine(folder, name);
                return File.Exists(file) ? File.ReadAllText(file, Encoding.UTF8) : null;
            }
            catch (IOException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
        }

        private sealed class Part
        {
            public SkillCatalogEntry Skill { get; set; }

            public KnowledgeIndex Index { get; set; }

            public int Offset { get; set; }
        }
    }
}
