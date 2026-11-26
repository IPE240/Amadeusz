using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using LokalneAI.Harness.Ocr;
using LokalneAI.Harness.Profiles;
using LokalneAI.Harness.Tools;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;

namespace LokalneAI.Harness.Tests;

/// <summary>Zamiana dokumentów na Markdown bez Tesseracta: .docx zbudowany w teście, PDF z warstwą tekstową z PDFsharp, polecenia wykonawcy.</summary>
public sealed class DocumentConverterTests : IDisposable
{
    private const string Ns = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" "
        + "xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\" "
        + "xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"";

    private static readonly ToolDefinition ReadTool = new ToolDefinition("czytaj_dokument", "Czyta dokument jako Markdown.",
        """{"type":"object","properties":{"sciezka":{"type":"string"},"czesc":{"type":"integer"}},"required":["sciezka"]}""");

    private static readonly ToolDefinition WriteTool = new ToolDefinition("dokument_do_md", "Zapisuje dokument jako Markdown.",
        """{"type":"object","properties":{"sciezka":{"type":"string"},"wynik":{"type":"string"},"wzorzec":{"type":"string"}},"required":["sciezka"]}""", mutates: true);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "lokalneai_md_" + Guid.NewGuid().ToString("N"));
    private readonly string _outside = Path.Combine(Path.GetTempPath(), "lokalneai_md_poza_" + Guid.NewGuid().ToString("N"));

    public DocumentConverterTests()
    {
        Directory.CreateDirectory(_root);
        Directory.CreateDirectory(_outside);
    }

    public void Dispose()
    {
        foreach (var folder in new[] { _root, _outside })
        {
            try
            {
                Directory.Delete(folder, true);
            }
            catch (IOException)
            {
                // PDFium bywa jeszcze w folderze.
            }
        }
    }

    private OcrOptions Options(int maxOutput = 4000) => new OcrOptions { AllowedRoots = new List<string> { _root }, WorkingFolder = _root, MaxOutputChars = maxOutput };

    private static ToolCall Call(ToolDefinition tool, object args) => new ToolCall(tool, Paths.Json(JsonSerializer.Serialize(args)), 1, 1);

    [Fact]
    public void Docx_NaglowkiListyTabelePrzypisyBezUsunietegoTekstu()
    {
        var path = FullDocx(Path.Combine(_root, "projekt.docx"));

        var conversion = new DocumentConverter(Options()).Convert(path);

        const string expected = """
            # projekt.docx

            ## Opis techniczny

            ## Konstrukcja

            ### Słupy

            Słupy z HEB300, strona 7.[^1]

            \# nie nagłówek

            - Kotwy M30
              - długość 800 mm

            Kolejność montażu:

            1. Pierwszy
            2. Drugi
              1. Podpunkt

            #### Rozdział własny

            [obraz]Rys. 1

            | Element | Profil | Uwagi |
            | --- | --- | --- |
            | Słup S1 \| HEB300 |  | linia 1<br>linia 2 |

            W kontrolce

            ## Przypisy

            [^1]: Wg PN-EN 1993-1-1.

            """;
        var markdown = conversion.Markdown;
        Assert.Equal(expected.Replace("\r\n", "\n"), markdown.Substring(markdown.IndexOf("# projekt.docx", StringComparison.Ordinal)));
        Assert.DoesNotContain("USUNIĘTE", markdown);
        Assert.DoesNotContain("PAGE", markdown);
        Assert.StartsWith("---\nzrodlo: " + path + "\ntyp: docx\nutworzono: ", markdown);
        Assert.Matches(new Regex(@"\nutworzono: \d{4}-\d{2}-\d{2} \d{2}:\d{2}\nmetoda: tekst z pliku Word\nprogram: Amadeusz \(bez AI\)\nuwagi:\n  - 1 obraz w dokumencie pominięty \(tekstu z obrazów nie czytam\)\n---\n\n# projekt.docx\n"), markdown);
        Assert.EndsWith("1993-1-1.\n", markdown);
        Assert.Equal("docx", conversion.Kind);
        Assert.Equal(0, conversion.Pages);
        Assert.Equal(0, conversion.OcrPages);
        Assert.Null(conversion.OcrConfidence);
        Assert.Equal(new[] { "1 obraz w dokumencie pominięty (tekstu z obrazów nie czytam)" }, conversion.Notes);
        Assert.StartsWith("docx, ", conversion.Summary());
        Assert.EndsWith(" znaków", conversion.Summary());
    }

    [Fact]
    public void Docx_BezRelacjiIStylow_NaglowekPoIdentyfikatorze()
    {
        var path = Path.Combine(_root, "goly.docx");
        WriteZip(path, new Dictionary<string, string>
        {
            ["word/document.xml"] = Document(P("Wstęp", "<w:pStyle w:val=\"Nagwek1\"/>") + P("Treść akapitu.")
                + "<w:p><w:r><w:drawing/></w:r></w:p><w:p><w:r><w:pict/></w:r></w:p><w:p><w:r><w:drawing/></w:r></w:p>"),
        });

        var conversion = new DocumentConverter(Options()).Convert(path);

        Assert.Contains("\n## Wstęp\n\nTreść akapitu.\n\n[obraz]\n\n[obraz]\n\n[obraz]\n", conversion.Markdown);
        Assert.Contains("3 obrazy w dokumencie pominięte (tekstu z obrazów nie czytam)", conversion.Notes);
    }

    [Fact]
    public void Docx_UszkodzonyZaszyfrowanyIStaryFormat()
    {
        var converter = new DocumentConverter(Options());
        var broken = Path.Combine(_root, "zly.docx");
        File.WriteAllText(broken, "to nie jest zip");
        var encrypted = Path.Combine(_root, "haslo.docx");
        File.WriteAllBytes(encrypted, new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, 0, 0, 0, 0 });
        var old = Path.Combine(_root, "stary.doc");
        File.WriteAllText(old, "x");
        var text = Path.Combine(_root, "notatka.txt");
        File.WriteAllText(text, "x");

        Assert.Contains("nie jest poprawnym plikiem .docx", Assert.Throws<OcrException>(() => converter.Convert(broken)).Message);
        Assert.Contains("zaszyfrowany", Assert.Throws<OcrException>(() => converter.Convert(encrypted)).Message);
        var oldError = Assert.Throws<OcrException>(() => converter.Convert(old)).Message;
        Assert.Contains(".docx", oldError);
        Assert.Contains("office_zapisz_jako", oldError);
        Assert.Contains(".pdf", Assert.Throws<OcrException>(() => converter.Convert(text)).Message);
        Assert.Contains("nie ma pliku", Assert.Throws<OcrException>(() => converter.Convert(Path.Combine(_root, "brak.pdf"))).Message);
    }

    [Fact]
    public void Pdf_StronyZWarstwyTekstowejIPustaStrona()
    {
        var pdf = MakePdf(Path.Combine(_root, "protokol.pdf"), pages: 2, blankPage: true);
        var options = Options();
        options.OcrWhenNoText = false;   // pusta strona bez OCR (bez Tesseracta i pobierania danych)

        var conversion = new DocumentConverter(options).Convert(pdf);

        var markdown = conversion.Markdown;
        Assert.StartsWith("---\nzrodlo: " + pdf + "\ntyp: pdf\nutworzono: ", markdown);
        Assert.Contains("\nmetoda: warstwa tekstowa 2 strony, bez tekstu 1 strona\nprogram: Amadeusz (bez AI)\n", markdown);
        Assert.Contains("\n---\n\n# protokol.pdf\n\n## Strona 1\n\nStrona 1. Protokół odbioru konstrukcji stalowej hali\n", markdown);
        Assert.Contains("kotwy M30", markdown);
        Assert.Contains("\n## Strona 2\n\nStrona 2. Protokół", markdown);
        Assert.Contains("\n## Strona 3\n\n(pusta strona)\n", markdown);
        Assert.Contains("1 strona bez warstwy tekstowej — OCR stron bez tekstu jest wyłączony w ustawieniach.", conversion.Notes);
        Assert.DoesNotContain("\n\n\n", markdown);
        Assert.EndsWith("(pusta strona)\n", markdown);
        Assert.Equal(3, conversion.Pages);
        Assert.Equal(0, conversion.OcrPages);
        Assert.Null(conversion.OcrConfidence);
        Assert.StartsWith("pdf, 3 strony, ", conversion.Summary());
    }

    [Fact]
    public void Pdf_Uszkodzony_BladPoPolsku()
    {
        var pdf = Path.Combine(_root, "zly.pdf");
        File.WriteAllText(pdf, "%PDF-1.4 nic");

        var error = Assert.Throws<OcrException>(() => new DocumentConverter(Options()).Convert(pdf));

        Assert.StartsWith("BŁĄD", error.Message);
    }

    [Fact]
    public void Podsumowanie_SciezkaWynikuIObslugiwaneTypy()
    {
        var conversion = new DocumentConversion { Kind = "pdf", Pages = 12, OcrPages = 2, OcrConfidence = 0.912, Markdown = new string('x', 23456) };
        var image = new DocumentConversion { Kind = "obraz", Pages = 1, OcrPages = 1, OcrConfidence = 0.88, Markdown = "abcd" };

        Assert.Equal("pdf, 12 stron (2 przez OCR, 91% pewności), 23 456 znaków", conversion.Summary());
        Assert.Equal("obraz, OCR 88% pewności, 4 znaki", image.Summary());
        Assert.Equal(@"C:\x\raport.pdf.md", DocumentConverter.MarkdownPathFor(@"C:\x\raport.pdf"));
        Assert.NotEqual(DocumentConverter.MarkdownPathFor("raport.pdf"), DocumentConverter.MarkdownPathFor("raport.docx"));
        Assert.True(DocumentConverter.IsSupported(@"C:\x\A.DOCX"));
        Assert.True(DocumentConverter.IsSupported("skan.tiff"));
        Assert.False(DocumentConverter.IsSupported("stary.doc"));
        Assert.False(DocumentConverter.IsSupported("animacja.gif"));
        Assert.Equal(new[] { ".docx", ".pdf", ".png", ".jpg", ".jpeg", ".tif", ".tiff", ".bmp" }, DocumentConverter.Extensions);
    }

    [Fact]
    public void Podzial_NaGranicachAkapitowITwardoDlugiBlok()
    {
        var text = string.Join("\n\n", Enumerable.Range(1, 10).Select(i => "Akapit " + i + " " + new string('a', 40))) + "\n\n" + new string('b', 250) + "\n";

        var parts = DocumentConverter.SplitParts(text, 100);

        Assert.All(parts, p => Assert.True(p.Length <= 100, p.Length + ": " + p));
        Assert.Equal("Akapit 1 " + new string('a', 40) + "\n\nAkapit 2 " + new string('a', 40), parts[0]);
        var hard = parts.Where(p => p.StartsWith("b", StringComparison.Ordinal)).ToList();
        Assert.Equal(new[] { 100, 100, 50 }, hard.Select(p => p.Length));
        Assert.Equal(text.TrimEnd('\n'), string.Join("\n\n", parts.Except(hard)) + "\n\n" + string.Concat(hard));
    }

    [Fact]
    public void ZapisDoPliku_Utf8BezBomINigdyNaZrodlo()
    {
        var path = FullDocx(Path.Combine(_root, "projekt.docx"));
        var converter = new DocumentConverter(Options());

        var written = converter.ConvertToFile(path);
        var other = converter.ConvertToFile(path, Path.Combine(_root, "nowy", "opis.md"));

        Assert.Equal(path + ".md", written);
        var bytes = File.ReadAllBytes(written);
        Assert.Equal((byte)'-', bytes[0]);
        Assert.Contains("## Konstrukcja", Encoding.UTF8.GetString(bytes));
        Assert.True(File.Exists(other));
        Assert.Throws<OcrException>(() => converter.ConvertToFile(path, path));
    }

    [Fact]
    public async Task CzytajDokument_CzesciZPamieciBezPonownejZamiany()
    {
        var path = Path.Combine(_root, "dlugi.docx");
        WriteZip(path, new Dictionary<string, string>
        {
            ["word/document.xml"] = Document(string.Concat(Enumerable.Range(1, 40).Select(i => P("Akapit numer " + i + " z tekstem opisu technicznego hali stalowej.")))),
        });
        var executor = new OcrExecutor(Options(maxOutput: 300));

        Assert.Equal(ConfirmationKind.None, executor.Decide(Call(ReadTool, new { sciezka = "dlugi.docx" })).Kind);
        var first = await executor.ExecuteAsync(Call(ReadTool, new { sciezka = "dlugi.docx" }), CancellationToken.None);
        Assert.True(first.Success, first.Text);
        var total = int.Parse(Regex.Match(first.Text, @"część 1 z (\d+)\n").Groups[1].Value);
        Assert.True(total > 3, first.Text);
        Assert.StartsWith("OK " + path + " — docx, ", first.Text);
        Assert.Contains("\n---\nzrodlo: ", first.Text);
        Assert.EndsWith("\n… dalsza część: czytaj_dokument z czesc=2", first.Text);

        var second = await executor.ExecuteAsync(Call(ReadTool, new { sciezka = "dlugi.docx", czesc = "2" }), CancellationToken.None);
        var last = await executor.ExecuteAsync(Call(ReadTool, new { sciezka = "dlugi.docx", czesc = total }), CancellationToken.None);
        var beyond = await executor.ExecuteAsync(Call(ReadTool, new { sciezka = "dlugi.docx", czesc = total + 1 }), CancellationToken.None);

        Assert.True(second.Success, second.Text);
        Assert.Contains("część 2 z " + total + "\n", second.Text);
        Assert.Contains("czesc=3", second.Text);
        foreach (var result in new[] { first, second, last })
        {
            var body = result.Text.Substring(result.Text.IndexOf('\n') + 1);
            body = Regex.Replace(body, @"\n… dalsza część: czytaj_dokument z czesc=\d+$", "");
            Assert.True(body.Length <= 300, body.Length + ": " + body);
        }

        Assert.True(last.Success, last.Text);
        Assert.Contains("Akapit numer 40 z tekstem", last.Text);
        Assert.DoesNotContain("dalsza część", last.Text);
        Assert.False(beyond.Success);
        Assert.Contains("od 1 do " + total, beyond.Text);
        Assert.Equal(1, executor.ConversionCount);   // kolejne części z pamięci

        // Zmieniony plik (inny rozmiar i czas zapisu) jest zamieniany od nowa.
        WriteZip(path, new Dictionary<string, string> { ["word/document.xml"] = Document(P("Nowa treść.")) });
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));
        var changed = await executor.ExecuteAsync(Call(ReadTool, new { sciezka = "dlugi.docx" }), CancellationToken.None);
        Assert.Contains("Nowa treść.", changed.Text);
        Assert.Contains("część 1 z 1\n", changed.Text);
        Assert.Equal(2, executor.ConversionCount);
    }

    [Fact]
    public void CzytajDokument_DecyzjeOdrzucajaZlyTypFolderIPozaDozwolonymi()
    {
        var executor = new OcrExecutor(Options());
        File.WriteAllText(Path.Combine(_root, "stary.doc"), "x");
        File.WriteAllText(Path.Combine(_outside, "obcy.docx"), "x");

        var old = executor.Decide(Call(ReadTool, new { sciezka = "stary.doc" }));
        Assert.Equal(ConfirmationKind.Reject, old.Kind);
        Assert.Contains("zapisz go jako .docx", old.Message);
        Assert.Equal(ConfirmationKind.Reject, executor.Decide(Call(ReadTool, new { sciezka = "." })).Kind);
        Assert.Equal(ConfirmationKind.Reject, executor.Decide(Call(ReadTool, new { sciezka = Path.Combine(_outside, "obcy.docx") })).Kind);
    }

    [Fact]
    public async Task DokumentDoMd_JedenPlikPytaOstrzegaINieWychodziPozaFoldery()
    {
        FullDocx(Path.Combine(_root, "projekt.docx"));
        File.WriteAllText(Path.Combine(_root, "stary.doc"), "x");
        var executor = new OcrExecutor(Options());

        var fresh = executor.Decide(Call(WriteTool, new { sciezka = "projekt.docx" }));
        Assert.Equal(ConfirmationKind.Ask, fresh.Kind);
        Assert.False(fresh.Dangerous);
        Assert.Contains(Path.Combine(_root, "projekt.docx.md"), fresh.Message);

        Assert.Equal(ConfirmationKind.Reject, executor.Decide(Call(WriteTool, new { sciezka = "projekt.docx", wynik = Path.Combine(_outside, "x.md") })).Kind);
        Assert.Equal(ConfirmationKind.Reject, executor.Decide(Call(WriteTool, new { sciezka = "projekt.docx", wynik = "projekt.txt" })).Kind);
        Assert.Equal(ConfirmationKind.Reject, executor.Decide(Call(WriteTool, new { sciezka = "projekt.docx", wynik = "brak\\x.md" })).Kind);
        Assert.Equal(ConfirmationKind.Reject, executor.Decide(Call(WriteTool, new { sciezka = "stary.doc" })).Kind);
        Assert.Equal(ConfirmationKind.Reject, executor.Decide(Call(WriteTool, new { sciezka = _outside })).Kind);

        var written = await executor.ExecuteAsync(Call(WriteTool, new { sciezka = "projekt.docx" }), CancellationToken.None);
        Assert.True(written.Success, written.Text);
        Assert.StartsWith("OK " + Path.Combine(_root, "projekt.docx") + " → " + Path.Combine(_root, "projekt.docx.md") + ": docx, ", written.Text);
        Assert.Contains("\nUwaga: 1 obraz w dokumencie pominięty", written.Text);
        var bytes = File.ReadAllBytes(Path.Combine(_root, "projekt.docx.md"));
        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, "plik z BOM");
        Assert.StartsWith("---\nzrodlo: ", Encoding.UTF8.GetString(bytes));

        var again = executor.Decide(Call(WriteTool, new { sciezka = "projekt.docx" }));
        Assert.Equal(ConfirmationKind.Ask, again.Kind);
        Assert.True(again.Dangerous);
        Assert.Contains("UWAGA: 1 plik .md już istnieje i zostanie nadpisany", again.Message);

        Directory.CreateDirectory(Path.Combine(_root, "wyniki"));
        var intoFolder = executor.Decide(Call(WriteTool, new { sciezka = "projekt.docx", wynik = "wyniki" }));
        Assert.Contains(Path.Combine(_root, "wyniki", "projekt.docx.md"), intoFolder.Message);
    }

    [Fact]
    public async Task DokumentDoMd_FolderZeWzorcemDoInnegoFolderuIBledyBezPrzerywania()
    {
        var folder = Path.Combine(_root, "dokumenty");
        Directory.CreateDirectory(folder);
        FullDocx(Path.Combine(folder, "a.docx"));
        WriteZip(Path.Combine(folder, "b.docx"), new Dictionary<string, string> { ["word/document.xml"] = Document(P("Drugi dokument.")) });
        File.WriteAllText(Path.Combine(folder, "zly.docx"), "uszkodzony");
        MakePdf(Path.Combine(folder, "c.pdf"), pages: 1);
        File.WriteAllText(Path.Combine(folder, "notatka.txt"), "x");
        var executor = new OcrExecutor(Options());

        var ask = executor.Decide(Call(WriteTool, new { sciezka = "dokumenty", wynik = "md", wzorzec = "*.docx" }));
        Assert.Equal(ConfirmationKind.Ask, ask.Kind);
        Assert.False(ask.Dangerous);
        Assert.Contains("Zamienić 3 pliki na Markdown i zapisać w " + Path.Combine(_root, "md"), ask.Message);
        Assert.Contains("a.docx → a.docx.md", ask.Message);
        Assert.Contains("zostanie utworzony", ask.Message);
        Assert.DoesNotContain("c.pdf", ask.Message);
        Assert.Equal(ConfirmationKind.Reject, executor.Decide(Call(WriteTool, new { sciezka = "dokumenty", wzorzec = "..\\*.docx" })).Kind);
        Assert.Equal(ConfirmationKind.Reject, executor.Decide(Call(WriteTool, new { sciezka = "dokumenty", wzorzec = "*.xlsx" })).Kind);
        Assert.Equal(ConfirmationKind.Reject, executor.Decide(Call(WriteTool, new { sciezka = "dokumenty", wynik = _outside })).Kind);

        var result = await executor.ExecuteAsync(Call(WriteTool, new { sciezka = "dokumenty", wynik = "md", wzorzec = "*.docx" }), CancellationToken.None);

        Assert.True(result.Success, result.Text);
        Assert.StartsWith("OK Markdown z 2 plików w " + folder + " → " + Path.Combine(_root, "md") + ":", result.Text);
        Assert.Contains("\na.docx → a.docx.md: docx, ", result.Text);
        Assert.Contains("\nb.docx → b.docx.md: docx, ", result.Text);
        Assert.Contains("\nzly.docx: BŁĄD", result.Text);
        Assert.EndsWith("\nNie udało się: 1 plik.", result.Text);
        Assert.Contains("Drugi dokument.", File.ReadAllText(Path.Combine(_root, "md", "b.docx.md")));
        Assert.False(File.Exists(Path.Combine(_root, "md", "c.pdf.md")));

        var all = await executor.ExecuteAsync(Call(WriteTool, new { sciezka = "dokumenty", wzorzec = "*.pdf" }), CancellationToken.None);
        Assert.True(all.Success, all.Text);
        Assert.Contains("c.pdf → c.pdf.md: pdf, 1 strona, ", all.Text);
        Assert.Contains("## Strona 1", File.ReadAllText(Path.Combine(folder, "c.pdf.md")));
    }

    [Fact]
    public void NazwyPolecen()
        => Assert.Equal(new[] { "czytaj_dokument", "dokument_do_md" }, OcrExecutor.ReadTools);

    /// <summary>Dokument z polskimi identyfikatorami stylów, listami, tabelą ze scaloną komórką, usuniętą zmianą, obrazem i przypisem.</summary>
    internal static string FullDocx(string path)
    {
        var body = string.Concat(
            P("Opis techniczny", "<w:pStyle w:val=\"Tytu\"/>"),
            P("Konstrukcja", "<w:pStyle w:val=\"Nagwek1\"/>"),
            P("Słupy", "<w:pStyle w:val=\"Nagwek2\"/>"),
            "<w:p><w:r><w:t>Słupy z</w:t></w:r><w:r><w:t xml:space=\"preserve\"> </w:t></w:r><w:r><w:t>HEB300</w:t></w:r>"
                + "<w:del w:id=\"1\" w:author=\"x\"><w:r><w:delText>USUNIĘTE</w:delText></w:r></w:del>"
                + "<w:r><w:t xml:space=\"preserve\">, strona </w:t></w:r>"
                + "<w:r><w:fldChar w:fldCharType=\"begin\"/></w:r><w:r><w:instrText xml:space=\"preserve\"> PAGE </w:instrText></w:r>"
                + "<w:r><w:fldChar w:fldCharType=\"separate\"/></w:r><w:r><w:t>7</w:t></w:r><w:r><w:fldChar w:fldCharType=\"end\"/></w:r>"
                + "<w:r><w:t>.</w:t></w:r><w:r><w:footnoteReference w:id=\"1\"/></w:r></w:p>",
            P("# nie nagłówek"),
            P("Kotwy M30", "<w:numPr><w:ilvl w:val=\"0\"/><w:numId w:val=\"1\"/></w:numPr>"),
            P("długość 800 mm", "<w:numPr><w:ilvl w:val=\"1\"/><w:numId w:val=\"1\"/></w:numPr>"),
            "<w:p/>",
            P("Kolejność montażu:"),
            P("Pierwszy", "<w:numPr><w:ilvl w:val=\"0\"/><w:numId w:val=\"2\"/></w:numPr>"),
            P("Drugi", "<w:numPr><w:ilvl w:val=\"0\"/><w:numId w:val=\"2\"/></w:numPr>"),
            P("Podpunkt", "<w:numPr><w:ilvl w:val=\"1\"/><w:numId w:val=\"2\"/></w:numPr>"),
            P("Rozdział własny", "<w:pStyle w:val=\"Moj\"/>"),
            "<w:p><w:r><w:drawing><wp:inline><wp:docPr id=\"1\" name=\"Rysunek\"/></wp:inline></w:drawing></w:r><w:r><w:t>Rys. 1</w:t></w:r></w:p>",
            "<w:tbl><w:tblPr/><w:tblGrid><w:gridCol/><w:gridCol/><w:gridCol/></w:tblGrid>"
                + "<w:tr><w:tc>" + P("Element") + "</w:tc><w:tc>" + P("Profil") + "</w:tc><w:tc>" + P("Uwagi") + "</w:tc></w:tr>"
                + "<w:tr><w:tc><w:tcPr><w:gridSpan w:val=\"2\"/></w:tcPr>" + P("Słup S1 | HEB300") + "</w:tc><w:tc>" + P("linia 1") + P("linia 2") + "</w:tc></w:tr>"
                + "</w:tbl>",
            "<w:sdt><w:sdtPr><w:alias w:val=\"Pole\"/></w:sdtPr><w:sdtContent>" + P("W kontrolce") + "</w:sdtContent></w:sdt>");

        const string styles = """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <w:styles xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
              <w:style w:type="paragraph" w:default="1" w:styleId="Normalny"><w:name w:val="Normal"/></w:style>
              <w:style w:type="paragraph" w:styleId="Tytu"><w:name w:val="Title"/><w:basedOn w:val="Normalny"/></w:style>
              <w:style w:type="paragraph" w:styleId="Nagwek1"><w:name w:val="heading 1"/><w:basedOn w:val="Normalny"/><w:pPr><w:outlineLvl w:val="0"/></w:pPr></w:style>
              <w:style w:type="paragraph" w:styleId="Nagwek2"><w:name w:val="heading 2"/><w:basedOn w:val="Normalny"/><w:pPr><w:outlineLvl w:val="1"/></w:pPr></w:style>
              <w:style w:type="paragraph" w:styleId="Moj"><w:name w:val="Mój rozdział"/><w:basedOn w:val="Normalny"/><w:pPr><w:outlineLvl w:val="2"/></w:pPr></w:style>
            </w:styles>
            """;
        const string numbering = """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <w:numbering xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
              <w:abstractNum w:abstractNumId="10">
                <w:lvl w:ilvl="0"><w:start w:val="1"/><w:numFmt w:val="bullet"/><w:lvlText w:val="•"/></w:lvl>
                <w:lvl w:ilvl="1"><w:start w:val="1"/><w:numFmt w:val="bullet"/><w:lvlText w:val="o"/></w:lvl>
              </w:abstractNum>
              <w:abstractNum w:abstractNumId="20">
                <w:lvl w:ilvl="0"><w:start w:val="1"/><w:numFmt w:val="decimal"/><w:lvlText w:val="%1."/></w:lvl>
                <w:lvl w:ilvl="1"><w:start w:val="1"/><w:numFmt w:val="lowerLetter"/><w:lvlText w:val="%2)"/></w:lvl>
              </w:abstractNum>
              <w:num w:numId="1"><w:abstractNumId w:val="10"/></w:num>
              <w:num w:numId="2"><w:abstractNumId w:val="20"/></w:num>
            </w:numbering>
            """;
        const string footnotes = """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <w:footnotes xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
              <w:footnote w:type="separator" w:id="-1"><w:p><w:r><w:separator/></w:r></w:p></w:footnote>
              <w:footnote w:type="continuationSeparator" w:id="0"><w:p><w:r><w:continuationSeparator/></w:r></w:p></w:footnote>
              <w:footnote w:id="1"><w:p><w:r><w:footnoteRef/></w:r><w:r><w:t xml:space="preserve"> Wg PN-EN 1993-1-1.</w:t></w:r></w:p></w:footnote>
            </w:footnotes>
            """;
        const string packageRels = """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/>
            </Relationships>
            """;
        const string documentRels = """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>
              <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/numbering" Target="numbering.xml"/>
              <Relationship Id="rId3" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/footnotes" Target="footnotes.xml"/>
            </Relationships>
            """;
        WriteZip(path, new Dictionary<string, string>
        {
            ["[Content_Types].xml"] = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"/>",
            ["_rels/.rels"] = packageRels,
            ["word/_rels/document.xml.rels"] = documentRels,
            ["word/document.xml"] = Document(body),
            ["word/styles.xml"] = styles,
            ["word/numbering.xml"] = numbering,
            ["word/footnotes.xml"] = footnotes,
        });
        return path;
    }

    internal static string Document(string body)
        => "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><w:document " + Ns + "><w:body>" + body + "<w:sectPr/></w:body></w:document>";

    internal static string P(string text, string properties = "")
        => "<w:p>" + (properties.Length > 0 ? "<w:pPr>" + properties + "</w:pPr>" : "") + "<w:r><w:t xml:space=\"preserve\">" + text + "</w:t></w:r></w:p>";

    internal static void WriteZip(string path, IDictionary<string, string> entries)
    {
        using var stream = new FileStream(path, FileMode.Create, FileAccess.ReadWrite);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create);
        foreach (var entry in entries)
        {
            using var writer = new StreamWriter(zip.CreateEntry(entry.Key).Open(), new UTF8Encoding(false));
            writer.Write(entry.Value.TrimStart());
        }
    }

    /// <summary>PDF z warstwą tekstową (PDFsharp, Arial z Windows); <paramref name="blankPage"/> dokłada pustą stronę na końcu.</summary>
    internal static string MakePdf(string path, int pages, bool blankPage = false)
    {
        GlobalFontSettings.FontResolver ??= new WindowsFontResolver();
        using var document = new PdfDocument();
        for (var p = 0; p < pages; p++)
        {
            var page = document.AddPage();
            using var graphics = XGraphics.FromPdfPage(page);
            var font = new XFont("Arial", 13);
            graphics.DrawString("Strona " + (p + 1) + ". Protokół odbioru konstrukcji stalowej hali", font, XBrushes.Black, new XPoint(60, 90));
            graphics.DrawString("Słupy główne HEB300 ze stali S355J2, kotwy M30 długości 800 mm.", font, XBrushes.Black, new XPoint(60, 116));
        }

        if (blankPage)
        {
            document.AddPage();
        }

        document.Save(path);
        return path;
    }

    /// <summary>PDFsharp (wersja Core) nie zna czcionek Windows — podajemy Arial z folderu Fonts.</summary>
    private sealed class WindowsFontResolver : IFontResolver
    {
        public byte[] GetFont(string faceName) => File.ReadAllBytes(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), faceName));

        public FontResolverInfo ResolveTypeface(string familyName, bool bold, bool italic) => new FontResolverInfo(bold ? "arialbd.ttf" : "arial.ttf");
    }
}

/// <summary>
/// Zamiana obrazów i skanów na Markdown na prawdziwym Tesseracie. Bez danych języków (<c>%LOCALAPPDATA%\LokalneAI\tessdata</c>)
/// próby przechodzą bez sprawdzania, jak <see cref="OcrLiveTests"/>.
/// </summary>
public sealed class DocumentConverterLiveTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "lokalneai_md_live_" + Guid.NewGuid().ToString("N"));

    public DocumentConverterLiveTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, true);
        }
        catch (IOException)
        {
            // PDFium bywa jeszcze w folderze.
        }
    }

    private static bool Ready => OcrEngine.IsAvailable() && OcrLanguages.Missing(OcrLanguages.DefaultFolder, "pol+eng").Count == 0;

    [Fact]
    public void Obraz_PngITiffPrzezOcr()
    {
        if (!Ready)
        {
            return;
        }

        var pdf = DocumentConverterTests.MakePdf(Path.Combine(_root, "zrodlo.pdf"), pages: 1);
        var png = Path.Combine(_root, "skan.png");
        File.WriteAllBytes(png, PdfTools.RenderPng(pdf, 1, 250));
        var tiff = Path.Combine(_root, "skan.tif");
        using (var pix = Tesseract.Pix.LoadFromFile(png))
        {
            pix.Save(tiff, Tesseract.ImageFormat.Tiff);
        }

        var converter = new DocumentConverter(new OcrOptions());

        foreach (var image in new[] { png, tiff })
        {
            var conversion = converter.Convert(image);
            Assert.Equal("obraz", conversion.Kind);
            Assert.Equal(1, conversion.Pages);
            Assert.Equal(1, conversion.OcrPages);
            Assert.True(conversion.OcrConfidence > 0.8, conversion.Summary());
            Assert.Matches(new Regex(@"\nmetoda: OCR \(pol\+eng\), pewność \d+%\n"), conversion.Markdown);
            Assert.Matches(new Regex(@"\n## Tekst \(OCR, \d+% pewności\)\n\n"), conversion.Markdown);
            Assert.Contains("HEB300", conversion.Markdown);
            Assert.StartsWith("obraz, OCR ", conversion.Summary());
        }
    }

    [Fact]
    public void Pdf_SkanBezWarstwyTekstowejPrzezOcr()
    {
        if (!Ready)
        {
            return;
        }

        var source = DocumentConverterTests.MakePdf(Path.Combine(_root, "zrodlo.pdf"), pages: 1);
        var png = Path.Combine(_root, "strona.png");
        File.WriteAllBytes(png, PdfTools.RenderPng(source, 1, 200));
        var scan = Path.Combine(_root, "skan.pdf");
        using (var document = new PdfDocument())
        {
            var page = document.AddPage();
            using (var graphics = XGraphics.FromPdfPage(page))
            using (var image = XImage.FromFile(png))
            {
                graphics.DrawImage(image, 0, 0, page.Width.Point, page.Height.Point);
            }

            document.Save(scan);
        }

        var conversion = new DocumentConverter(new OcrOptions()).Convert(scan);

        Assert.Equal(1, conversion.Pages);
        Assert.Equal(1, conversion.OcrPages);
        Assert.NotNull(conversion.OcrConfidence);
        Assert.Matches(new Regex(@"\n## Strona 1 \(OCR, \d+% pewności\)\n\n"), conversion.Markdown);
        Assert.Matches(new Regex(@"\nmetoda: OCR 1 strona \(pol\+eng, pewność \d+%\)\n"), conversion.Markdown);
        Assert.Contains("HEB300", conversion.Markdown);
        Assert.Contains("(1 przez OCR, ", conversion.Summary());
    }
}
