using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace LokalneAI.Harness.Tools
{
    /// <summary>Ustawienia wykonawcy <see cref="ProgramScriptExecutor"/>.</summary>
    public sealed class ProgramScriptOptions
    {
        /// <summary>
        /// Pełna ścieżka skryptu Pythona programu biura (pole <c>skrypt</c> w <c>profil.json</c>), np. <c>C:\ODS\cfd_prezentacja\amadeusz.py</c>.
        /// Musi przejść <see cref="ProgramScriptExecutor.IsValidScriptPath"/>.
        /// </summary>
        public string ScriptPath { get; set; }

        /// <summary>Nazwa programu w komunikatach dla modelu, np. „podgląd CFD” (pole <c>program</c> w <c>profil.json</c>).</summary>
        public string ProgramName { get; set; }

        /// <summary>
        /// Dozwolone foldery: każdy argument-ścieżka (<see cref="SafetyGuard.IsPathParameter"/>) musi w nich leżeć, inaczej wykonawca zwraca błąd
        /// „… jest poza dozwolonymi folderami”, a sesja pyta użytkownika o dostęp (<see cref="IFolderAccess"/>). Pusta lista = żadna ścieżka nie przejdzie.
        /// </summary>
        public IList<string> AllowedRoots { get; set; } = new List<string>();

        /// <summary>
        /// Program Pythona (pełna ścieżka do <c>python.exe</c> albo <c>py.exe</c>); null = poszukaj sam (<see cref="ProgramScriptExecutor.FindPython"/>).
        /// </summary>
        public string Interpreter { get; set; }

        /// <summary>
        /// Ile najdłużej czeka na skrypt (domyślnie 10 minut: polecenie może czekać na okno wyboru folderu albo liczyć kilka minut). Potem zabija
        /// proces razem z potomnymi.
        /// </summary>
        public TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(10);

        /// <summary>Najdłuższy tekst wyniku przekazany modelowi; dłuższy jest obcinany (domyślnie 12 000 znaków).</summary>
        public int MaxReplyChars { get; set; } = 12000;
    }

    /// <summary>
    /// Wykonawca, który przekazuje polecenia umiejętności do skryptu Pythona programu biura (np. podgląd CFD w <c>C:\ODS\cfd_prezentacja</c>).
    /// Kontrakt 1: jedno polecenie = jedno uruchomienie <c>python -X utf8 &lt;skrypt&gt;</c>; na standardowe wejście idzie jedna linia JSON UTF-8
    /// <c>{"kontrakt":1,"polecenie":"…","argumenty":{…}}</c> (ta sama co w <see cref="ProgramPipeExecutor"/>), ze standardowego wyjścia wraca tekst
    /// dla modelu; kod wyjścia 0 = wynik, inny = błąd. Skrypt sam sprawdza argumenty i odpowiada krótkim tekstem po polsku.
    /// Wykonawca nie składa wiersza poleceń z tekstu modelu (argumenty idą tylko w JSON), sprawdza ścieżki w argumentach względem
    /// dozwolonych folderów i nie zna żadnego konkretnego programu. Okno Amadeusza daje go umiejętności z instalatora, która ma
    /// w <c>profil.json</c> pole <c>skrypt</c> (<see cref="Profiles.ProfileSettings.ProgramScript"/>); opis: docs/wtyczki.md, „Droga D”.
    /// </summary>
    public sealed class ProgramScriptExecutor : IToolExecutor, IFolderAccess
    {
        /// <summary>Wersja kontraktu, którą wysyła wykonawca (ta sama co w <see cref="ProgramPipeExecutor.Contract"/>).</summary>
        public const int Contract = ProgramPipeExecutor.Contract;

        private static readonly object PythonGate = new object();
        private static string _foundPython;
        private readonly ProgramScriptOptions _options;

        /// <summary>Tworzy wykonawcę. Zła ścieżka skryptu (niepełna, sieciowa, nie <c>.py</c>) rzuca <see cref="ArgumentException"/>.</summary>
        public ProgramScriptExecutor(ProgramScriptOptions options)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
            if (!IsValidScriptPath(options.ScriptPath))
            {
                throw new ArgumentException("Skrypt musi być pełną ścieżką do pliku .py na tym komputerze: " + options.ScriptPath, nameof(options));
            }

            if (_options.AllowedRoots == null)
            {
                _options.AllowedRoots = new List<string>();
            }
        }

        /// <summary>Nazwa programu w komunikatach: <see cref="ProgramScriptOptions.ProgramName"/> albo nazwa pliku skryptu.</summary>
        public string ProgramName => string.IsNullOrWhiteSpace(_options.ProgramName) ? Path.GetFileName(_options.ScriptPath) : _options.ProgramName.Trim();

        /// <summary>Dodaje folder do dozwolonych (po zgodzie użytkownika w rozmowie, patrz <see cref="IFolderAccess"/>).</summary>
        public bool AllowFolder(string folder) => FolderAccess.AddTo(_options.AllowedRoots, folder);

        /// <summary>
        /// Czy ścieżka nadaje się na skrypt: pełna ścieżka na dysku tego komputera (nie <c>\\serwer\…</c>), z rozszerzeniem <c>.py</c>,
        /// bez znaków maski i bez <c>..</c>.
        /// </summary>
        public static bool IsValidScriptPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || FolderAccess.IsNetworkPath(path) || path.IndexOfAny(new[] { '*', '?', '"', '<', '>', '|' }) >= 0
                || path.Split('\\', '/').Any(p => p == ".."))
            {
                return false;
            }

            try
            {
                return Path.IsPathRooted(path) && path.Length > 3 && path[1] == ':'
                    && string.Equals(Path.GetExtension(path), ".py", StringComparison.OrdinalIgnoreCase);
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        /// <summary>
        /// Szuka Pythona na tym komputerze: <c>python.exe</c> z PATH (bez zaślepki Sklepu Microsoft z <c>WindowsApps</c> i bez środowisk wirtualnych
        /// z <c>pyvenv.cfg</c>), potem typowe foldery
        /// instalacji (<c>%LOCALAPPDATA%\Programs\Python\Python3*</c>, <c>%ProgramFiles%\Python3*</c>, najnowsza wersja), na końcu <c>py.exe</c>.
        /// Null = Pythona nie ma. Wynik jest zapamiętywany do końca życia programu.
        /// </summary>
        public static string FindPython()
        {
            lock (PythonGate)
            {
                if (_foundPython != null && File.Exists(_foundPython))
                {
                    return _foundPython;
                }

                _foundPython = SearchPython();
                return _foundPython;
            }
        }

        private static string SearchPython()
        {
            var path = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';').Select(p => p.Trim().Trim('"')).Where(p => p.Length > 0).ToList();
            foreach (var folder in path)
            {
                if (folder.IndexOf("\\WindowsApps", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    continue; // zaślepka otwiera Sklep Microsoft zamiast uruchomić Pythona
                }

                var candidate = SafeCombine(folder, "python.exe");
                if (candidate != null && File.Exists(candidate) && !IsVirtualEnvironment(folder))
                {
                    return candidate;
                }
            }

            var installs = new List<string>();
            foreach (var root in new[]
            {
                SafeCombine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs\\Python"),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            })
            {
                if (root != null && Directory.Exists(root))
                {
                    try
                    {
                        installs.AddRange(Directory.GetDirectories(root, "Python3*").Select(d => Path.Combine(d, "python.exe")).Where(File.Exists));
                    }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                    {
                        // folder bez dostępu — szukamy dalej
                    }
                }
            }

            var newest = installs.OrderByDescending(p => VersionOf(Path.GetFileName(Path.GetDirectoryName(p)))).FirstOrDefault();
            if (newest != null)
            {
                return newest;
            }

            foreach (var folder in path.Concat(new[] { Environment.GetFolderPath(Environment.SpecialFolder.Windows) }))
            {
                var candidate = SafeCombine(folder, "py.exe");
                if (candidate != null && File.Exists(candidate))
                {
                    return candidate;
                }
            }

            return null;
        }

        /// <summary>
        /// Folder <c>Scripts</c> środowiska wirtualnego (obok jest <c>pyvenv.cfg</c>) — np. projekt, którego venv był aktywny w terminalu, z którego
        /// uruchomiono Amadeusza. Takiego Pythona wykonawca nie bierze: instalacja bibliotek trafiłaby do cudzego projektu.
        /// </summary>
        internal static bool IsVirtualEnvironment(string scriptsFolder)
        {
            try
            {
                var parent = Path.GetDirectoryName(scriptsFolder.TrimEnd('\\', '/'));
                return File.Exists(Path.Combine(scriptsFolder, "pyvenv.cfg")) || (parent != null && File.Exists(Path.Combine(parent, "pyvenv.cfg")));
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        private static int VersionOf(string folderName)
        {
            var digits = new string((folderName ?? "").Skip("Python".Length).TakeWhile(char.IsDigit).ToArray());
            return int.TryParse(digits, out var v) ? v : 0;
        }

        private static string SafeCombine(string folder, string name)
        {
            try
            {
                return string.IsNullOrEmpty(folder) ? null : Path.Combine(folder, name);
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        /// <summary>
        /// Sprawdza argumenty-ścieżki wywołania: muszą być pełne i leżeć w dozwolonych folderach. Null = w porządku, inaczej tekst błędu dla modelu
        /// (dla ścieżki poza folderami w postaci, którą rozpoznaje <see cref="FolderAccess.MissingFolders"/> — sesja zapyta wtedy o dostęp).
        /// </summary>
        public string CheckPaths(ToolCall call)
        {
            if (call?.Arguments.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var roots = PowerShellPolicy.NormalizeRoots(_options.AllowedRoots);
            foreach (var property in call.Arguments.EnumerateObject())
            {
                if (!SafetyGuard.IsPathParameter(call, property.Name))
                {
                    continue;
                }

                var values = property.Value.ValueKind == JsonValueKind.Array
                    ? property.Value.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString())
                    : property.Value.ValueKind == JsonValueKind.String ? new[] { property.Value.GetString() } : Enumerable.Empty<string>();
                foreach (var raw in values)
                {
                    var value = (raw ?? "").Trim().Trim('"', '\'');
                    if (value.Length == 0)
                    {
                        continue;
                    }

                    string full;
                    try
                    {
                        if (!FolderAccess.IsNetworkPath(value) && !(value.Length > 2 && value[1] == ':' && (value[2] == '\\' || value[2] == '/')))
                        {
                            return "BŁĄD: „" + value + "” w polu " + property.Name + " nie jest pełną ścieżką. Podaj całą ścieżkę, np. C:\\Projekty\\Hala.";
                        }

                        full = FolderAccess.FullPath(value);
                    }
                    catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException)
                    {
                        return "BŁĄD: niezrozumiała ścieżka „" + value + "” w polu " + property.Name + ".";
                    }

                    if (!PowerShellPolicy.IsInside(full, roots))
                    {
                        return "BŁĄD: ścieżka " + full + " jest poza dozwolonymi folderami.";
                    }
                }
            }

            return null;
        }

        /// <inheritdoc/>
        public async Task<ToolResult> ExecuteAsync(ToolCall call, CancellationToken cancellationToken)
        {
            var problem = CheckPaths(call);
            if (problem != null)
            {
                return ToolResult.Error(problem);
            }

            if (!File.Exists(_options.ScriptPath))
            {
                return ToolResult.Error("Nie ma skryptu " + _options.ScriptPath + " (" + ProgramName + "). Ten program nie jest zainstalowany na tym komputerze. "
                    + "Powiedz użytkownikowi, co trzeba zainstalować (opis jest w wiedzy tej umiejętności), i zakończ.");
            }

            var python = string.IsNullOrWhiteSpace(_options.Interpreter) ? FindPython() : _options.Interpreter;
            if (python == null || !File.Exists(python))
            {
                return ToolResult.Error("Na tym komputerze nie ma Pythona, a " + ProgramName + " go potrzebuje. Powiedz użytkownikowi: zainstaluj Python 3.12 "
                    + "ze strony python.org (w instalatorze zaznacz „Add python.exe to PATH”), potem zamknij i otwórz Amadeusza. Zakończ.");
            }

            var launcher = string.Equals(Path.GetFileName(python), "py.exe", StringComparison.OrdinalIgnoreCase);
            var start = new ProcessStartInfo(python, (launcher ? "-3 " : "") + "-X utf8 \"" + _options.ScriptPath + "\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = new UTF8Encoding(false),
                StandardErrorEncoding = new UTF8Encoding(false),
                WorkingDirectory = Path.GetDirectoryName(_options.ScriptPath),
            };
            start.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            start.EnvironmentVariables["PYTHONDONTWRITEBYTECODE"] = "1";

            var output = new StringBuilder();
            var errors = new StringBuilder();
            var exited = new TaskCompletionSource<bool>();
            // Koniec strumieni (e.Data == null): WaitForExit(int) na .NET Framework nie czeka na dokończenie czytania wyjścia,
            // więc pod obciążeniem ostatnie wiersze skryptu przychodziły już po odczycie wyniku.
            var outputDone = new TaskCompletionSource<bool>();
            var errorsDone = new TaskCompletionSource<bool>();
            using (var process = new Process { StartInfo = start, EnableRaisingEvents = true })
            {
                process.OutputDataReceived += (s, e) => { if (e.Data == null) outputDone.TrySetResult(true); else Append(output, e.Data); };
                process.ErrorDataReceived += (s, e) => { if (e.Data == null) errorsDone.TrySetResult(true); else Append(errors, e.Data); };
                process.Exited += (s, e) => exited.TrySetResult(true);
                try
                {
                    process.Start();
                }
                catch (Win32Exception e)
                {
                    return ToolResult.Error("Nie udało się uruchomić Pythona (" + python + "): " + e.Message + ". Powiedz to użytkownikowi.");
                }

                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                try
                {
                    var request = Encoding.UTF8.GetBytes(ProgramPipeExecutor.Request(call) + "\n");
                    await process.StandardInput.BaseStream.WriteAsync(request, 0, request.Length, cancellationToken).ConfigureAwait(false);
                    process.StandardInput.Close();
                }
                catch (IOException)
                {
                    // skrypt skończył, zanim przeczytał wejście — wynik i tak powie, co się stało
                }

                var timedOut = false;
                using (cancellationToken.Register(() => exited.TrySetResult(false)))
                {
                    var finished = await Task.WhenAny(exited.Task, Task.Delay(_options.Timeout)).ConfigureAwait(false);
                    if (finished != exited.Task || !exited.Task.Result)
                    {
                        timedOut = finished != exited.Task;
                        PowerShellRunner.KillTree(process);
                    }
                }

                await Task.Run(() => process.WaitForExit(3000)).ConfigureAwait(false);
                await Task.WhenAny(Task.WhenAll(outputDone.Task, errorsDone.Task), Task.Delay(3000)).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (timedOut)
                {
                    return ToolResult.Error(ProgramName + " nie skończył w " + (int)_options.Timeout.TotalMinutes + " min i został zatrzymany. Powiedz to użytkownikowi.");
                }

                string text;
                lock (output)
                {
                    text = output.ToString().Trim();
                }

                string errorText;
                lock (errors)
                {
                    errorText = errors.ToString().Trim();
                }

                var code = process.HasExited ? process.ExitCode : -1;
                if (code == 0)
                {
                    return ToolResult.Ok(Shorten(text.Length > 0 ? text : "OK"));
                }

                if (text.Length == 0 || errorText.IndexOf("Traceback", StringComparison.Ordinal) >= 0)
                {
                    var tail = errorText.Length > 1500 ? "…" + errorText.Substring(errorText.Length - 1500) : errorText;
                    text = (text.Length > 0 ? text + "\n" : "") + "BŁĄD programu " + ProgramName + " (kod " + code + "):\n" + tail
                        + "\nPrzekaż ten komunikat użytkownikowi. Nie zgaduj wyniku.";
                }

                return ToolResult.Error(Shorten(text));
            }
        }

        private string Shorten(string text)
            => text.Length <= _options.MaxReplyChars ? text : text.Substring(0, _options.MaxReplyChars) + "\n… (obcięto)";

        private static void Append(StringBuilder target, string line)
        {
            if (line == null)
            {
                return;
            }

            lock (target)
            {
                if (target.Length < 400000)
                {
                    target.Append(line).Append('\n');
                }
            }
        }
    }
}
