using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using LokalneAI.Harness.Office;
using LokalneAI.Harness.Profiles;
using LokalneAI.Harness.Session;
using LokalneAI.Harness.Tools;
using LokalneAI.Harness.Validation;

namespace LokalneAI.Harness.Tests;

/// <summary>Profil „office”: wczytuje się, a przykłady i testy pasują do katalogu narzędzi.</summary>
public sealed class OfficeProfileTests
{
    private static readonly HarnessProfile Profile = HarnessProfile.Load(Paths.Profile("office"));

    [Fact]
    public void PrzykladyITestyPasujaDoNarzedzi()
    {
        var problems = new List<string>();
        foreach (var example in Profile.Examples.Where(e => e.CallsJson != null))
        {
            foreach (var call in Paths.Json(example.CallsJson).EnumerateArray())
            {
                problems.AddRange(Check(call, "przyklady.jsonl: " + example.User, strict: true));
            }
        }

        foreach (var line in File.ReadAllLines(Path.Combine(Profile.Folder, "testy.jsonl"), Encoding.UTF8).Where(l => l.Trim().Length > 0))
        {
            var test = Paths.Json(line);
            foreach (var step in test.GetProperty("kroki").EnumerateArray())
            {
                foreach (var call in step.GetProperty("oczekiwane").EnumerateArray())
                {
                    problems.AddRange(Check(call, "testy.jsonl: " + test.GetProperty("id").GetString(), strict: false));
                }
            }
        }

        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void ProfilBezChmuryIInternetu_ZmianyZPytaniem()
    {
        // Treść dokumentów i maili nie może wyjść z biura: bez pola „chmura” (tylko modele lokalne) i bez internetu.
        Assert.Empty(Profile.Settings.CloudProviders);
        Assert.False(Profile.Settings.Internet);
        Assert.Equal(FinishMode.Mixed, Profile.Settings.Finish);
        foreach (var name in new[] { "word_dopisz", "word_zamien", "excel_zapisz", "excel_wstaw_wiersze", "powerpoint_dodaj_slajd", "office_zapisz_jako" })
        {
            Assert.True(Profile.FindTool(name)!.Mutates, name + " ma zmieniać dokument");
        }

        Assert.True(Profile.FindTool("office_otworz")!.FinishesTurn);
        Assert.True(Profile.FindTool("outlook_szkic")!.FinishesTurn);
        Assert.Contains(Profile.Examples, e => e.Question != null && e.Question.Contains("Nie wysyłam"));
    }

    private static IEnumerable<string> Check(JsonElement call, string where, bool strict)
    {
        var name = call.GetProperty("narzedzie").GetString();
        var tool = Profile.FindTool(name);
        if (tool == null)
        {
            return new[] { where + ": nie ma narzędzia " + name };
        }

        if (strict)
        {
            return SchemaValidator.Validate(call.GetProperty("argumenty"), tool.Parameters).Select(e => where + ": " + e);
        }

        // Oczekiwane w testach to podzbiór argumentów — sprawdzamy tylko typy podanych.
        var properties = tool.Parameters.GetProperty("properties");
        var problems = new List<string>();
        foreach (var argument in call.GetProperty("argumenty").EnumerateObject())
        {
            if (!properties.TryGetProperty(argument.Name, out var schema))
            {
                problems.Add(where + ": " + name + " nie ma parametru " + argument.Name);
                continue;
            }

            problems.AddRange(SchemaValidator.Validate(argument.Value, schema).Select(e => where + ": " + e));
        }

        return problems;
    }
}

/// <summary>Decyzje wykonawcy Office’a bez uruchamiania Office’a: co bez pytania, co z pytaniem, co odrzucone.</summary>
public sealed class OfficeDecisionTests : IDisposable
{
    private static readonly HarnessProfile Profile = HarnessProfile.Load(Paths.Profile("office"));
    private readonly string _root = Path.Combine(Path.GetTempPath(), "lokalneai_office_" + Guid.NewGuid().ToString("N"));

    public OfficeDecisionTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "R02"));
        File.WriteAllText(Path.Combine(_root, "notatka.docx"), "x");
        File.WriteAllText(Path.Combine(_root, "zestawienie.xlsx"), "x");
        File.WriteAllText(Path.Combine(_root, "R02", "raport.pdf"), "x");
    }

    public void Dispose() => Directory.Delete(_root, true);

    private OfficeExecutor Executor() => new OfficeExecutor(new OfficeOptions { AllowedRoots = new List<string> { _root }, WorkingFolder = _root, ShowAfterEdit = false });

    private static ToolCall Call(string tool, object args) => new ToolCall(Profile.FindTool(tool), Paths.Json(JsonSerializer.Serialize(args)), 1, 1);

    [Fact]
    public void Czytanie_BezPytania_BrakPlikuISpozaFolderow_Odrzucone()
    {
        var executor = Executor();

        Assert.Equal(ConfirmationKind.None, executor.Decide(Call("word_czytaj", new { sciezka = "notatka.docx" })).Kind);
        Assert.Equal(ConfirmationKind.None, executor.Decide(Call("excel_czytaj", new { sciezka = Path.Combine(_root, "zestawienie.xlsx") })).Kind);
        Assert.Equal(ConfirmationKind.None, executor.Decide(Call("office_otworz", new { sciezka = "R02\\raport.pdf" })).Kind);

        var missing = executor.Decide(Call("word_czytaj", new { sciezka = "nie_ma.docx" }));
        Assert.Equal(ConfirmationKind.Reject, missing.Kind);
        Assert.Contains("nie ma pliku", missing.Message);

        var outside = executor.Decide(Call("word_czytaj", new { sciezka = "C:\\Windows\\win.ini" }));
        Assert.Equal(ConfirmationKind.Reject, outside.Kind);
        Assert.Contains("poza dozwolonymi", outside.Message);
    }

    [Fact]
    public void ZlyProgramDlaRozszerzenia_Odrzucone()
    {
        var decision = Executor().Decide(Call("word_czytaj", new { sciezka = "zestawienie.xlsx" }));

        Assert.Equal(ConfirmationKind.Reject, decision.Kind);
        Assert.Contains("Excel", decision.Message);
        Assert.Contains("excel_czytaj", decision.Message);

        var pdf = Executor().Decide(Call("word_dopisz", new { sciezka = "R02\\raport.pdf", tekst = "a" }));
        Assert.Equal(ConfirmationKind.Reject, pdf.Kind);
        Assert.Contains("nie jest dokumentem", pdf.Message);
    }

    [Fact]
    public void Otworz_ZwyklyDokumentBezPytania_InnyRodzajZPytaniem_ProgramOdrzucony()
    {
        // audyt 2026-11-27 (DOKUMENTY-2): office_otworz otwierał domyślnym programem prawie każdy plik bez pytania.
        foreach (var name in new[] { "pomoc.chm", "strona.html", "umowa.docm", "stare.xls", "pulpit.rdp", "Instrukcja.pdf.pif", "skrypt.sh", "program.exe", "skrot.lnk", "rzut.dwg", "notatki.txt" })
        {
            File.WriteAllText(Path.Combine(_root, name), "x");
        }

        var executor = Executor();
        foreach (var document in new[] { "R02\\raport.pdf", "notatka.docx", "zestawienie.xlsx", "rzut.dwg", "notatki.txt" })
        {
            Assert.Equal(ConfirmationKind.None, executor.Decide(Call("office_otworz", new { sciezka = document })).Kind);
        }

        foreach (var other in new[] { "pomoc.chm", "strona.html", "umowa.docm", "stare.xls", "pulpit.rdp" })
        {
            var ask = executor.Decide(Call("office_otworz", new { sciezka = other }));
            Assert.True(ask.Kind == ConfirmationKind.Ask, other + " → " + ask.Kind);
            Assert.True(ask.Dangerous);
            Assert.Contains(Path.Combine(_root, other), ask.Message);          // pełna nazwa
            Assert.Contains(Path.GetExtension(other), ask.Message);            // i prawdziwe rozszerzenie
        }

        foreach (var program in new[] { "Instrukcja.pdf.pif", "skrypt.sh", "program.exe", "skrot.lnk", "notatki.txt.", "\"notatki.txt \"", "Instrukcja.pdf.pif." })
        {
            var reject = executor.Decide(Call("office_otworz", new { sciezka = program }));
            Assert.True(reject.Kind == ConfirmationKind.Reject, program + " → " + reject.Kind);
            Assert.Contains("office_otworz go nie otwiera", reject.Message);
        }
    }

    [Fact]
    public void Zmiany_ZPytaniemZTrescia()
    {
        var executor = Executor();

        var replace = executor.Decide(Call("word_zamien", new { sciezka = "notatka.docx", szukaj = "R01", zamien_na = "R02" }));
        Assert.Equal(ConfirmationKind.Ask, replace.Kind);
        Assert.False(replace.Dangerous);
        Assert.Contains("„R01” → „R02”", replace.Message);
        Assert.Contains("wszystkie wystąpienia", replace.Message);

        var append = executor.Decide(Call("word_dopisz", new { sciezka = "notatka.docx", tekst = "Uwagi\\nDruga linia", gdzie = "po_akapicie", akapit = 3, styl = "naglowek2" }));
        Assert.Equal(ConfirmationKind.Ask, append.Kind);
        Assert.StartsWith("Dopisać", append.Message);
        Assert.Contains("po akapicie 3", append.Message);
        Assert.Contains("styl: naglowek2", append.Message);
        Assert.Contains("zamienione na nowe linie: 1", append.Message);

        var create = executor.Decide(Call("word_dopisz", new { sciezka = "R02\\nowy.docx", tekst = "Tytuł" }));
        Assert.Equal(ConfirmationKind.Ask, create.Kind);
        Assert.StartsWith("Utworzyć nowy dokument", create.Message);

        var cell = executor.Decide(Call("excel_zapisz", new { sciezka = "zestawienie.xlsx", komorka = "b10", wartosc = "=SUMA(B2:B9)", arkusz = "Stal" }));
        Assert.Equal(ConfirmationKind.Ask, cell.Kind);
        Assert.Contains("arkusz Stal, B10 = =SUMA(B2:B9)", cell.Message);

        var rows = executor.Decide(Call("excel_wstaw_wiersze", new { sciezka = "profile.xlsx", komorka = "A1", wiersze = new object[] { new object[] { "Profil", "Masa" }, new object[] { "HEB300", 117 } } }));
        Assert.Equal(ConfirmationKind.Ask, rows.Kind);
        Assert.StartsWith("Utworzyć nowy skoroszyt", rows.Message);
        Assert.Contains("2 wierszy od A1", rows.Message);
        Assert.Contains("HEB300 | 117", rows.Message);

        var slide = executor.Decide(Call("powerpoint_dodaj_slajd", new { sciezka = "przeglad.pptx", tytul = "Harmonogram", tekst = "a\nb" }));
        Assert.Equal(ConfirmationKind.Ask, slide.Kind);
        Assert.Contains("Tytuł: Harmonogram", slide.Message);
    }

    [Fact]
    public void ZmianyZBrakamiISpozaFolderow_Odrzucone()
    {
        var executor = Executor();

        Assert.Equal(ConfirmationKind.Reject, executor.Decide(Call("word_dopisz", new { sciezka = "Brak\\nowy.docx", tekst = "a" })).Kind);    // folder nie istnieje
        Assert.Equal(ConfirmationKind.Reject, executor.Decide(Call("word_dopisz", new { sciezka = "notatka.docx", tekst = " " })).Kind);          // pusty tekst
        Assert.Equal(ConfirmationKind.Reject, executor.Decide(Call("word_zamien", new { sciezka = "notatka.docx", szukaj = "", zamien_na = "x" })).Kind);
        var badCell = executor.Decide(Call("excel_zapisz", new { sciezka = "zestawienie.xlsx", komorka = "B2:B9", wartosc = "1" }));
        Assert.Equal(ConfirmationKind.Reject, badCell.Kind);
        Assert.Contains("excel_wstaw_wiersze", badCell.Message);
        Assert.Equal(ConfirmationKind.Reject, executor.Decide(Call("excel_wstaw_wiersze", new { sciezka = "zestawienie.xlsx", komorka = "A1", wiersze = new object[0] })).Kind);
        Assert.Equal(ConfirmationKind.Reject, executor.Decide(Call("excel_zapisz", new { sciezka = "C:\\Windows\\x.xlsx", komorka = "A1", wartosc = "1" })).Kind);
    }

    [Fact]
    public void ZapiszJako_IstniejacyCelNiebezpieczny_ZleRozszerzenieOdrzucone()
    {
        var executor = Executor();

        var fresh = executor.Decide(Call("office_zapisz_jako", new { sciezka = "notatka.docx", nowa_sciezka = "notatka.pdf" }));
        Assert.Equal(ConfirmationKind.Ask, fresh.Kind);
        Assert.False(fresh.Dangerous);
        Assert.StartsWith("Zapisać kopię", fresh.Message);

        var overwrite = executor.Decide(Call("office_zapisz_jako", new { sciezka = "notatka.docx", nowa_sciezka = "R02\\raport.pdf" }));
        Assert.Equal(ConfirmationKind.Ask, overwrite.Kind);
        Assert.True(overwrite.Dangerous);
        Assert.StartsWith("Nadpisać", overwrite.Message);

        var bad = executor.Decide(Call("office_zapisz_jako", new { sciezka = "notatka.docx", nowa_sciezka = "notatka.exe" }));
        Assert.Equal(ConfirmationKind.Reject, bad.Kind);
        Assert.Contains("rozszerzenie", bad.Message);
    }

    [Fact]
    public async Task Outlook_SzkicBezPytania_ZalacznikSpozaFolderowOdrzucony_CzytajPrzedListaOdrzucone()
    {
        var executor = Executor();

        Assert.Equal(ConfirmationKind.None, executor.Decide(Call("outlook_szkic", new { @do = "a@b.pl", temat = "T", tresc = "x", zalaczniki = new[] { "R02\\raport.pdf" } })).Kind);
        var outside = executor.Decide(Call("outlook_szkic", new { @do = "a@b.pl", temat = "T", tresc = "x", zalaczniki = new[] { "C:\\Windows\\win.ini" } }));
        Assert.Equal(ConfirmationKind.Reject, outside.Kind);
        Assert.Contains("poza dozwolonymi", outside.Message);
        Assert.Equal(ConfirmationKind.Reject, executor.Decide(Call("outlook_szkic", new { @do = "a@b.pl", temat = "", tresc = "" })).Kind);
        Assert.Equal(ConfirmationKind.None, executor.Decide(Call("outlook_odebrane", new { ile = 5 })).Kind);

        var read = executor.Decide(Call("outlook_czytaj", new { numer = 1 }));
        Assert.Equal(ConfirmationKind.Reject, read.Kind);
        Assert.Contains("najpierw wywołaj outlook_odebrane", read.Message);
        var result = await executor.ExecuteAsync(Call("outlook_czytaj", new { numer = 1 }), CancellationToken.None);
        Assert.False(result.Success);
        Assert.Contains("outlook_odebrane", result.Text);
    }

    [Fact]
    public async Task SzukajPlikowIPokazZawartosc_PrzezWykonawcePlikow()
    {
        var executor = Executor();

        Assert.Equal(ConfirmationKind.None, executor.Decide(Call("szukaj_plikow", new { wzorzec = "*.docx" })).Kind);
        var found = await executor.ExecuteAsync(Call("szukaj_plikow", new { wzorzec = "raport" }), CancellationToken.None);
        var listed = await executor.ExecuteAsync(Call("pokaz_zawartosc", new { wzorzec = "*.xlsx" }), CancellationToken.None);

        Assert.True(found.Success, found.Text);
        Assert.Contains("R02\\raport.pdf", found.Text);
        Assert.Contains("zestawienie.xlsx", listed.Text);
    }

    [Fact]
    public void FormatowanieWartosciExcela()
    {
        Assert.Equal("12,5", ExcelAutomation.Format(12.5));
        Assert.Equal("117", ExcelAutomation.Format(117.0));
        Assert.Equal("2026-11-17", ExcelAutomation.Format(new DateTime(2026, 11, 17)));
        Assert.Equal("2026-11-17 09:30", ExcelAutomation.Format(new DateTime(2026, 11, 17, 9, 30, 0)));
        Assert.Equal("PRAWDA", ExcelAutomation.Format(true));
        Assert.Equal("#BŁĄD(#NAZWA?)", ExcelAutomation.Format(-2146826259));
        Assert.Equal("", ExcelAutomation.Format(null));
        Assert.Equal("AA", ExcelAutomation.ColumnLetter(27));
        Assert.Equal("Z", ExcelAutomation.ColumnLetter(26));
        Assert.Matches(ExcelAutomation.CellAddress, "AB123");
        Assert.DoesNotMatch(ExcelAutomation.CellAddress, "A1:B2");
        Assert.Matches(ExcelAutomation.RangeAddress, "A1:B2");
        Assert.Equal(2, WordAutomation.CountOccurrences("R01 i r01 i R02", "r01", matchCase: false));
        Assert.Equal(1, WordAutomation.CountOccurrences("R01 i r01 i R02", "r01", matchCase: true));
        Assert.Equal(OfficeKind.Word, OfficeHost.KindFor("a.DOCX"));
        Assert.Equal(OfficeKind.Excel, OfficeHost.KindFor("a.csv"));
        Assert.Null(OfficeHost.KindFor("a.pdf"));
    }
}

/// <summary>
/// Makra przy otwieraniu (audyt DOKUMENTY-1) bez Office’a: <see cref="OfficeHost.Open"/> na udawanym obiekcie <c>Application</c>
/// (<c>Type.InvokeMember</c> z <c>Com</c> działa też na zwykłych obiektach .NET). Kolejność: zapamiętaj, ForceDisable (3),
/// w Excelu <c>EnableEvents</c> = false, <c>Open</c>, przywróć — także gdy <c>Open</c> się nie uda.
/// </summary>
public sealed class OfficeMacroTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "lokalneai_office_makra_" + Guid.NewGuid().ToString("N"));

    public OfficeMacroTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, true);

    private static OfficeKind Kind(string program) => (OfficeKind)Enum.Parse(typeof(OfficeKind), program);

    [Theory]
    [InlineData("Word", "notatka.docm")]
    [InlineData("Excel", "zestawienie.xlsm")]
    [InlineData("PowerPoint", "przeglad.pptm")]
    public void Open_ForceDisableNaCzasOtwarcia_PotemPoprzednieUstawienie(string program, string file)
    {
        var excel = program == "Excel";
        var app = new FakeApp(security: 2); // msoAutomationSecurityByUI — inne niż domyślne 1, żeby było widać przywrócenie
        using (var host = new OfficeHost(Kind(program), app, created: false))
        {
            host.Open(Path.Combine(_root, file), readOnly: true, visible: false);

            Assert.NotNull(host.Document);
        }

        var expected = excel
            ? new[] { "AutomationSecurity=3", "EnableEvents=False", "Open AutomationSecurity=3 EnableEvents=False", "EnableEvents=True", "AutomationSecurity=2" }
            : new[] { "AutomationSecurity=3", "Open AutomationSecurity=3 EnableEvents=True", "AutomationSecurity=2" };
        Assert.Equal(expected, app.Log.Where(l => !l.StartsWith("Close", StringComparison.Ordinal)));
        Assert.Equal(2, app.Security);
        Assert.True(app.Events);
        if (excel)
        {
            Assert.Equal("0", app.OpenArguments[1]); // UpdateLinks = 0: bez odświeżania łączy
        }
    }

    [Fact]
    public void Open_NieudanyOpen_UstawieniaITakPrzywrocone()
    {
        var app = new FakeApp(security: 1) { OpenFails = true };
        using (var host = new OfficeHost(OfficeKind.Excel, app, created: false))
        {
            var error = Assert.Throws<OfficeException>(() => host.Open(Path.Combine(_root, "uszkodzony.xlsm"), readOnly: true, visible: false));

            Assert.Contains("uszkodzony", error.Message);
            Assert.Null(host.Document);
        }

        Assert.Equal(new[] { "AutomationSecurity=3", "EnableEvents=False", "Open AutomationSecurity=3 EnableEvents=False", "EnableEvents=True", "AutomationSecurity=1" }, app.Log);
        Assert.Equal(1, app.Security);
        Assert.True(app.Events);
    }

    [Theory]
    [InlineData("Word", "notatka.docm")]
    [InlineData("Word", "stary.doc")]
    [InlineData("Excel", "zestawienie.xlsm")]
    [InlineData("Excel", "stary.xls")]
    [InlineData("PowerPoint", "przeglad.pptm")]
    [InlineData("PowerPoint", "stary.ppt")]
    public void BezAutomationSecurity_PlikZMakramiOdrzucony(string program, string file)
    {
        var app = new FakeApp(security: 1) { SecurityMissing = true };
        using (var host = new OfficeHost(Kind(program), app, created: false))
        {
            var error = Assert.Throws<OfficeException>(() => host.Open(Path.Combine(_root, file), readOnly: true, visible: false));

            Assert.StartsWith("BŁĄD: " + OfficeHost.Name(Kind(program)) + " nie pozwolił wyłączyć makr", error.Message);
            Assert.Contains(file, error.Message);
            Assert.Contains("nie otwieram", error.Message);
        }

        Assert.DoesNotContain(app.Log, l => l.StartsWith("Open", StringComparison.Ordinal));
    }

    [Fact]
    public void BezAutomationSecurity_PlikBezMakrOtwarty_FormatBinarnyPodInnaNazwaOdrzucony()
    {
        var plain = Path.Combine(_root, "notatka.docx");
        File.WriteAllBytes(plain, new byte[] { 0x50, 0x4B, 0x03, 0x04, 0, 0, 0, 0, 0, 0 }); // ZIP jak każdy .docx
        var disguised = Path.Combine(_root, "przebrany.docx");
        File.WriteAllBytes(disguised, new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, 0, 0 }); // .doc pod nazwą .docx

        var app = new FakeApp(security: 1) { SecurityMissing = true };
        using (var host = new OfficeHost(OfficeKind.Word, app, created: false))
        {
            host.Open(plain, readOnly: true, visible: false);
            Assert.NotNull(host.Document);
        }

        Assert.Equal(new[] { "Open AutomationSecurity=? EnableEvents=True" }, app.Log.Where(l => !l.StartsWith("Close", StringComparison.Ordinal)));

        using (var host = new OfficeHost(OfficeKind.Word, new FakeApp(security: 1) { SecurityMissing = true }, created: false))
        {
            Assert.Throws<OfficeException>(() => host.Open(disguised, readOnly: true, visible: false));
        }
    }

    [Fact]
    public void ZmianaZignorowana_PlikZMakramiOdrzucony_UstawieniePrzywrocone()
    {
        // Program przyjął zapis bez błędu, ale odczyt nie daje 3 (np. zasada grupy) — traktujemy jak brak ochrony.
        var app = new FakeApp(security: 1) { SecurityIgnored = true };
        using (var host = new OfficeHost(OfficeKind.Excel, app, created: false))
        {
            Assert.Throws<OfficeException>(() => host.Open(Path.Combine(_root, "zestawienie.xlsm"), readOnly: true, visible: false));
        }

        Assert.Equal(new[] { "AutomationSecurity=3", "AutomationSecurity=1" }, app.Log);
    }

    [Fact]
    public void DwaOtwarciaNarazWJednymProgramie_NiePrzeplatajaUstawien()
    {
        // AutomationSecurity dotyczy całego programu: dwa polecenia naraz (sesje, podagenci) nie mogą przeplatać zapamiętania
        // i przywrócenia — inaczej jedno przywraca 1 w trakcie Open drugiego albo zostawia użytkownikowi cudze 3.
        var app = new FakeApp(security: 1) { OpenDelay = TimeSpan.FromMilliseconds(150) };
        using var start = new Barrier(2);
        var failures = new List<Exception>();
        var threads = new[] { "a.docm", "b.docm" }.Select(file => new Thread(() =>
        {
            try
            {
                start.SignalAndWait();
                using (var host = new OfficeHost(OfficeKind.Word, app, created: false))
                {
                    host.Open(Path.Combine(_root, file), readOnly: true, visible: false);
                }
            }
            catch (Exception e)
            {
                lock (failures)
                {
                    failures.Add(e);
                }
            }
        })).ToList();
        threads.ForEach(t => t.Start());
        threads.ForEach(t => t.Join());

        Assert.Empty(failures);
        var settings = app.Log.Where(l => !l.StartsWith("Close", StringComparison.Ordinal)).ToList();
        Assert.Equal(new[] { "AutomationSecurity=3", "Open AutomationSecurity=3 EnableEvents=True", "AutomationSecurity=1", "AutomationSecurity=3", "Open AutomationSecurity=3 EnableEvents=True", "AutomationSecurity=1" }, settings);
        Assert.Equal(1, app.Security);
    }

    [Fact]
    public void DokumentJuzOtwartyUUzytkownika_BezZmianUstawien()
    {
        var path = Path.Combine(_root, "zestawienie.xlsm");
        var app = new FakeApp(security: 1, openDocument: path);
        using (var host = new OfficeHost(OfficeKind.Excel, app, created: false))
        {
            host.Open(path, readOnly: true, visible: false);

            Assert.True(host.DocumentWasOpen);
        }

        Assert.Empty(app.Log);
    }

    [Fact]
    public void RozszerzeniaZMakrami()
    {
        foreach (var extension in new[] { ".docm", ".dotm", ".doc", ".dot", ".xlsm", ".xltm", ".xlsb", ".xls", ".xlt", ".xla", ".xlam", ".pptm", ".potm", ".ppsm", ".ppt", ".pps", ".ppam" })
        {
            Assert.True(OfficeHost.CanCarryMacros(Path.Combine(_root, "nie_ma" + extension.ToUpperInvariant())), extension);
        }

        var csv = Path.Combine(_root, "dane.csv");
        File.WriteAllText(csv, "a;b\n1;2\n");
        Assert.False(OfficeHost.CanCarryMacros(csv));
        Assert.True(OfficeHost.CanCarryMacros(Path.Combine(_root, "nie_ma.xlsx"))); // nieczytelny = nie uznajemy za bezpieczny
    }

    /// <summary>Udawany <c>Application</c> Worda, Excela albo PowerPointa: zapisuje każdą zmianę ustawień i wywołanie <c>Open</c>.</summary>
    private sealed class FakeApp
    {
        private readonly FakeCollection _collection;

        public FakeApp(int security, string openDocument = null)
        {
            Security = security;
            _collection = new FakeCollection(this, openDocument);
        }

        private readonly List<string> _log = new List<string>();

        public List<string> Log
        {
            get
            {
                lock (_log)
                {
                    return _log.ToList();
                }
            }
        }

        public int Security { get; private set; }

        /// <summary>Jak długo trwa <c>Open</c> (próba dwóch otwarć naraz).</summary>
        public TimeSpan OpenDelay { get; set; }

        public bool Events { get; private set; } = true;

        /// <summary>Brak właściwości <c>AutomationSecurity</c> (stary albo okrojony program).</summary>
        public bool SecurityMissing { get; set; }

        /// <summary>Zapis <c>AutomationSecurity</c> przechodzi, ale wartość się nie zmienia.</summary>
        public bool SecurityIgnored { get; set; }

        public bool OpenFails { get; set; }

        public List<string> OpenArguments { get; } = new List<string>();

        public object AutomationSecurity
        {
            get => SecurityMissing ? throw new COMException("Nieznana nazwa.", unchecked((int)0x80020006)) : Security;
            set
            {
                if (SecurityMissing)
                {
                    throw new COMException("Nieznana nazwa.", unchecked((int)0x80020006));
                }

                Write("AutomationSecurity=" + value);
                if (!SecurityIgnored)
                {
                    Security = Convert.ToInt32(value);
                }
            }
        }

        public object EnableEvents
        {
            get => Events;
            set
            {
                Write("EnableEvents=" + value);
                Events = Convert.ToBoolean(value);
            }
        }

        public object Visible => false;

        public FakeCollection Documents => _collection;

        public FakeCollection Workbooks => _collection;

        public FakeCollection Presentations => _collection;

        public void Write(string entry)
        {
            lock (_log)
            {
                _log.Add(entry);
            }
        }

        public void Opened(object[] arguments)
        {
            lock (OpenArguments)
            {
                OpenArguments.AddRange(arguments.Select(a => a == Type.Missing || a == null ? "-" : Convert.ToString(a, System.Globalization.CultureInfo.InvariantCulture)));
            }

            Write("Open AutomationSecurity=" + (SecurityMissing ? "?" : Security.ToString()) + " EnableEvents=" + Events);
            Thread.Sleep(OpenDelay);
            if (OpenFails)
            {
                throw new COMException("Plik uszkodzony.xlsm jest uszkodzony.");
            }
        }
    }

    /// <summary>Udawane <c>Documents</c>/<c>Workbooks</c>/<c>Presentations</c>; <c>Open</c> przyjmuje argumenty każdego z trzech programów.</summary>
    private sealed class FakeCollection
    {
        private readonly FakeApp _app;
        private readonly string _openDocument;

        public FakeCollection(FakeApp app, string openDocument)
        {
            _app = app;
            _openDocument = openDocument;
        }

        public int Count => _openDocument == null ? 0 : 1;

        public object Item(object index) => new FakeDocument(_app, _openDocument);

        public object Open(params object[] arguments)
        {
            _app.Opened(arguments);
            return new FakeDocument(_app, Convert.ToString(arguments[0]));
        }
    }

    private sealed class FakeDocument
    {
        private readonly FakeApp _app;

        public FakeDocument(FakeApp app, string fullName)
        {
            _app = app;
            FullName = fullName;
        }

        public string FullName { get; }

        public void Close(object saveChanges = null) => _app.Write("Close");
    }
}

/// <summary>
/// Próby na prawdziwym Microsoft 365 (COM): Word, Excel i PowerPoint w folderze tymczasowym, bez pokazywania okien
/// (<c>ShowAfterEdit = false</c>). Na komputerze bez Office’a testy przechodzą bez sprawdzania. Outlooka nie ruszamy
/// (szkic otworzyłby okno w poczcie użytkownika).
/// </summary>
public sealed class OfficeLiveTests : IDisposable
{
    private static readonly HarnessProfile Profile = HarnessProfile.Load(Paths.Profile("office"));
    private readonly string _root = Path.Combine(Path.GetTempPath(), "lokalneai_office_live_" + Guid.NewGuid().ToString("N"));

    public OfficeLiveTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        for (var i = 0; i < 5; i++)
        {
            try
            {
                Directory.Delete(_root, true);
                return;
            }
            catch (IOException)
            {
                Thread.Sleep(500); // Office bywa jeszcze w folderze
            }
        }
    }

    private OfficeExecutor Executor() => new OfficeExecutor(new OfficeOptions { AllowedRoots = new List<string> { _root }, WorkingFolder = _root, ShowAfterEdit = false });

    private static ToolCall Call(string tool, object args) => new ToolCall(Profile.FindTool(tool), Paths.Json(JsonSerializer.Serialize(args)), 1, 1);

    private static async Task<ToolResult> Run(OfficeExecutor executor, string tool, object args)
    {
        var call = Call(tool, args);
        var decision = executor.Decide(call);
        Assert.NotEqual(ConfirmationKind.Reject, decision.Kind);
        var result = await executor.ExecuteAsync(call, CancellationToken.None);
        Assert.True(result.Success, tool + ": " + result.Text);
        return result;
    }

    [Fact]
    public async Task Word_NowyDokumentCzytanieZamianaIPdf()
    {
        if (!Com.IsInstalled("Word.Application"))
        {
            return;
        }

        var executor = Executor();
        var created = await Run(executor, "word_dopisz", new { sciezka = "notatka.docx", tekst = "Spotkanie 2026-11-17", styl = "naglowek1" });
        var appended = await Run(executor, "word_dopisz", new { sciezka = "notatka.docx", tekst = "Termin oddania: 30.11\nBrak decyzji o kotwach R01", styl = "lista" });
        var inserted = await Run(executor, "word_dopisz", new { sciezka = "notatka.docx", tekst = "Obecni: zespół ODS", gdzie = "po_akapicie", akapit = 1 });
        var text = await Run(executor, "word_czytaj", new { sciezka = "notatka.docx" });
        var replaced = await Run(executor, "word_zamien", new { sciezka = "notatka.docx", szukaj = "r01", zamien_na = "R02" });
        var after = await Run(executor, "word_czytaj", new { sciezka = "notatka.docx", od_akapitu = 4, ile_akapitow = 1 });
        var pdf = await Run(executor, "office_zapisz_jako", new { sciezka = "notatka.docx", nowa_sciezka = "notatka.pdf" });
        var missing = await executor.ExecuteAsync(Call("word_zamien", new { sciezka = "notatka.docx", szukaj = "nie ma takiego tekstu", zamien_na = "x" }), CancellationToken.None);

        Assert.Contains("utworzono dokument", created.Text);
        Assert.Contains("akapity 1–1", created.Text);
        Assert.Contains("akapity 2–3 (razem akapitów: 3)", appended.Text);
        Assert.Contains("akapity 2–2 (razem akapitów: 4)", inserted.Text);
        Assert.Contains("akapitów: 4", text.Text);
        Assert.Contains("1: Spotkanie 2026-11-17", text.Text);
        Assert.Contains("2: Obecni: zespół ODS", text.Text);
        Assert.Contains("4: Brak decyzji o kotwach R01", text.Text);
        Assert.Contains("zamieniono 1× „r01” → „R02”", replaced.Text);
        Assert.Contains("4: Brak decyzji o kotwach R02", after.Text);
        Assert.DoesNotContain("1: Spotkanie", after.Text);
        Assert.Contains("notatka.pdf", pdf.Text);
        Assert.True(new FileInfo(Path.Combine(_root, "notatka.pdf")).Length > 1000);
        Assert.False(missing.Success);
        Assert.Contains("nie ma tekstu", missing.Text);
    }

    [Fact]
    public async Task Excel_NowySkoroszytFormulaICzytanie()
    {
        if (!Com.IsInstalled("Excel.Application"))
        {
            return;
        }

        var executor = Executor();
        var created = await Run(executor, "excel_wstaw_wiersze", new
        {
            sciezka = "profile.xlsx",
            komorka = "A1",
            wiersze = new object[] { new object[] { "Profil", "Masa kg/m", "Data" }, new object[] { "HEB300", 117, "2026-11-17" }, new object[] { "IPE200", "22,4", "" } },
        });
        var sum = await Run(executor, "excel_zapisz", new { sciezka = "profile.xlsx", komorka = "B4", wartosc = "=SUMA(B2:B3)" });
        var english = await Run(executor, "excel_zapisz", new { sciezka = "profile.xlsx", komorka = "B5", wartosc = "=SUM(B2:B3)" });
        var text = await Run(executor, "excel_zapisz", new { sciezka = "profile.xlsx", komorka = "A4", wartosc = "Razem" });
        var table = await Run(executor, "excel_czytaj", new { sciezka = "profile.xlsx" });
        var formulas = await Run(executor, "excel_czytaj", new { sciezka = "profile.xlsx", zakres = "A4:B5", formuly = true });
        var wrongSheet = await executor.ExecuteAsync(Call("excel_czytaj", new { sciezka = "profile.xlsx", arkusz = "Beton" }), CancellationToken.None);
        var badFormula = await executor.ExecuteAsync(Call("excel_zapisz", new { sciezka = "profile.xlsx", komorka = "C9", wartosc = "=NIEMATAKIEJ(1)" }), CancellationToken.None);

        Assert.Contains("wpisano 9 komórek", created.Text);
        Assert.Contains("A1:C3", created.Text);
        Assert.Contains("B4 = 139,4", sum.Text);
        Assert.Contains("B5 = 139,4", english.Text);
        Assert.Contains("angielskimi", english.Text);
        Assert.Contains("A4 = Razem", text.Text);
        Assert.Contains("wierszy 5, kolumn 3", table.Text);
        Assert.Contains("| A | B | C", table.Text);
        Assert.Contains("2 | HEB300 | 117 | 2026-11-17", table.Text);
        Assert.Contains("3 | IPE200 | 22,4 |", table.Text);
        Assert.Contains("4 | Razem | 139,4", table.Text);
        Assert.Contains("=SUMA(B2:B3)", formulas.Text);
        Assert.False(wrongSheet.Success);
        Assert.Contains("Arkusze:", wrongSheet.Text);
        Assert.False(badFormula.Success);
        Assert.Contains("nie przyjął formuły", badFormula.Text);
    }

    [Fact]
    public async Task PowerPoint_NowaPrezentacjaICzytanie()
    {
        if (!Com.IsInstalled("PowerPoint.Application"))
        {
            return;
        }

        var executor = Executor();
        var created = await Run(executor, "powerpoint_dodaj_slajd", new { sciezka = "przeglad.pptx", tytul = "Harmonogram", tekst = "Projekt wykonawczy do 30.11\nWarsztat od 15.12" });
        var second = await Run(executor, "powerpoint_dodaj_slajd", new { sciezka = "przeglad.pptx", tytul = "Ryzyka", tekst = "Brak decyzji o kotwach" });
        var text = await Run(executor, "powerpoint_czytaj", new { sciezka = "przeglad.pptx" });
        var pdf = await Run(executor, "office_zapisz_jako", new { sciezka = "przeglad.pptx", nowa_sciezka = "przeglad.pdf" });

        Assert.Contains("utworzono prezentację", created.Text);
        Assert.Contains("dodano slajd 1 „Harmonogram” (slajdów: 1)", created.Text);
        Assert.Contains("dodano slajd 2 „Ryzyka” (slajdów: 2)", second.Text);
        Assert.Contains("slajdów: 2", text.Text);
        Assert.Contains("Slajd 1:", text.Text);
        Assert.Contains("Harmonogram", text.Text);
        Assert.Contains("Projekt wykonawczy do 30.11 / Warsztat od 15.12", text.Text);
        Assert.Contains("Slajd 2:", text.Text);
        Assert.Contains("Ryzyka", text.Text);
        Assert.True(new FileInfo(Path.Combine(_root, "przeglad.pdf")).Length > 1000, pdf.Text);
    }

    /// <summary>
    /// Audyt DOKUMENTY-1 na żywym programie: w chwili <c>Open</c> <c>AutomationSecurity</c> = 3 (ForceDisable), w Excelu też
    /// <c>EnableEvents</c> = false; po otwarciu poprzednie wartości wracają. Na naszej instancji ustawiamy przed próbą 2 (ByUI),
    /// żeby przywrócenie różniło się od domyślnego 1.
    /// </summary>
    [Theory]
    [InlineData("Word", "makra.docx")]
    [InlineData("Excel", "makra.xlsx")]
    [InlineData("PowerPoint", "makra.pptx")]
    public void Open_MakraWylaczoneNaCzasOtwarcia_UstawieniaPrzywrocone(string program, string file)
    {
        var kind = (OfficeKind)Enum.Parse(typeof(OfficeKind), program);
        if (!Com.IsInstalled(OfficeHost.ProgId(kind)))
        {
            return;
        }

        var path = Path.Combine(_root, file);
        var excel = kind == OfficeKind.Excel;
        var seen = Com.RunSta(() =>
        {
            using (var host = OfficeHost.Start(kind, visible: false))
            {
                host.CreateNew(path, visible: false);
                host.CloseDocument(save: false);
                if (host.Created)
                {
                    Com.Set(host.App, "AutomationSecurity", 2);
                }

                var before = Com.Int(host.App, "AutomationSecurity");
                var eventsBefore = excel && Com.Bool(host.App, "EnableEvents");
                int? during = null;
                bool? eventsDuring = null;
                host.BeforeOpen = h =>
                {
                    during = Com.Int(h.App, "AutomationSecurity");
                    eventsDuring = excel ? Com.Bool(h.App, "EnableEvents") : (bool?)null;
                };
                host.Open(path, readOnly: true, visible: false);
                var opened = host.Document != null;
                var after = Com.Int(host.App, "AutomationSecurity");
                var eventsAfter = excel && Com.Bool(host.App, "EnableEvents");
                host.Finish(keepOpen: false);
                return new { opened, before, during, after, eventsBefore, eventsDuring, eventsAfter, created = host.Created };
            }
        }, CancellationToken.None, TimeSpan.FromSeconds(120));

        Assert.True(seen.opened);
        Assert.Equal(3, seen.during);
        Assert.Equal(seen.before, seen.after);
        if (seen.created)
        {
            Assert.Equal(2, seen.after);
        }

        if (excel)
        {
            Assert.False(seen.eventsDuring);
            Assert.Equal(seen.eventsBefore, seen.eventsAfter);
        }
    }

    /// <summary>
    /// Prawdziwe makro: skoroszyt <c>.xlsm</c> z <c>Workbook_Open</c>, które wpisuje znacznik do A1. Przez <see cref="OfficeHost.Open"/>
    /// plik się otwiera, a znacznika nie ma; próba kontrolna bez ochrony (AutomationSecurity = 1, domyślne dla automatyzacji)
    /// pokazuje, że makro w tym środowisku działa — inaczej test niczego by nie dowodził. Wpisanie makra wymaga „Ufaj dostępowi
    /// do modelu obiektowego projektu VBA” w Excelu; bez tego (zwykle wyłączone) test kończy się bez sprawdzania. Ustawienia
    /// nie zmieniamy.
    /// </summary>
    [Fact]
    public void Excel_WorkbookOpenZPlikuSieNieUruchamia()
    {
        if (!Com.IsInstalled("Excel.Application"))
        {
            return;
        }

        var path = Path.Combine(_root, "makro.xlsm");
        var outcome = Com.RunSta(() =>
        {
            using (var host = OfficeHost.Start(OfficeKind.Excel, visible: false))
            {
                var workbook = host.CreateNew(path, visible: false);
                object project;
                try
                {
                    project = host.Track(Com.Get(workbook, "VBProject"));
                }
                catch (OfficeException)
                {
                    return null; // brak zaufania do projektu VBA — nie da się wpisać makra
                }

                var components = host.Track(Com.Get(project, "VBComponents"));
                var component = host.Track(Com.Get(components, "Item", Com.Text(workbook, "CodeName")));
                var module = host.Track(Com.Get(component, "CodeModule"));
                Com.Call(module, "AddFromString", "Private Sub Workbook_Open()\r\n    Me.Worksheets(1).Range(\"A1\").Value = \"MAKRO\"\r\nEnd Sub\r\n");
                host.Save();
                host.CloseDocument(save: false);

                host.Open(path, readOnly: true, visible: false);
                var guarded = Marker(host, host.Document);
                host.CloseDocument(save: false);

                var workbooks = host.Track(Com.Get(host.App, "Workbooks"));
                var previous = Com.Get(host.App, "AutomationSecurity");
                string control;
                Com.Set(host.App, "AutomationSecurity", 1);
                try
                {
                    var unguarded = host.Track(Com.Call(workbooks, "Open", path, 0, true));
                    control = Marker(host, unguarded);
                    Com.Call(unguarded, "Close", false);
                }
                finally
                {
                    Com.Set(host.App, "AutomationSecurity", previous);
                }

                host.Finish(keepOpen: false);
                return new[] { guarded, control };
            }
        }, CancellationToken.None, TimeSpan.FromSeconds(120));

        if (outcome == null || outcome[1] != "MAKRO")
        {
            return; // bez dostępu do projektu VBA albo makra nie działają tu wcale — nie ma czego sprawdzać
        }

        Assert.Equal("", outcome[0]);
    }

    private static string Marker(OfficeHost host, object workbook)
    {
        var sheets = host.Track(Com.Get(workbook, "Worksheets"));
        var sheet = host.Track(Com.Get(sheets, "Item", 1));
        var cell = host.Track(Com.Get(sheet, "Range", "A1"));
        return Com.Text(cell, "Value");
    }

    [Fact]
    public async Task Sesja_CzytanieBezPytania_ZmianaZPytaniemIKoniecAuto()
    {
        if (!Com.IsInstalled("Word.Application"))
        {
            return;
        }

        var asked = new List<string>();
        var llm = new ScriptedLlm(
            "{\"krok\":\"wywolania\",\"wywolania\":[{\"narzedzie\":\"word_dopisz\",\"argumenty\":{\"sciezka\":\"pismo.docx\",\"tekst\":\"Dzień dobry,\\nw załączeniu raport R02.\"}}]}",
            "{\"krok\":\"wywolania\",\"wywolania\":[{\"narzedzie\":\"word_czytaj\",\"argumenty\":{\"sciezka\":\"pismo.docx\"}}]}",
            "{\"krok\":\"odpowiedz\",\"tekst\":\"Pismo ma 2 akapity.\"}");
        using var session = new HarnessSession(llm, Profile, Executor(), new SessionOptions
        {
            ConfirmMutation = (call, token) =>
            {
                asked.Add(call.ConfirmationMessage);
                return Task.FromResult(true);
            },
        });

        var write = await session.SendAsync("napisz pismo.docx: Dzień dobry, w załączeniu raport R02.");
        var read = await session.SendAsync("ile akapitów ma pismo?");

        // Zmiana: pytanie, a po zgodzie koniec bez kolejnego wołania modelu (tryb „mieszane”).
        Assert.Single(asked);
        Assert.StartsWith("Utworzyć nowy dokument Worda", asked[0]);
        Assert.Contains("w załączeniu raport R02.", asked[0]);
        Assert.Equal(1, write.ModelCalls);
        Assert.Equal(TurnKind.Answer, write.Kind);
        Assert.True(write.Calls[0].Success, write.Calls[0].Result);
        // Czytanie: bez pytania, model widzi wynik i odpowiada.
        Assert.Equal(2, read.ModelCalls);
        Assert.Equal("Pismo ma 2 akapity.", read.Text);
        Assert.Contains("akapitów: 2", read.Calls[0].Result);
    }
}
