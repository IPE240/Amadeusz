using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace LokalneAI.Harness.Tools
{
    /// <summary>Jedno źródło dokumentacji z <c>zrodla.json</c> profilu. Wartości sprawdza <see cref="KnowledgeSync.Validate"/>.</summary>
    public sealed class KnowledgeSource
    {
        /// <summary><c>git</c> (repozytorium) albo <c>url</c> (pojedynczy plik).</summary>
        public string Type { get; set; }

        /// <summary>
        /// Adres repozytorium, np. <c>https://github.com/Optimal-Design-of-Structures/CDE.git</c>. Tylko <c>https://</c>
        /// i tylko serwery z <see cref="KnowledgeSync.AllowedHosts"/>.
        /// </summary>
        public string Repo { get; set; }

        /// <summary>Gałąź (<c>galaz</c>); null = domyślna gałąź repozytorium. Litery, cyfry i <c>. _ / -</c>, nie od myślnika.</summary>
        public string Branch { get; set; }

        /// <summary>
        /// Wzorce plików w repozytorium, np. <c>docs/*.md</c>, <c>docs/**/*.md</c>, <c>README.md</c>. Względne, bez <c>..</c>,
        /// litery dysku i ukośnika na początku; kopiowane są tylko pliki z <see cref="KnowledgeSync.AllowedExtensions"/>.
        /// </summary>
        public IList<string> Files { get; set; } = new List<string>();

        /// <summary>Adres pliku dla typu <c>url</c> (te same ograniczenia co <see cref="Repo"/>).</summary>
        public string Url { get; set; }

        /// <summary>
        /// Nazwa zmiennej środowiskowej z tokenem (prywatne pliki przez https): tylko <c>GITHUB_TOKEN</c> albo <c>GH_TOKEN</c>
        /// (<see cref="KnowledgeSync.AllowedTokenVariables"/>).
        /// </summary>
        public string TokenEnv { get; set; }

        /// <summary>
        /// Jedna nazwa folderu (typ <c>git</c>) albo pliku (typ <c>url</c>) w <c>wiedza\zrodla\</c> — litery, cyfry i <c>. _ -</c>,
        /// bez ścieżki; domyślnie nazwa repozytorium albo pliku.
        /// </summary>
        public string Target { get; set; }
    }

    /// <summary>Wynik aktualizacji wiedzy.</summary>
    public sealed class KnowledgeSyncResult
    {
        /// <summary>Kiedy aktualizowano.</summary>
        public DateTime Time { get; set; } = DateTime.Now;

        /// <summary>Ile plików dodano albo zmieniono.</summary>
        public int Updated { get; set; }

        /// <summary>Ile plików było aktualnych.</summary>
        public int Unchanged { get; set; }

        /// <summary>Błędy źródeł; błąd jednego źródła nie zatrzymuje pozostałych.</summary>
        public List<string> Errors { get; } = new List<string>();

        /// <summary>Podsumowanie po polsku, np. „zaktualizowano 2, bez zmian 5”.</summary>
        public override string ToString()
            => "zaktualizowano " + Updated + ", bez zmian " + Unchanged + (Errors.Count > 0 ? ", błędy: " + string.Join("; ", Errors) : "");
    }

    /// <summary>Skąd brać źródła i dokąd zapisać wiedzę w <see cref="KnowledgeSync.SyncAsync(KnowledgeSyncOptions, CancellationToken)"/>.</summary>
    public sealed class KnowledgeSyncOptions
    {
        /// <summary>Folder profilu (z <c>zrodla.json</c>). Wymagany.</summary>
        public string ProfileFolder { get; set; }

        /// <summary>Folder na kopie repozytoriów, np. <c>%LOCALAPPDATA%\LokalneAI\repo</c>. Wymagany przy źródłach <c>git</c>.</summary>
        public string CacheFolder { get; set; }

        /// <summary>
        /// Folder wiedzy, do którego trafiają pliki (do jego podfolderu <c>zrodla\</c>). Null = <c>&lt;ProfileFolder&gt;\wiedza</c>.
        /// Gospodarz, którego folder profilu jest tylko do odczytu (program zainstalowany w Program Files), podaje tu folder
        /// użytkownika i ten sam folder przekazuje do <see cref="Profiles.HarnessProfile.Load(string, IEnumerable{string})"/>.
        /// </summary>
        public string KnowledgeFolder { get; set; }

        /// <summary>
        /// Plik źródeł użytkownika (ten sam format co <c>zrodla.json</c>): gdy istnieje, jest używany ZAMIAST <c>zrodla.json</c>
        /// z folderu profilu. Null albo brak pliku = <c>zrodla.json</c> profilu.
        /// </summary>
        public string SourcesOverridePath { get; set; }

        /// <summary>Podstawiony transport HTTP (testy); null = prawdziwa sieć bez samoczynnych przekierowań.</summary>
        internal HttpMessageHandler HttpHandler { get; set; }
    }

    /// <summary>
    /// Automatyczna aktualizacja dokumentacji profilu z repozytoriów (git) i adresów (https).
    /// Pliki trafiają do <c>&lt;profil&gt;\wiedza\zrodla\</c> (albo do <see cref="KnowledgeSyncOptions.KnowledgeFolder"/>) — korzysta
    /// z nich narzędzie <c>szukaj_wiedzy</c>. Nic nie jest kasowane; pliki zmieniają się tylko, gdy w źródle jest nowa treść.
    /// <para>
    /// <c>zrodla.json</c> to dane z zewnątrz (plik umiejętności), a aktualizacja idzie bez pytania użytkownika i poza strażnikiem,
    /// dlatego każde źródło przechodzi przez <see cref="Validate"/>: tylko <c>https://</c> i serwery z <see cref="AllowedHosts"/>,
    /// zapis tylko wewnątrz folderu wiedzy, tylko pliki tekstowe (<see cref="AllowedExtensions"/>), z limitami rozmiaru,
    /// token tylko z <see cref="AllowedTokenVariables"/>. Źródło, które nie przechodzi, jest pomijane z błędem w wyniku.
    /// </para>
    /// </summary>
    public static class KnowledgeSync
    {
        /// <summary>Nazwa pliku źródeł w folderze profilu.</summary>
        public const string SourcesFile = "zrodla.json";

        /// <summary>Największy pojedynczy plik wiedzy (5 MB); większy jest pomijany z błędem.</summary>
        public const long MaxFileBytes = 5L * 1024 * 1024;

        /// <summary>Najwięcej bajtów z jednego źródła (50 MB).</summary>
        public const long MaxSourceBytes = 50L * 1024 * 1024;

        /// <summary>Najwięcej plików z jednego źródła.</summary>
        public const int MaxFiles = 2000;

        /// <summary>
        /// Serwery, z których wolno pobierać wiedzę. Lista jest stała w kodzie — <c>zrodla.json</c> ani ustawienia jej nie poszerzą.
        /// </summary>
        public static readonly IReadOnlyList<string> AllowedHosts = new[] { "github.com", "raw.githubusercontent.com" };

        /// <summary>Rozszerzenia plików, które wolno zapisać do wiedzy (sam tekst — nic, co system mógłby uruchomić).</summary>
        public static readonly IReadOnlyList<string> AllowedExtensions = new[] { ".md", ".txt", ".json", ".csv", ".tsv" };

        /// <summary>Zmienne środowiskowe, z których wolno wziąć token (<c>token_env</c>); wysyłany tylko do <see cref="AllowedHosts"/>.</summary>
        public static readonly IReadOnlyList<string> AllowedTokenVariables = new[] { "GITHUB_TOKEN", "GH_TOKEN" };

        private const string StateFile = ".stan.json";
        private const string HostsText = "dozwolone są tylko adresy https:// z github.com i raw.githubusercontent.com (lista jest stała w programie)";
        private static readonly Regex UrlPattern = new Regex(@"^https://[A-Za-z0-9._~/%+=?&-]+$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex BranchPattern = new Regex(@"^[A-Za-z0-9._/-]+$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex NamePattern = new Regex(@"^[A-Za-z0-9._-]+$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        /// <summary>
        /// Opcje gita przy każdym wywołaniu: tylko protokół https, bez haków, bez filtrów LFS, bez dowiązań i monitora plików
        /// — repozytorium ani jego konfiguracja nie uruchomią żadnego programu.
        /// </summary>
        internal const string GitHardening = "-c protocol.allow=never -c protocol.https.allow=always -c core.hooksPath=NUL -c core.fsmonitor=false "
            + "-c core.symlinks=false -c filter.lfs.smudge= -c filter.lfs.process= -c filter.lfs.required=false";

        /// <summary>Czyta <c>zrodla.json</c> profilu; brak pliku = pusta lista. Wartości nie są tu sprawdzane (<see cref="Validate"/>).</summary>
        public static IList<KnowledgeSource> ReadSources(string profileFolder)
            => ReadSourcesFile(Path.Combine(profileFolder, SourcesFile));

        /// <summary>
        /// Źródła, które naprawdę zostaną użyte: z pliku użytkownika (<see cref="KnowledgeSyncOptions.SourcesOverridePath"/>),
        /// gdy istnieje, inaczej z <c>zrodla.json</c> profilu.
        /// </summary>
        public static IList<KnowledgeSource> ReadSources(KnowledgeSyncOptions options)
        {
            if (options == null)
            {
                throw new ArgumentNullException(nameof(options));
            }

            return !string.IsNullOrWhiteSpace(options.SourcesOverridePath) && File.Exists(options.SourcesOverridePath)
                ? ReadSourcesFile(options.SourcesOverridePath)
                : ReadSources(options.ProfileFolder ?? "");
        }

        /// <summary>Czyta plik źródeł w formacie <c>zrodla.json</c> spod dowolnej ścieżki; brak pliku = pusta lista.</summary>
        public static IList<KnowledgeSource> ReadSourcesFile(string path)
        {
            var list = new List<KnowledgeSource>();
            if (!File.Exists(path))
            {
                return list;
            }

            using (var document = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8)))
            {
                if (document.RootElement.ValueKind != JsonValueKind.Object
                    || !document.RootElement.TryGetProperty("zrodla", out var array) || array.ValueKind != JsonValueKind.Array)
                {
                    return list;
                }

                foreach (var item in array.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    var source = new KnowledgeSource
                    {
                        Type = Get(item, "typ") ?? (Get(item, "repo") != null ? "git" : "url"),
                        Repo = Get(item, "repo"),
                        Branch = Get(item, "galaz"),
                        Url = Get(item, "url"),
                        TokenEnv = Get(item, "token_env"),
                        Target = Get(item, "cel"),
                    };
                    if (item.TryGetProperty("pliki", out var files) && files.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var file in files.EnumerateArray())
                        {
                            if (file.ValueKind == JsonValueKind.String)
                            {
                                source.Files.Add(file.GetString());
                            }
                        }
                    }

                    list.Add(source);
                }
            }

            return list;
        }

        /// <summary>Zapisuje listę źródeł do <c>zrodla.json</c> profilu. Gdy folder profilu jest tylko do odczytu — <see cref="WriteSourcesFile"/>.</summary>
        public static void WriteSources(string profileFolder, IEnumerable<KnowledgeSource> sources)
            => WriteSourcesFile(Path.Combine(profileFolder, SourcesFile), sources);

        /// <summary>
        /// Zapisuje listę źródeł w formacie <c>zrodla.json</c> pod dowolną ścieżką (np. plik użytkownika z okna „Źródła wiedzy”,
        /// potem <see cref="KnowledgeSyncOptions.SourcesOverridePath"/>). Tworzy folder, gdy go nie ma.
        /// </summary>
        public static void WriteSourcesFile(string path, IEnumerable<KnowledgeSource> sources)
        {
            using (var stream = new MemoryStream())
            {
                using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
                {
                    writer.WriteStartObject();
                    writer.WriteStartArray("zrodla");
                    foreach (var source in sources ?? Enumerable.Empty<KnowledgeSource>())
                    {
                        writer.WriteStartObject();
                        writer.WriteString("typ", string.IsNullOrWhiteSpace(source.Type) ? (string.IsNullOrWhiteSpace(source.Url) ? "git" : "url") : source.Type);
                        WriteIfAny(writer, "repo", source.Repo);
                        WriteIfAny(writer, "galaz", source.Branch);
                        WriteIfAny(writer, "url", source.Url);
                        WriteIfAny(writer, "token_env", source.TokenEnv);
                        WriteIfAny(writer, "cel", source.Target);
                        if (source.Files.Count > 0)
                        {
                            writer.WriteStartArray("pliki");
                            foreach (var file in source.Files.Where(f => !string.IsNullOrWhiteSpace(f)))
                            {
                                writer.WriteStringValue(file.Trim());
                            }

                            writer.WriteEndArray();
                        }

                        writer.WriteEndObject();
                    }

                    writer.WriteEndArray();
                    writer.WriteEndObject();
                }

                var folder = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(folder))
                {
                    Directory.CreateDirectory(folder);
                }

                File.WriteAllText(path, Encoding.UTF8.GetString(stream.ToArray()) + "\n", new UTF8Encoding(false));
            }
        }

        private static void WriteIfAny(Utf8JsonWriter writer, string name, string value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                writer.WriteString(name, value.Trim());
            }
        }

        /// <summary>Czas ostatniej aktualizacji do <c>&lt;profil&gt;\wiedza\zrodla\</c>; null = jeszcze nie było.</summary>
        public static DateTime? LastSync(string profileFolder) => LastSyncIn(Path.Combine(profileFolder, "wiedza"));

        /// <summary>Czas ostatniej aktualizacji do podanego folderu wiedzy (<see cref="KnowledgeSyncOptions.KnowledgeFolder"/>); null = jeszcze nie było.</summary>
        public static DateTime? LastSyncIn(string knowledgeFolder)
        {
            var path = Path.Combine(knowledgeFolder ?? "", "zrodla", StateFile);
            return File.Exists(path) ? File.GetLastWriteTime(path) : (DateTime?)null;
        }

        /// <summary>
        /// Sprawdza jedno źródło: null = w porządku, inaczej opis problemu po polsku (źródło nie zostanie pobrane).
        /// Zasady: adres tylko <c>https://</c> z <see cref="AllowedHosts"/>, bez spacji, cudzysłowów i znaków sterujących; gałąź z liter,
        /// cyfr i <c>. _ / -</c>, nie od myślnika; wzorce plików względne, bez <c>..</c> i litery dysku; <c>cel</c> to jedna nazwa
        /// (bez ścieżki); <c>token_env</c> tylko z <see cref="AllowedTokenVariables"/>.
        /// </summary>
        public static string Validate(KnowledgeSource source)
        {
            if (source == null)
            {
                return "puste źródło";
            }

            if (!string.IsNullOrWhiteSpace(source.TokenEnv) && !AllowedTokenVariables.Contains(source.TokenEnv.Trim(), StringComparer.Ordinal))
            {
                return "token_env może być tylko " + string.Join(" albo ", AllowedTokenVariables) + " (jest „" + Text.Shorten(source.TokenEnv, 40) + "”)";
            }

            if (string.Equals(source.Type, "git", StringComparison.Ordinal))
            {
                var problem = CheckUrl(source.Repo, "repo");
                if (problem != null)
                {
                    return problem;
                }

                if (!string.IsNullOrWhiteSpace(source.Branch) && !IsBranch(source.Branch))
                {
                    return "gałąź może mieć tylko litery, cyfry i znaki . _ / - i nie może zaczynać się od myślnika";
                }

                foreach (var pattern in source.Files ?? new List<string>())
                {
                    problem = CheckPattern(pattern);
                    if (problem != null)
                    {
                        return problem;
                    }
                }

                return string.IsNullOrWhiteSpace(source.Target) ? null : CheckName(source.Target, "cel");
            }

            if (!string.Equals(source.Type, "url", StringComparison.Ordinal))
            {
                return "nieznany typ źródła „" + Text.Shorten(source.Type ?? "", 20) + "” (git albo url)";
            }

            var urlProblem = CheckUrl(source.Url, "url");
            if (urlProblem != null)
            {
                return urlProblem;
            }

            var fileName = UrlFileName(source);
            return CheckName(fileName, string.IsNullOrWhiteSpace(source.Target) ? "nazwa pliku z adresu" : "cel")
                ?? (HasAllowedExtension(fileName) ? null : "plik wiedzy musi mieć rozszerzenie " + string.Join(", ", AllowedExtensions) + " (jest „" + Text.Shorten(fileName, 60) + "”)");
        }

        /// <summary>Pobiera nowe wersje plików ze wszystkich źródeł profilu do <c>&lt;profil&gt;\wiedza\zrodla\</c>.</summary>
        /// <param name="profileFolder">Folder profilu.</param>
        /// <param name="cacheFolder">Folder na kopie repozytoriów, np. <c>%LOCALAPPDATA%\LokalneAI\repo</c>.</param>
        /// <param name="cancellationToken">Przerwanie.</param>
        public static Task<KnowledgeSyncResult> SyncAsync(string profileFolder, string cacheFolder, CancellationToken cancellationToken = default(CancellationToken))
            => SyncAsync(new KnowledgeSyncOptions { ProfileFolder = profileFolder, CacheFolder = cacheFolder }, cancellationToken);

        /// <summary>
        /// Pobiera nowe wersje plików ze źródeł profilu (albo z pliku użytkownika) do wskazanego folderu wiedzy.
        /// Źródło, które nie przechodzi <see cref="Validate"/>, jest pomijane z wpisem w <see cref="KnowledgeSyncResult.Errors"/>.
        /// </summary>
        public static async Task<KnowledgeSyncResult> SyncAsync(KnowledgeSyncOptions options, CancellationToken cancellationToken = default(CancellationToken))
        {
            if (options == null)
            {
                throw new ArgumentNullException(nameof(options));
            }

            if (string.IsNullOrWhiteSpace(options.ProfileFolder))
            {
                throw new ArgumentException("Brak folderu profilu.", nameof(options));
            }

            var result = new KnowledgeSyncResult();
            var knowledge = string.IsNullOrWhiteSpace(options.KnowledgeFolder) ? Path.Combine(options.ProfileFolder, "wiedza") : options.KnowledgeFolder;
            var targetRoot = Path.GetFullPath(Path.Combine(knowledge, "zrodla"));
            var sources = ReadSources(options);
            foreach (var source in sources)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var label = Text.Shorten(source.Repo ?? source.Url ?? "(bez adresu)", 120);
                var problem = Validate(source);
                if (problem != null)
                {
                    result.Errors.Add(label + ": źródło pominięte — " + problem);
                    continue;
                }

                try
                {
                    if (source.Type == "git")
                    {
                        await SyncGitAsync(source, options.CacheFolder, targetRoot, result, cancellationToken).ConfigureAwait(false);
                    }
                    else
                    {
                        await SyncUrlAsync(source, targetRoot, result, options.HttpHandler, cancellationToken).ConfigureAwait(false);
                    }
                }
                catch (Exception e) when (e is IOException || e is HttpRequestException || e is InvalidOperationException
                    || e is UnauthorizedAccessException || e is System.ComponentModel.Win32Exception || e is TaskCanceledException
                    || e is ArgumentException || e is NotSupportedException)
                {
                    result.Errors.Add(label + ": " + e.Message);
                }
            }

            if (sources.Count == 0)
            {
                return result; // nic do pobrania — nie tworzymy pustych folderów
            }

            Directory.CreateDirectory(targetRoot);
            File.WriteAllText(Path.Combine(targetRoot, StateFile), JsonSerializer.Serialize(new
            {
                czas = result.Time.ToString("s"),
                zaktualizowano = result.Updated,
                bez_zmian = result.Unchanged,
                bledy = result.Errors,
            }, Text.Relaxed), new UTF8Encoding(false));
            return result;
        }

        private static async Task SyncGitAsync(KnowledgeSource source, string cacheFolder, string targetRoot, KnowledgeSyncResult result, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(cacheFolder))
            {
                throw new InvalidOperationException("brak folderu na kopie repozytoriów");
            }

            var repo = source.Repo.Trim();
            var cacheName = CacheName(repo);
            var clone = Path.Combine(cacheFolder, cacheName);
            var branch = string.IsNullOrWhiteSpace(source.Branch) ? null : source.Branch.Trim();
            if (!Directory.Exists(Path.Combine(clone, ".git")))
            {
                Directory.CreateDirectory(cacheFolder);
                await GitAsync(cacheFolder, CloneArguments(repo, branch, cacheName), ct).ConfigureAwait(false);
            }
            else
            {
                // Kopia w folderze podręcznym jest nasza — można ją bez obaw ustawić na stan zdalny.
                var remoteBranch = branch ?? (await GitAsync(clone, "rev-parse --abbrev-ref HEAD", ct).ConfigureAwait(false)).Trim();
                if (!IsBranch(remoteBranch))
                {
                    throw new InvalidOperationException("kopia repozytorium ma nietypową nazwę gałęzi — podaj gałąź w źródle");
                }

                await GitAsync(clone, FetchArguments(repo, remoteBranch), ct).ConfigureAwait(false);
                await GitAsync(clone, "reset --hard FETCH_HEAD", ct).ConfigureAwait(false);
            }

            CopyFromClone(source, clone, Path.Combine(targetRoot, string.IsNullOrWhiteSpace(source.Target) ? RepoName(repo) : source.Target.Trim()), result);
        }

        /// <summary>Argumenty <c>git clone</c>: adres po <c>--</c>, więc nigdy nie zostanie wzięty za opcję.</summary>
        internal static string CloneArguments(string repo, string branch, string folderName)
            => "clone --depth 1 --no-tags " + (branch != null ? "--branch " + branch + " " : "") + "-- " + repo + " " + folderName;

        /// <summary>Argumenty <c>git fetch</c>: z adresu źródła (nie z <c>origin</c> zapisanego w kopii), adres po <c>--</c>.</summary>
        internal static string FetchArguments(string repo, string branch)
            => "fetch --depth 1 --no-tags -- " + repo + " " + branch;

        /// <summary>
        /// Kopiuje z kopii repozytorium pliki pasujące do wzorców źródła do folderu docelowego: tylko dozwolone rozszerzenia,
        /// bez niczego z segmentem zaczynającym się od <c>.git</c>, bez dowiązań, w limitach <see cref="MaxFiles"/>,
        /// <see cref="MaxFileBytes"/> i <see cref="MaxSourceBytes"/>.
        /// </summary>
        internal static void CopyFromClone(KnowledgeSource source, string clone, string target, KnowledgeSyncResult result)
        {
            var root = Path.GetFullPath(clone).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var patterns = source.Files != null && source.Files.Count > 0 ? source.Files : new List<string> { "**/*.md" };
            var count = 0;
            long total = 0;
            foreach (var file in patterns.SelectMany(p => Match(root, p)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var relative = file.Substring(root.Length).TrimStart('\\', '/');
                var info = new FileInfo(file);
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    continue; // dowiązanie mogłoby wskazywać plik spoza repozytorium
                }

                if (info.Length > MaxFileBytes)
                {
                    result.Errors.Add(relative + ": pominięty, ponad " + (MaxFileBytes / (1024 * 1024)) + " MB");
                    continue;
                }

                if (++count > MaxFiles)
                {
                    throw new InvalidOperationException("ponad " + MaxFiles + " plików z jednego źródła — zawęź wzorce w polu „pliki”");
                }

                total += info.Length;
                if (total > MaxSourceBytes)
                {
                    throw new InvalidOperationException("ponad " + (MaxSourceBytes / (1024 * 1024)) + " MB z jednego źródła — zawęź wzorce w polu „pliki”");
                }

                WriteIfChanged(File.ReadAllBytes(file), SafeTarget(target, relative), result);
            }
        }

        private static async Task SyncUrlAsync(KnowledgeSource source, string targetRoot, KnowledgeSyncResult result, HttpMessageHandler handler, CancellationToken ct)
        {
            var token = string.IsNullOrWhiteSpace(source.TokenEnv) ? null : Environment.GetEnvironmentVariable(source.TokenEnv.Trim());
            var target = SafeTarget(targetRoot, UrlFileName(source));
            // Bez samoczynnych przekierowań: każdy następny adres przechodzi to samo sprawdzenie, a z tokenem przekierowań nie ma wcale.
            using (var http = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false }, handler == null) { Timeout = TimeSpan.FromSeconds(60) })
            {
                var address = source.Url.Trim();
                for (var hop = 0; ; hop++)
                {
                    using (var request = new HttpRequestMessage(HttpMethod.Get, address))
                    {
                        if (!string.IsNullOrEmpty(token))
                        {
                            request.Headers.TryAddWithoutValidation("Authorization", "token " + token);
                        }

                        using (var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
                        {
                            var status = (int)response.StatusCode;
                            if (status >= 300 && status < 400)
                            {
                                var next = response.Headers.Location;
                                if (!string.IsNullOrEmpty(token))
                                {
                                    throw new HttpRequestException("serwer przekierowuje, a z tokenem przekierowań nie przyjmuję (HTTP " + status + ")");
                                }

                                if (next == null || hop >= 3)
                                {
                                    throw new HttpRequestException("za dużo przekierowań albo brak adresu (HTTP " + status + ")");
                                }

                                address = (next.IsAbsoluteUri ? next : new Uri(new Uri(address), next)).AbsoluteUri;
                                var problem = CheckUrl(address, "przekierowanie");
                                if (problem != null)
                                {
                                    throw new HttpRequestException(problem);
                                }

                                continue;
                            }

                            if (!response.IsSuccessStatusCode)
                            {
                                throw new HttpRequestException("HTTP " + status);
                            }

                            if (response.Content.Headers.ContentLength > MaxFileBytes)
                            {
                                throw new HttpRequestException("plik ma ponad " + (MaxFileBytes / (1024 * 1024)) + " MB");
                            }

                            WriteIfChanged(await ReadLimitedAsync(response.Content, ct).ConfigureAwait(false), target, result);
                            return;
                        }
                    }
                }
            }
        }

        private static async Task<byte[]> ReadLimitedAsync(HttpContent content, CancellationToken ct)
        {
            using (var stream = await content.ReadAsStreamAsync().ConfigureAwait(false))
            using (var memory = new MemoryStream())
            {
                var buffer = new byte[81920];
                int read;
                while ((read = await stream.ReadAsync(buffer, 0, buffer.Length, ct).ConfigureAwait(false)) > 0)
                {
                    memory.Write(buffer, 0, read);
                    if (memory.Length > MaxFileBytes)
                    {
                        throw new HttpRequestException("plik ma ponad " + (MaxFileBytes / (1024 * 1024)) + " MB");
                    }
                }

                return memory.ToArray();
            }
        }

        /// <summary>
        /// Pliki pasujące do wzorca: <c>docs/*.md</c>, <c>docs/**/*.md</c> (z podfolderami), <c>README.md</c> — tylko z wnętrza
        /// <paramref name="root"/>, tylko dozwolone rozszerzenia i bez ścieżek z segmentem zaczynającym się od <c>.git</c>.
        /// Zły wzorzec (<c>..</c>, litera dysku, ukośnik na początku) = nic.
        /// </summary>
        internal static IEnumerable<string> Match(string root, string pattern)
        {
            if (CheckPattern(pattern) != null)
            {
                return Enumerable.Empty<string>();
            }

            var rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var normalized = pattern.Trim().Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
            var recursive = normalized.Contains("**");
            normalized = normalized.Replace("**" + Path.DirectorySeparatorChar, "").Replace("**", "");
            var folder = Path.GetDirectoryName(normalized) ?? "";
            var filePattern = Path.GetFileName(normalized);
            var directory = Path.GetFullPath(Path.Combine(rootFull, folder));
            if (!IsInside(rootFull, directory) || !Directory.Exists(directory))
            {
                return Enumerable.Empty<string>();
            }

            return Directory.GetFiles(directory, string.IsNullOrEmpty(filePattern) ? "*" : filePattern, recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly)
                .Select(Path.GetFullPath)
                .Where(f => IsInside(rootFull, f) && HasAllowedExtension(f) && !HasGitSegment(f.Substring(rootFull.Length)));
        }

        /// <summary>
        /// Pełna ścieżka zapisu: po <see cref="Path.GetFullPath(string)"/> musi zostać wewnątrz <paramref name="root"/>, mieć
        /// dozwolone rozszerzenie i żadnego segmentu zaczynającego się od <c>.git</c>; inaczej <see cref="InvalidOperationException"/>.
        /// </summary>
        internal static string SafeTarget(string root, string relative)
        {
            var rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.IsNullOrWhiteSpace(relative) || relative.IndexOf(':') >= 0 || Path.IsPathRooted(relative))
            {
                throw new InvalidOperationException("ścieżka zapisu poza folderem wiedzy: " + Text.Shorten(relative ?? "", 80));
            }

            var full = Path.GetFullPath(Path.Combine(rootFull, relative));
            if (!IsInside(rootFull, full) || full.Length == rootFull.Length)
            {
                throw new InvalidOperationException("ścieżka zapisu poza folderem wiedzy: " + Text.Shorten(relative, 80));
            }

            if (!HasAllowedExtension(full) || HasGitSegment(full.Substring(rootFull.Length)))
            {
                throw new InvalidOperationException("tego pliku nie zapisuję do wiedzy (dozwolone: " + string.Join(", ", AllowedExtensions) + "): " + Text.Shorten(relative, 80));
            }

            return full;
        }

        private static bool IsInside(string rootFull, string full)
            => full.Length == rootFull.Length
                ? string.Equals(full, rootFull, StringComparison.OrdinalIgnoreCase)
                : full.StartsWith(rootFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

        private static bool HasAllowedExtension(string path)
            => AllowedExtensions.Contains(Path.GetExtension(path) ?? "", StringComparer.OrdinalIgnoreCase);

        private static bool HasGitSegment(string relative)
            => relative.Split('\\', '/').Any(s => s.StartsWith(".git", StringComparison.OrdinalIgnoreCase));

        private static bool IsBranch(string branch)
            => BranchPattern.IsMatch(branch) && branch[0] != '-' && branch.IndexOf("..", StringComparison.Ordinal) < 0;

        private static string CheckUrl(string value, string field)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return "brak adresu (" + field + ")";
            }

            var address = value.Trim();
            // Bez spacji, cudzysłowów, znaków sterujących, @ i dwukropka poza „https:” — adres trafia do wiersza poleceń gita.
            if (!UrlPattern.IsMatch(address) || !Uri.TryCreate(address, UriKind.Absolute, out var uri)
                || uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || !string.IsNullOrEmpty(uri.UserInfo)
                || !AllowedHosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase)
                || address.IndexOf("..", StringComparison.Ordinal) >= 0)
            {
                return field + ": " + HostsText;
            }

            return null;
        }

        private static string CheckPattern(string pattern)
        {
            var text = (pattern ?? "").Trim();
            if (text.Length == 0)
            {
                return "pusty wzorzec plików";
            }

            if (text.Any(char.IsControl) || text.IndexOf(':') >= 0 || text[0] == '/' || text[0] == '\\' || text.IndexOf('"') >= 0
                || text.Split('/', '\\').Any(s => s.Trim() == ".."))
            {
                return "wzorzec plików musi być względny, bez „..”, litery dysku i ukośnika na początku (jest „" + Text.Shorten(text, 60) + "”)";
            }

            return null;
        }

        private static string CheckName(string name, string field)
        {
            var text = (name ?? "").Trim();
            if (!NamePattern.IsMatch(text) || text.Trim('.').Length == 0 || text.StartsWith(".git", StringComparison.OrdinalIgnoreCase))
            {
                return field + ": dozwolona jedna nazwa z liter, cyfr i znaków . _ - (bez ścieżki; jest „" + Text.Shorten(text, 60) + "”)";
            }

            return null;
        }

        private static string UrlFileName(KnowledgeSource source)
        {
            if (!string.IsNullOrWhiteSpace(source.Target))
            {
                return source.Target.Trim();
            }

            return Uri.TryCreate((source.Url ?? "").Trim(), UriKind.Absolute, out var uri) ? Path.GetFileName(uri.AbsolutePath) : "";
        }

        private static void WriteIfChanged(byte[] content, string target, KnowledgeSyncResult result)
        {
            if (File.Exists(target) && File.ReadAllBytes(target).SequenceEqual(content))
            {
                result.Unchanged++;
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target));
            File.WriteAllBytes(target, content);
            result.Updated++;
        }

        private static string _gitPath;

        /// <summary>
        /// Pełna ścieżka <c>git.exe</c>: z folderów PATH (tylko pełne ścieżki) albo ze zwykłych miejsc instalacji Gita. Program nie
        /// jest szukany po samej nazwie, bo wtedy Windows zajrzałby najpierw do folderu bieżącego.
        /// </summary>
        private static string GitPath()
        {
            if (_gitPath != null)
            {
                return _gitPath;
            }

            if (Path.DirectorySeparatorChar != '\\')
            {
                return _gitPath = "git";
            }

            var candidates = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')
                .Select(p => p.Trim().Trim('"'))
                .Where(p => p.Length > 0 && Path.IsPathRooted(p))
                .Select(p => Path.Combine(p, "git.exe"))
                .Concat(new[] { "ProgramFiles", "ProgramW6432", "ProgramFiles(x86)", "LOCALAPPDATA" }
                    .Select(Environment.GetEnvironmentVariable)
                    .Where(p => !string.IsNullOrEmpty(p))
                    .SelectMany(p => new[] { Path.Combine(p, "Git", "cmd", "git.exe"), Path.Combine(p, "Programs", "Git", "cmd", "git.exe") }));
            foreach (var candidate in candidates)
            {
                try
                {
                    if (File.Exists(candidate))
                    {
                        return _gitPath = candidate;
                    }
                }
                catch (ArgumentException)
                {
                    // Zły wpis w PATH — następny.
                }
            }

            throw new IOException("nie znalazłem git.exe (zainstaluj Git for Windows albo dodaj go do PATH)");
        }

        private static async Task<string> GitAsync(string workingDirectory, string arguments, CancellationToken ct)
        {
            var verb = arguments.Split(' ')[0];
            var start = new ProcessStartInfo(GitPath(), GitHardening + " " + arguments)
            {
                WorkingDirectory = workingDirectory,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            // Bez pytań o hasło w konsoli i w okienkach: aktualizacja idzie w tle; LFS nie pobiera dużych plików.
            start.EnvironmentVariables["GIT_TERMINAL_PROMPT"] = "0";
            start.EnvironmentVariables["GIT_ASKPASS"] = "";
            start.EnvironmentVariables["SSH_ASKPASS"] = "";
            start.EnvironmentVariables["GCM_INTERACTIVE"] = "never";
            start.EnvironmentVariables["GIT_LFS_SKIP_SMUDGE"] = "1";
            using (var process = Process.Start(start))
            {
                var output = process.StandardOutput.ReadToEndAsync();
                var error = process.StandardError.ReadToEndAsync();
                var finished = await Task.Run(() => process.WaitForExit(120000), ct).ConfigureAwait(false);
                if (!finished)
                {
                    KillTree(process);
                    throw new IOException("git " + verb + ": przekroczono czas");
                }

                if (process.ExitCode != 0)
                {
                    throw new IOException("git " + verb + ": " + Text.Shorten((await error.ConfigureAwait(false)).Trim(), 300));
                }

                return await output.ConfigureAwait(false);
            }
        }

        /// <summary>Kończy gita razem z procesami, które uruchomił (pomocnik https, menedżer poświadczeń); gdy się nie da — sam proces.</summary>
        private static void KillTree(Process process)
        {
            try
            {
                var taskkill = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "taskkill.exe");
                if (File.Exists(taskkill))
                {
                    using (var killer = Process.Start(new ProcessStartInfo(taskkill, "/PID " + process.Id + " /T /F") { UseShellExecute = false, CreateNoWindow = true }))
                    {
                        killer.WaitForExit(5000);
                    }
                }

                if (!process.HasExited)
                {
                    process.Kill();
                }
            }
            catch (Exception e) when (e is InvalidOperationException || e is System.ComponentModel.Win32Exception || e is IOException)
            {
                // Proces już się skończył albo nie da się go zakończyć — błąd „przekroczono czas” i tak wraca do wołającego.
            }
        }

        /// <summary>Nazwa repozytorium z adresu (ostatni człon bez <c>.git</c>) — domyślny podfolder w <c>wiedza\zrodla\</c>.</summary>
        private static string RepoName(string repo)
        {
            var name = repo.TrimEnd('/');
            name = name.Substring(name.LastIndexOfAny(new[] { '/', '\\', ':' }) + 1);
            if (name.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            {
                name = name.Substring(0, name.Length - 4);
            }

            name = string.Concat(name.Select(c => char.IsLetterOrDigit(c) && c < 128 || c == '-' || c == '_' || c == '.' ? c : '_')).TrimStart('.', '-');
            return name.Length == 0 ? "repozytorium" : name;
        }

        /// <summary>
        /// Nazwa kopii w folderze podręcznym: serwer, właściciel i repozytorium (<c>github.com_Firma_Repo</c>), żeby dwa różne
        /// repozytoria o tej samej nazwie nie dzieliły jednej kopii.
        /// </summary>
        internal static string CacheName(string repo)
        {
            var uri = new Uri(repo);
            var text = uri.Host + uri.AbsolutePath.TrimEnd('/');
            if (text.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            {
                text = text.Substring(0, text.Length - 4);
            }

            return string.Concat(text.Select(c => char.IsLetterOrDigit(c) && c < 128 || c == '-' || c == '.' ? c : '_'));
        }

        private static string Get(JsonElement item, string name)
            => item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }
}
