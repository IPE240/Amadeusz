using System.Text.Json;
using System.Text.RegularExpressions;
using LokalneAI.Harness.Charts;
using LokalneAI.Harness.Llm;
using LokalneAI.Harness.Postgres;
using LokalneAI.Harness.Profiles;
using LokalneAI.Harness.Session;
using LokalneAI.Harness.Tools;
using LokalneAI.Harness.Validation;

namespace LokalneAI.Harness.Tests;

/// <summary>
/// Kontrakt z wtyczką strony CDE (<c>CdeAmadeusz.exe</c> w repozytorium CDE, <c>wtyczki\amadeusz\</c>; opis: docs\wtyczka-cde.md).
/// Test sprawdza dokładnie to, czego wtyczka używa: publiczne API bibliotek, wczytanie umiejętności <c>cde</c> i <c>formatowanie</c>
/// z folderu tylko do odczytu, sesję z klientem Ollamy (podstawiony HTTP) i wykonawcą SQL, blok <c>```wykres</c> i ustawienia
/// umiejętności, na których wtyczka polega. Nie zależy od treści poleceń systemowych ani przykładów.
/// <para>
/// Jeśli ten test trzeba zmienić, to zmiana łamie wtyczkę: wpisz ją do „Zmiany kontraktu” w docs\wtyczka-cde.md (z datą)
/// i daj znać opiekunom CDE. Nie poprawiaj testu po cichu.
/// </para>
/// </summary>
public class WtyczkaCdeKontraktTests
{
    private const string Ja = "11111111-2222-3333-4444-555555555555";

    private static HarnessProfile Load(string root, IEnumerable<string> extraKnowledge = null)
        => HarnessProfile.Combine(new[]
        {
            HarnessProfile.Load(Path.Combine(root, "cde"), extraKnowledge),
            HarnessProfile.Load(Path.Combine(root, "formatowanie")),
        });

    [Fact]
    public void Umiejetnosci_UstawieniaNaKtorychPolegaWtyczka()
    {
        var cde = HarnessProfile.Load(Paths.Profile("cde"));
        var formatting = HarnessProfile.Load(Paths.Profile("formatowanie"));

        // cde: tylko SQL tylko do odczytu, z wbudowanych najwyżej wiedza i kalkulator, bez internetu, chmura tylko Claude.
        var hostTools = cde.Tools.Where(t => !t.IsBuiltIn).ToList();
        Assert.NotEmpty(hostTools);
        Assert.All(hostTools, t => Assert.Contains(t.Name, cde.Settings.SqlTools));
        Assert.All(cde.Tools, t => Assert.False(t.Mutates, t.Name));
        Assert.All(cde.Tools.Where(t => t.IsBuiltIn), t => Assert.Contains(t.Name, new[] { BuiltInTools.KnowledgeName, BuiltInTools.CalculatorName }));
        Assert.False(cde.Settings.Internet);
        Assert.Equal(new[] { "anthropic" }, cde.Settings.CloudProviders);
        Assert.True(cde.Settings.AllowsCloud(null));
        Assert.False(cde.Settings.AllowsCloud("openai"));
        Assert.False(cde.Settings.AllowsCloud("google"));
        Assert.NotEmpty(cde.Settings.ForbiddenRelations);

        // Argument z zapytaniem nazywa się tak, jak czyta go PostgresReadOnlyExecutor.
        var sqlArgument = new PostgresReadOnlyOptions().SqlArgument;
        Assert.All(hostTools, t => Assert.True(t.Parameters.GetProperty("properties").TryGetProperty(sqlArgument, out _), t.Name));

        // formatowanie: same zasady, bez żadnego narzędzia gospodarza; blok ```wykres opisany w zasadach.
        Assert.DoesNotContain(formatting.Tools, t => !t.IsBuiltIn);
        Assert.Contains("```wykres", formatting.SystemText);

        // Razem: najostrzejsze zasady — bez internetu, bez sieci i podagentów, chmura tylko Claude.
        var both = HarnessProfile.Combine(new[] { cde, formatting });
        Assert.Equal(new[] { "cde", "formatowanie" }, both.Parts.Select(p => p.Name));
        Assert.False(both.Settings.Internet);
        Assert.Equal(new[] { "anthropic" }, both.Settings.CloudProviders);
        Assert.DoesNotContain(both.Tools, t => BuiltInTools.IsWeb(t.Name) || BuiltInTools.IsDelegate(t.Name) || BuiltInTools.IsSkillTool(t.Name));
        Assert.Equal(hostTools.Select(t => t.Name), both.Tools.Where(t => !t.IsBuiltIn).Select(t => t.Name));
        Assert.False(string.IsNullOrWhiteSpace(both.SystemText));
        Assert.False(string.IsNullOrWhiteSpace(both.CardText));
    }

    [Fact]
    public void Umiejetnosci_CzytaneZFolderuTylkoDoOdczytu()
    {
        // Wtyczka czyta umiejętności z własnej kopii albo z %ProgramFiles%\Amadeusz\profile — bez prawa zapisu.
        var root = Path.Combine(Path.GetTempPath(), "lokalneai_wtyczka_" + Guid.NewGuid().ToString("N"));
        var extra = Path.Combine(root, "opis_bazy");
        try
        {
            foreach (var name in new[] { "cde", "formatowanie" })
            {
                Copy(Paths.Profile(name), Path.Combine(root, "profile", name));
            }

            Directory.CreateDirectory(extra);
            File.WriteAllText(Path.Combine(extra, "OPIS_KOLUMN.md"), "# Opis kolumn\n\n## project.v_project\n\nKolumna zielonykoliber opisuje projekt.\n");
            var before = Files(root);
            foreach (var file in before)
            {
                File.SetAttributes(file, FileAttributes.ReadOnly);
            }

            var plain = Load(Path.Combine(root, "profile"));
            var withExtra = Load(Path.Combine(root, "profile"), new[] { extra });

            Assert.Equal(before, Files(root));
            Assert.True(withExtra.Knowledge.ChunkCount > plain.Knowledge.ChunkCount);
            Assert.Contains(withExtra.Knowledge.Search("zielonykoliber"), hit => hit.Contains("zielonykoliber"));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                foreach (var file in Files(root))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }

                Directory.Delete(root, true);
            }
        }
    }

    [Fact]
    public async Task Pytanie_OdpowiedzZWykresem()
    {
        var profile = Load(Path.Combine(Paths.Root, "profile"));
        var sqlTool = profile.FindTool(profile.Settings.SqlTools[0]);
        var arguments = new Dictionary<string, string>();
        foreach (var required in sqlTool.Parameters.GetProperty("required").EnumerateArray())
        {
            arguments[required.GetString()] = "liczba projektów w fazach";
        }

        arguments[new PostgresReadOnlyOptions().SqlArgument] = "SELECT p.phase, COUNT(*) AS liczba FROM project.v_project p WHERE '{{ja}}' <> '' GROUP BY p.phase";
        var call = "{\"krok\":\"wywolania\",\"wywolania\":[{\"narzedzie\":\"" + sqlTool.Name + "\",\"argumenty\":" + JsonSerializer.Serialize(arguments) + "}]}";
        var answer = "{\"krok\":\"odpowiedz\",\"tekst\":" + JsonSerializer.Serialize(
            "Projekty w fazach: O — 1, R — 2.\n\n```wykres\n{\"typ\": \"slupkowy\", \"tytul\": \"Projekty\", \"etykiety\": [\"O\", \"R\"], \"serie\": [{\"nazwa\": \"Projekty\", \"wartosci\": [1, 2]}]}\n```") + "}";
        var replies = new Queue<string>(new[] { call, answer });
        var programs = new List<string>();
        var http = new FakeHttp(request =>
        {
            programs.Add(request.Headers.TryGetValues(LocalGateway.ProgramHeader, out var v) ? v.First() : null);
            return FakeHttp.Json("{\"model\":\"m\",\"message\":{\"role\":\"assistant\",\"content\":" + JsonSerializer.Serialize(replies.Dequeue())
                + "},\"done\":true,\"prompt_eval_count\":9000,\"eval_count\":50}");
        });

        string executedSql = null;
        var executor = new DelegateExecutor((c, ct) =>
        {
            executedSql = c.GetString(new PostgresReadOnlyOptions().SqlArgument);
            return Task.FromResult(ToolResult.Ok("phase | liczba\nO | 1\nR | 2"));
        });

        var events = new List<HarnessEventKind>();
        using var client = new OllamaLlmClient(new OllamaOptions
        {
            Url = LocalGateway.DefaultUrl,
            Model = "domyslny",
            ContextLength = 16384,
            Temperature = 0.1,
            KeepAlive = "10m",
            RequestTimeout = TimeSpan.FromMinutes(5),
            ClientName = "CDE",
        }, http);
        using var session = new HarnessSession(client, profile, executor, new SessionOptions
        {
            ConfirmMutation = null,
            History = null,
            Web = null,
            ContextNote = "Pyta użytkownik strony CDE. Dzisiaj jest 2026-11-28.",
            Variables = new Dictionary<string, string> { ["ja"] = Ja },
        });
        session.Progress += (_, e) => events.Add(e.Kind);

        var result = await session.SendAsync("Ile projektów jest w każdej fazie? Pokaż wykres.");

        Assert.Equal(TurnKind.Answer, result.Kind);
        Assert.Contains("```wykres", result.Text);
        var call0 = Assert.Single(result.Calls);
        Assert.Equal(sqlTool.Name, call0.Tool);
        Assert.True(call0.Success, call0.Result);
        Assert.Contains(Ja, executedSql);                       // {{ja}} podstawia biblioteka, nie model
        Assert.DoesNotContain("{{ja}}", executedSql);
        Assert.True(result.NumbersVerified);
        Assert.Contains(HarnessEventKind.ToolFinished, events);
        Assert.True(session.Context.UsedTokens > 0);
        Assert.Equal(new[] { "CDE" }, programs.Distinct());
        Assert.Equal("/api/chat", http.Paths[0]);
        Assert.Equal(16384, Paths.Json(http.Bodies[0]).GetProperty("options").GetProperty("num_ctx").GetInt32());

        // Blok ```wykres z odpowiedzi wtyczka wycina sama i czyta przez ChartSpec.Parse.
        var block = Regex.Match(result.Text, "```wykres\\s*\\n(.*?)\\n```", RegexOptions.Singleline);
        Assert.True(block.Success);
        var spec = ChartSpec.Parse(block.Groups[1].Value, out var error);
        Assert.True(spec != null, error);
        Assert.Equal(ChartKind.Bar, spec.Kind);
        Assert.Equal("Projekty", spec.Title);
        Assert.Equal(new[] { "O", "R" }, spec.Labels);
        Assert.Equal(new double?[] { 1, 2 }, Assert.Single(spec.Series).Values);
        Assert.Null(ChartSpec.Parse("{ zły json", out var badError));
        Assert.False(string.IsNullOrWhiteSpace(badError));
    }

    [Fact]
    public async Task Pytanie_ZapisNieDochodziDoBazy()
    {
        var profile = Load(Path.Combine(Paths.Root, "profile"));
        var sqlTool = profile.FindTool(profile.Settings.SqlTools[0]);
        var arguments = sqlTool.Parameters.GetProperty("required").EnumerateArray().ToDictionary(r => r.GetString(), _ => "x");
        arguments[new PostgresReadOnlyOptions().SqlArgument] = "DELETE FROM project.project";
        var call = "{\"krok\":\"wywolania\",\"wywolania\":[{\"narzedzie\":\"" + sqlTool.Name + "\",\"argumenty\":" + JsonSerializer.Serialize(arguments) + "}]}";

        var executed = 0;
        var executor = new DelegateExecutor((c, ct) => { executed++; return Task.FromResult(ToolResult.Ok("")); });
        using var session = new HarnessSession(new ScriptedLlm(call, "{\"krok\":\"odpowiedz\",\"tekst\":\"Nie mogę zmieniać danych.\"}"), profile, executor,
            new SessionOptions { Variables = new Dictionary<string, string> { ["ja"] = Ja } });

        var result = await session.SendAsync("Usuń projekty");

        Assert.Equal(0, executed);
        Assert.Contains(result.Calls, c => !c.Success);
    }

    [Fact]
    public void PubliczneApi_UzywanePrzezWtyczke()
    {
        // Wystarczy, że to się kompiluje i tworzy bez sieci: zmiana nazwy albo podpisu = zmiana kontraktu.
        using var source = PostgresReadOnlyExecutor.CreateDataSource(
            new Npgsql.NpgsqlConnectionStringBuilder { Host = "serwer", Database = "baza", Username = "czytelnik" }.ConnectionString, TimeSpan.FromSeconds(15));
        IToolExecutor sql = new PostgresReadOnlyExecutor(new PostgresReadOnlyOptions
        {
            DataSource = source,
            StatementTimeout = TimeSpan.FromSeconds(15),
            MaxRows = 40,
        });
        Func<string, PostgresReadOnlyExecutor> byText = text => new PostgresReadOnlyExecutor(new PostgresReadOnlyOptions { ConnectionString = text });
        Func<IToolExecutor, ToolCall, Task<ToolResult>> run = (e, c) => e.ExecuteAsync(c, CancellationToken.None);
        Assert.NotNull(sql);
        Assert.NotNull(byText);
        Assert.NotNull(run);

        Func<ToolCall, CancellationToken, Task<bool>> confirm = (c, ct) => Task.FromResult(false);
        var options = new SessionOptions
        {
            ConfirmMutation = confirm,
            History = new List<LlmMessage> { new LlmMessage("user", "pytanie"), new LlmMessage("assistant", "odpowiedź") },
            HistoryCloudProviders = new List<string>(),
            Web = null,
            ContextNote = "",
            Variables = new Dictionary<string, string>(),
        };
        Assert.NotNull(options);

        Func<HarnessSession, Task<TurnResult>> sendText = s => s.SendAsync("pytanie");
        Func<HarnessSession, Task<TurnResult>> sendInput = s => s.SendAsync(new TurnInput("pytanie"));
        Func<HarnessSession, IReadOnlyList<LlmMessage>> history = s => s.History;
        Func<HarnessSession, ContextUsage> context = s => s.Context;
        Assert.NotNull(sendText);
        Assert.NotNull(sendInput);
        Assert.NotNull(history);
        Assert.NotNull(context);

        Func<TurnResult, (TurnKind, string, IReadOnlyList<ExecutedCall>, IReadOnlyList<string>, bool)> turn
            = r => (r.Kind, r.Text, r.Calls, r.Warnings, r.NumbersVerified);
        Func<ExecutedCall, (string, bool, string)> executed = c => (c.Tool, c.Success, c.Result);
        Func<HarnessEvent, (HarnessEventKind, string, ExecutedCall)> progress = e => (e.Kind, e.Text, e.Call);
        Assert.NotNull(turn);
        Assert.NotNull(executed);
        Assert.NotNull(progress);
        Assert.Equal(3, new[] { TurnKind.Answer, TurnKind.Question, TurnKind.Failed }.Distinct().Count());
        Assert.Equal(3, new[] { HarnessEventKind.ModelThinking, HarnessEventKind.ToolFinished, HarnessEventKind.Warning }.Distinct().Count());

        Func<ToolCall, (string, ToolDefinition, string)> toolCall = c => (c.Name, c.Definition, c.GetString("sql"));
        Assert.NotNull(toolCall);
        Assert.True(ToolResult.Ok("w").Success);
        Assert.False(ToolResult.Error("b").Success);

        ILlmClient llm = new OllamaLlmClient(new OllamaOptions { Url = LocalGateway.OllamaUrl, Model = "qwen3.5:9b", ContextLength = 16384 });
        Assert.Null(((ICloudAwareLlmClient)llm).CloudProviderId);
        ((IDisposable)llm).Dispose();
        Assert.False(CloudProvider.IsOllamaCloudModel("qwen3.5:9b"));
        Func<Task<bool>> gateway = () => LocalGateway.IsRunningAsync();
        Assert.NotNull(gateway);
        Assert.Equal("X-LokalneAI-Program", LocalGateway.ProgramHeader);
        Assert.IsAssignableFrom<LlmException>(new LlmUnavailableException("http://127.0.0.1:11434"));
        Func<LlmRequest, LlmResponse> unused = r => new LlmResponse { Content = r.Messages[0].Content };
        Assert.NotNull(unused);

        Assert.Contains(3m, NumberGuard.Extract("razem 3"));
        Assert.Empty(NumberGuard.FindUnsupported("razem 3", new[] { "liczba\n3" }));

        var spec = new ChartSpec();
        Func<ChartSpec, object[]> chart = s => new object[]
        {
            s.Kind, s.Horizontal, s.Stacked, s.Donut, s.Title, s.XTitle, s.YTitle, s.Labels, s.Series, s.PointColors, s.Groups,
            s.GroupColors, s.ReverseY, s.YMin, s.YMax, s.ShowValues, s.Height, s.MaxSlices, s.FillBetween, s.FillColor,
        };
        Func<ChartSeries, object[]> series = s => new object[] { s.Name, s.Values, s.Color, s.AsLine, s.Fill, s.Dashed };
        Assert.Equal(20, chart(spec).Length);
        Assert.Equal(6, series(new ChartSeries()).Length);
        Assert.Equal(3, new[] { ChartKind.Bar, ChartKind.Line, ChartKind.Pie }.Distinct().Count());
        Assert.NotNull(ChartColors.Parse("#ff0000"));
    }

    private static List<string> Files(string root)
        => Directory.GetFiles(root, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal).ToList();

    private static void Copy(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            var relative = file.Substring(from.Length).TrimStart(Path.DirectorySeparatorChar);
            if (relative.StartsWith("wiedza" + Path.DirectorySeparatorChar + "zrodla", StringComparison.OrdinalIgnoreCase))
            {
                continue; // wiedza pobrana przez okno nie należy do kopii wtyczki
            }

            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(to, relative)));
            File.Copy(file, Path.Combine(to, relative));
        }
    }
}
