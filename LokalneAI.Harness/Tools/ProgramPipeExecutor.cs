using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace LokalneAI.Harness.Tools
{
    /// <summary>Ustawienia wykonawcy <see cref="ProgramPipeExecutor"/>.</summary>
    public sealed class ProgramPipeOptions
    {
        /// <summary>
        /// Nazwa rury nazwanej programu na tym komputerze, bez <c>\\.\pipe\</c>, np. <c>TransmittalMaster.Sterowanie</c>
        /// (pole <c>rura</c> w <c>profil.json</c>). Tylko litery, cyfry, kropka, minus i podkreślenie (<see cref="ProgramPipeExecutor.IsValidPipeName"/>).
        /// </summary>
        public string PipeName { get; set; }

        /// <summary>Nazwa programu w komunikatach dla modelu, np. „TransmittalMaster” (pole <c>program</c> w <c>profil.json</c>).</summary>
        public string ProgramName { get; set; }

        /// <summary>Ile czekać na połączenie z rurą, zanim wykonawca uzna, że program nie działa (domyślnie 3 s).</summary>
        public TimeSpan ConnectTimeout { get; set; } = TimeSpan.FromSeconds(3);

        /// <summary>Ile czekać na odpowiedź programu (domyślnie 30 s).</summary>
        public TimeSpan ReplyTimeout { get; set; } = TimeSpan.FromSeconds(30);

        /// <summary>Najdłuższy tekst odpowiedzi przekazany modelowi; dłuższy jest obcinany (domyślnie 12 000 znaków).</summary>
        public int MaxReplyChars { get; set; } = 12000;
    }

    /// <summary>
    /// Wykonawca, który przekazuje polecenia umiejętności do działającego programu biura przez rurę nazwaną na tym komputerze
    /// (np. TransmittalMaster ustawia widok). Program-gospodarz sam decyduje, co wykona, i odpowiada tekstem dla modelu.
    /// Kontrakt 1: jedno połączenie = jedna linia JSON UTF-8 <c>{"kontrakt":1,"polecenie":"…","argumenty":{…}}</c> i jedna linia odpowiedzi
    /// <c>{"ok":true,"wynik":"…"}</c> albo <c>{"ok":false,"blad":"…"}</c>. Łączy się tylko z rurą na tym komputerze (serwer „.”),
    /// bez portu sieciowego. Okno Amadeusza daje go umiejętności z instalatora, która ma w <c>profil.json</c> pole <c>rura</c>
    /// (<see cref="Profiles.ProfileSettings.ProgramPipe"/>); opis: docs/wtyczki.md, „Droga C”.
    /// </summary>
    public sealed class ProgramPipeExecutor : IToolExecutor
    {
        /// <summary>Wersja kontraktu rury, którą wysyła wykonawca.</summary>
        public const int Contract = 1;

        private static readonly Regex ValidName = new Regex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,99}$", RegexOptions.CultureInvariant);
        private static readonly JsonWriterOptions WriterOptions = new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        private const int MaxReplyBytes = 1024 * 1024;

        private readonly ProgramPipeOptions _options;

        /// <summary>Tworzy wykonawcę. Zła nazwa rury (ukośniki, adres innego komputera, pusta) rzuca <see cref="ArgumentException"/>.</summary>
        public ProgramPipeExecutor(ProgramPipeOptions options)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
            if (!IsValidPipeName(options.PipeName))
            {
                throw new ArgumentException("Nazwa rury może mieć tylko litery, cyfry, kropkę, minus i podkreślenie: " + options.PipeName, nameof(options));
            }
        }

        /// <summary>Nazwa programu w komunikatach: <see cref="ProgramPipeOptions.ProgramName"/> albo nazwa rury.</summary>
        public string ProgramName => string.IsNullOrWhiteSpace(_options.ProgramName) ? _options.PipeName : _options.ProgramName.Trim();

        /// <summary>Czy nazwa nadaje się na rurę na tym komputerze: litery, cyfry, kropka, minus, podkreślenie, do 100 znaków, bez ukośników.</summary>
        public static bool IsValidPipeName(string name) => !string.IsNullOrEmpty(name) && ValidName.IsMatch(name);

        /// <summary>Zapytanie kontraktu 1 dla wywołania: jedna linia JSON bez końca linii.</summary>
        public static string Request(ToolCall call)
        {
            using (var stream = new MemoryStream())
            {
                using (var writer = new Utf8JsonWriter(stream, WriterOptions))
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("kontrakt", Contract);
                    writer.WriteString("polecenie", call.Name);
                    writer.WritePropertyName("argumenty");
                    if (call.Arguments.ValueKind == JsonValueKind.Object)
                    {
                        call.Arguments.WriteTo(writer);
                    }
                    else
                    {
                        writer.WriteStartObject();
                        writer.WriteEndObject();
                    }

                    writer.WriteEndObject();
                }

                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }

        /// <inheritdoc/>
        public async Task<ToolResult> ExecuteAsync(ToolCall call, CancellationToken cancellationToken)
        {
            using (var pipe = new NamedPipeClientStream(".", _options.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous))
            {
                try
                {
                    await pipe.ConnectAsync((int)_options.ConnectTimeout.TotalMilliseconds, cancellationToken).ConfigureAwait(false);
                }
                catch (TimeoutException)
                {
                    return NotRunning();
                }
                catch (IOException)
                {
                    return NotRunning();
                }
                catch (UnauthorizedAccessException)
                {
                    return ToolResult.Error("Program " + ProgramName + " działa na koncie innego użytkownika albo nie pozwala na sterowanie. "
                        + "Powiedz to użytkownikowi.");
                }

                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                {
                    timeout.CancelAfter(_options.ReplyTimeout);
                    string line;
                    try
                    {
                        var request = Encoding.UTF8.GetBytes(Request(call) + "\n");
                        await pipe.WriteAsync(request, 0, request.Length, timeout.Token).ConfigureAwait(false);
                        await pipe.FlushAsync(timeout.Token).ConfigureAwait(false);
                        line = await ReadLineAsync(pipe, timeout.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                    {
                        return ToolResult.Error("Program " + ProgramName + " nie odpowiedział w " + (int)_options.ReplyTimeout.TotalSeconds
                            + " s. Może jest zajęty (np. wczytuje projekt) — spróbuj za chwilę.");
                    }
                    catch (IOException e)
                    {
                        return ToolResult.Error("Połączenie z programem " + ProgramName + " zerwało się: " + e.Message);
                    }

                    return Parse(line);
                }
            }
        }

        private ToolResult NotRunning()
            => ToolResult.Error("Program " + ProgramName + " nie jest uruchomiony (albo ma wyłączone sterowanie z Amadeusza). "
                + "Poproś użytkownika, żeby go otworzył, i spróbuj ponownie.");

        private ToolResult Parse(string line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                return ToolResult.Error("Program " + ProgramName + " zamknął połączenie bez odpowiedzi.");
            }

            try
            {
                using (var document = JsonDocument.Parse(line))
                {
                    var root = document.RootElement;
                    var ok = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("ok", out var flag) && flag.ValueKind == JsonValueKind.True;
                    var text = Text(root, ok ? "wynik" : "blad") ?? (ok ? "Gotowe." : "Program " + ProgramName + " zgłosił błąd bez opisu.");
                    text = Shorten(text);
                    return ok ? ToolResult.Ok(text) : ToolResult.Error(text);
                }
            }
            catch (JsonException)
            {
                return ToolResult.Error("Program " + ProgramName + " odpowiedział niezgodnie z kontraktem rury (to nie JSON).");
            }
        }

        private string Shorten(string text)
            => text.Length <= _options.MaxReplyChars ? text : text.Substring(0, _options.MaxReplyChars) + " … (odpowiedź obcięta)";

        private static string Text(JsonElement root, string name)
            => root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

        // Jedna linia UTF-8 (do znaku końca linii albo zamknięcia rury), najwyżej 1 MB.
        private static async Task<string> ReadLineAsync(Stream pipe, CancellationToken cancellationToken)
        {
            var bytes = new List<byte>();
            var buffer = new byte[4096];
            while (bytes.Count < MaxReplyBytes)
            {
                var read = await pipe.ReadAsync(buffer, 0, buffer.Length, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                var end = Array.IndexOf(buffer, (byte)'\n', 0, read);
                for (var i = 0; i < (end >= 0 ? end : read); i++)
                {
                    bytes.Add(buffer[i]);
                }

                if (end >= 0)
                {
                    break;
                }
            }

            return Encoding.UTF8.GetString(bytes.ToArray()).TrimEnd('\r');
        }
    }
}
