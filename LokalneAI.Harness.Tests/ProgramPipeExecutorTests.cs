using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using LokalneAI.Harness.Profiles;
using LokalneAI.Harness.Tools;

namespace LokalneAI.Harness.Tests;

/// <summary>
/// Program biura sterowany przez rurę nazwaną (droga C w docs/wtyczki.md): kontrakt 1 rury, błędy dla modelu
/// i styk z TransmittalMasterem (umiejętność transmittalmaster). Serwer rury udaje program w teście.
/// </summary>
public class ProgramPipeExecutorTests
{
    private static readonly ToolDefinition SetView = new ToolDefinition("tm_ustaw_widok", "Ustawia widok.",
        "{\"type\":\"object\",\"properties\":{\"grupuj\":{\"type\":\"array\",\"items\":{\"type\":\"string\"}}},\"required\":[]}");

    private static ToolCall Call(string args) => new ToolCall(SetView, Paths.Json(args), 1, 1);

    private static string NewPipe() => "LokalneAI.Test." + Guid.NewGuid().ToString("N");

    private static ProgramPipeExecutor Executor(string pipe, int connectMs = 3000)
        => new ProgramPipeExecutor(new ProgramPipeOptions { PipeName = pipe, ProgramName = "TransmittalMaster", ConnectTimeout = TimeSpan.FromMilliseconds(connectMs) });

    // Udawany program: przyjmuje jedno połączenie, zapamiętuje zapytanie i odpowiada podaną linią.
    private static async Task<string> ServeOnceAsync(string pipe, string reply, Action ready)
    {
        using (var server = new NamedPipeServerStream(pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous))
        {
            ready();
            await server.WaitForConnectionAsync();
            var request = new List<byte>();
            var buffer = new byte[1];
            while (await server.ReadAsync(buffer, 0, 1) == 1 && buffer[0] != (byte)'\n')
            {
                request.Add(buffer[0]);
            }

            var bytes = Encoding.UTF8.GetBytes(reply + "\n");
            await server.WriteAsync(bytes, 0, bytes.Length);
            await server.FlushAsync();
#pragma warning disable CA1416 // testy idą tylko na Windows (rury nazwane)
            server.WaitForPipeDrain();
#pragma warning restore CA1416
            return Encoding.UTF8.GetString(request.ToArray());
        }
    }

    private static async Task<(ToolResult Result, string Request)> RoundTripAsync(string reply, string args)
    {
        var pipe = NewPipe();
        var listening = new TaskCompletionSource<bool>();
        var server = Task.Run(() => ServeOnceAsync(pipe, reply, () => listening.TrySetResult(true)));
        await listening.Task;
        var result = await Executor(pipe).ExecuteAsync(Call(args), CancellationToken.None);
        return (result, await server);
    }

    [Fact]
    public void Zapytanie_to_jedna_linia_kontraktu_1_z_nazwa_polecenia_i_argumentami()
    {
        var request = ProgramPipeExecutor.Request(Call("{\"grupuj\":[\"Zakres\",\"ODSdocType\"]}"));

        Assert.DoesNotContain("\n", request);
        using (var json = JsonDocument.Parse(request))
        {
            Assert.Equal(1, json.RootElement.GetProperty("kontrakt").GetInt32());
            Assert.Equal("tm_ustaw_widok", json.RootElement.GetProperty("polecenie").GetString());
            Assert.Equal("Zakres", json.RootElement.GetProperty("argumenty").GetProperty("grupuj")[0].GetString());
        }
    }

    [Fact]
    public async Task Odpowiedz_ok_trafia_do_modelu_jako_wynik_z_polskimi_literami()
    {
        var (result, request) = await RoundTripAsync("{\"ok\":true,\"wynik\":\"Widok ustawiony.\\nGrupowanie: Zakres. Widać 3 z 5 dokumentów.\"}", "{\"grupuj\":[\"Zakres\"]}");

        Assert.True(result.Success, result.Text);
        Assert.Equal("Widok ustawiony.\nGrupowanie: Zakres. Widać 3 z 5 dokumentów.", result.Text);
        Assert.Contains("\"polecenie\":\"tm_ustaw_widok\"", request);
    }

    [Fact]
    public async Task Blad_programu_trafia_do_modelu_jako_blad_z_jego_opisem()
    {
        var (result, _) = await RoundTripAsync("{\"ok\":false,\"blad\":\"Nie ma pola „Typ”. Pola: Zakres, ODSdocType.\"}", "{\"grupuj\":[\"Typ\"]}");

        Assert.False(result.Success);
        Assert.Equal("Nie ma pola „Typ”. Pola: Zakres, ODSdocType.", result.Text);
    }

    [Fact]
    public async Task Odpowiedz_spoza_kontraktu_to_blad_a_nie_wynik()
    {
        var (result, _) = await RoundTripAsync("to nie JSON", "{}");

        Assert.False(result.Success);
        Assert.Contains("niezgodnie z kontraktem", result.Text);
    }

    [Fact]
    public async Task Gdy_programu_nie_ma_model_dostaje_prosbe_o_otwarcie_programu()
    {
        var result = await Executor(NewPipe(), connectMs: 200).ExecuteAsync(Call("{}"), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains("TransmittalMaster nie jest uruchomiony", result.Text);
    }

    [Theory]
    [InlineData("TransmittalMaster.Sterowanie", true)]
    [InlineData("Program_1-2", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData(".ukryta", false)]
    [InlineData("a b", false)]
    [InlineData(@"..\pipe\x", false)]
    [InlineData(@"\\serwer\pipe\x", false)]
    [InlineData("serwer/pipe", false)]
    public void Nazwa_rury_tylko_na_tym_komputerze_bez_ukosnikow(string name, bool valid)
    {
        Assert.Equal(valid, ProgramPipeExecutor.IsValidPipeName(name));
        if (!valid)
        {
            Assert.Throws<ArgumentException>(() => new ProgramPipeExecutor(new ProgramPipeOptions { PipeName = name }));
        }
    }

    [Fact]
    public void Pole_rura_w_profilu_daje_ustawienia_a_zla_nazwa_jest_pomijana()
    {
        var folder = Path.Combine(Path.GetTempPath(), "lokalneai-rura-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(Path.Combine(folder, "system.md"), "Zasady.");
            File.WriteAllText(Path.Combine(folder, "narzedzia.json"), "{\"narzedzia\":[]}");
            File.WriteAllText(Path.Combine(folder, "profil.json"), "{\"nazwa\":\"x\",\"program\":\"Mój program\",\"rura\":\"Moj.Program\"}");
            var good = HarnessProfile.Load(folder).Settings;
            Assert.Equal(("Moj.Program", "Mój program"), (good.ProgramPipe, good.ProgramName));

            File.WriteAllText(Path.Combine(folder, "profil.json"), "{\"nazwa\":\"x\",\"rura\":\"\\\\\\\\serwer\\\\pipe\\\\x\"}");
            Assert.Null(HarnessProfile.Load(folder).Settings.ProgramPipe);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    /// <summary>
    /// Styk z TransmittalMasterem: nazwa rury i nazwy poleceń muszą się zgadzać z programem (TransmittalMaster.App,
    /// MainWindow.Control.cs i docs/Sterowanie-z-Amadeusza.md w jego repozytorium). Zmiana tutaj = zmiana w obu programach.
    /// </summary>
    [Fact]
    public void Umiejetnosc_transmittalmaster_mowi_do_rury_TM_poleceniami_ktore_TM_zna()
    {
        var profile = HarnessProfile.Load(Paths.Profile("transmittalmaster"));

        Assert.Equal("TransmittalMaster.Sterowanie", profile.Settings.ProgramPipe);
        Assert.Equal("TransmittalMaster", profile.Settings.ProgramName);
        Assert.Equal(new[] { "tm_karta", "tm_stan", "tm_ustaw_widok", "tm_wartosci" },
            profile.Tools.Where(t => !t.IsBuiltIn).Select(t => t.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
        Assert.All(profile.Tools.Where(t => !t.IsBuiltIn), t => Assert.False(t.Mutates, t.Name + " tylko ustawia widok"));
        Assert.Empty(profile.Settings.CloudProviders);
        Assert.False(profile.Settings.Internet);
    }
}
