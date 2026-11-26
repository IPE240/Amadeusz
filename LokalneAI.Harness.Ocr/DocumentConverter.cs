using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;
using System.Xml.Linq;
using Tesseract;

namespace LokalneAI.Harness.Ocr
{
    /// <summary>Wynik zamiany dokumentu na Markdown (<see cref="DocumentConverter.Convert"/>).</summary>
    public sealed class DocumentConversion
    {
        /// <summary>Pełna ścieżka dokumentu źródłowego.</summary>
        public string SourcePath { get; set; }

        /// <summary>Cały dokument w Markdown: nagłówek YAML, tytuł (nazwa pliku) i treść; kończy się jednym znakiem nowej linii.</summary>
        public string Markdown { get; set; }

        /// <summary>Rodzaj źródła: <c>docx</c>, <c>pdf</c> albo <c>obraz</c>.</summary>
        public string Kind { get; set; }

        /// <summary>Strony PDF; 1 dla obrazu (więcej dla wielostronicowego TIFF); 0 dla dokumentu Word.</summary>
        public int Pages { get; set; }

        /// <summary>Ile stron albo obrazów przeczytał OCR.</summary>
        public int OcrPages { get; set; }

        /// <summary>Średnia pewność OCR 0–1 ze stron czytanych przez OCR; null, gdy OCR nie był potrzebny.</summary>
        public double? OcrConfidence { get; set; }

        /// <summary>Uwagi po polsku, np. „3 obrazy w dokumencie pominięte (tekstu z obrazów nie czytam)”.</summary>
        public IList<string> Notes { get; } = new List<string>();

        /// <summary>Jedna linia po polsku, np. „pdf, 12 stron (2 przez OCR, 91% pewności), 23 456 znaków”.</summary>
        public string Summary()
        {
            var text = new StringBuilder(string.IsNullOrEmpty(Kind) ? "dokument" : Kind);
            var confidence = OcrConfidence.HasValue ? DocumentConverter.Percent(OcrConfidence.Value) + "% pewności" : null;
            if (Kind == "pdf" || Pages > 1)
            {
                text.Append(", ").Append(DocumentConverter.Count(Pages, "strona", "strony", "stron"));
                if (OcrPages > 0)
                {
                    text.Append(" (").Append(OcrPages).Append(" przez OCR").Append(confidence != null ? ", " + confidence : "").Append(')');
                }
            }
            else if (OcrPages > 0)
            {
                text.Append(", OCR").Append(confidence != null ? " " + confidence : "");
            }

            text.Append(", ").Append(DocumentConverter.Count((Markdown ?? "").Length, "znak", "znaki", "znaków"));
            return text.ToString();
        }
    }

    /// <summary>
    /// Zamiana dokumentu na Markdown skryptem, bez modelu AI: Word (.docx — własny odczyt pakietu OpenXML: nagłówki, listy,
    /// tabele, przypisy), PDF (warstwa tekstowa przez PDFium, strony bez tekstu przez OCR) i obrazy (.png, .jpg, .tif, .bmp —
    /// OCR Tesseractem). Wynik jest stały i czytelny dla modelu: nagłówek YAML (źródło, typ, czas, metoda), tytuł z nazwy
    /// pliku, potem treść. Błędy to <see cref="OcrException"/> z komunikatem po polsku.
    /// </summary>
    public sealed class DocumentConverter
    {
        /// <summary>Strona PDF z mniejszą liczbą znaków w warstwie tekstowej jest traktowana jak skan.</summary>
        internal const int MinPageText = 20;

        private static readonly string[] SupportedExtensions = { ".docx", ".pdf", ".png", ".jpg", ".jpeg", ".tif", ".tiff", ".bmp" };

        private static readonly NumberFormatInfo GroupedNumbers = new NumberFormatInfo { NumberGroupSeparator = " ", NumberGroupSizes = new[] { 3 } };

        private readonly OcrOptions _options;
        private readonly OcrEngine _engine;

        /// <summary>Tworzy zamianę z ustawieniami OCR (języki, OCR stron bez tekstu, łączenie dzielonych wyrazów); <paramref name="engine"/> null = nowy silnik z tymi ustawieniami.</summary>
        public DocumentConverter(OcrOptions options, OcrEngine engine = null)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
            _engine = engine ?? new OcrEngine(_options);
        }

        /// <summary>Obsługiwane rozszerzenia: .docx .pdf .png .jpg .jpeg .tif .tiff .bmp.</summary>
        public static IReadOnlyList<string> Extensions { get; } = Array.AsReadOnly(SupportedExtensions);

        /// <summary>Czy plik o tej ścieżce da się zamienić na Markdown (po rozszerzeniu).</summary>
        public static bool IsSupported(string path) => SupportedExtensions.Contains(Extension(path), StringComparer.OrdinalIgnoreCase);

        /// <summary>Domyślny plik wynikowy: ścieżka z dopisanym „.md” (raport.pdf → raport.pdf.md), więc raport.pdf i raport.docx się nie nadpisują.</summary>
        public static string MarkdownPathFor(string path)
        {
            if (path == null)
            {
                throw new ArgumentNullException(nameof(path));
            }

            return path + ".md";
        }

        /// <summary>
        /// Zamienia dokument na Markdown. PDF czyta wszystkie strony (bez limitu), przerwanie sprawdza między stronami.
        /// Błąd (zły typ, stary .doc, plik uszkodzony albo zaszyfrowany, brak danych OCR, gdy OCR jest potrzebny) — <see cref="OcrException"/>.
        /// </summary>
        public DocumentConversion Convert(string path, CancellationToken cancellationToken = default(CancellationToken))
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new OcrException("BŁĄD: brak ścieżki dokumentu.");
            }

            string full;
            try
            {
                full = Path.GetFullPath(Environment.ExpandEnvironmentVariables(path.Trim().Trim('"')));
            }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException)
            {
                throw new OcrException("BŁĄD: niepoprawna ścieżka " + path + " (" + e.Message + ").", e);
            }

            var problem = UnsupportedProblem(full);
            if (problem != null)
            {
                throw new OcrException(problem);
            }

            if (!File.Exists(full))
            {
                throw new OcrException("BŁĄD: nie ma pliku " + full);
            }

            cancellationToken.ThrowIfCancellationRequested();
            var conversion = new DocumentConversion { SourcePath = full };
            string body;
            string method;
            try
            {
                switch (Extension(full).ToLowerInvariant())
                {
                    case ".docx":
                        conversion.Kind = "docx";
                        body = new DocxReader(conversion).Read(full, cancellationToken);
                        method = "tekst z pliku Word";
                        break;
                    case ".pdf":
                        conversion.Kind = "pdf";
                        body = ReadPdf(full, conversion, cancellationToken, out method);
                        break;
                    default:
                        conversion.Kind = "obraz";
                        body = ReadImage(full, conversion, cancellationToken, out method);
                        break;
                }
            }
            catch (TesseractException e)
            {
                throw new OcrException("BŁĄD: Tesseract nie przeczytał " + Path.GetFileName(full) + ": " + e.Message, e);
            }

            conversion.Markdown = Compose(conversion, method, body);
            return conversion;
        }

        /// <summary>
        /// Zamienia dokument i zapisuje Markdown w UTF-8 bez BOM (<paramref name="output"/> null = <see cref="MarkdownPathFor"/>);
        /// brakujący folder tworzy, pliku źródłowego nigdy nie nadpisuje. Zwraca pełną ścieżkę zapisanego pliku.
        /// </summary>
        public string ConvertToFile(string path, string output = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            var conversion = Convert(path, cancellationToken);
            return Write(conversion, output ?? MarkdownPathFor(conversion.SourcePath));
        }

        /// <summary>Zapisuje gotowy wynik (UTF-8 bez BOM); odmawia zapisu na plik źródłowy.</summary>
        internal static string Write(DocumentConversion conversion, string output)
        {
            var target = Path.GetFullPath(output);
            if (string.Equals(target, Path.GetFullPath(conversion.SourcePath), StringComparison.OrdinalIgnoreCase))
            {
                throw new OcrException("BŁĄD: plik wynikowy to plik źródłowy " + target + " — nie nadpisuję dokumentu, podaj inną nazwę (.md).");
            }

            var folder = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
            }

            File.WriteAllText(target, conversion.Markdown, new UTF8Encoding(false));
            return target;
        }

        /// <summary>Komunikat „BŁĄD: …”, gdy typu pliku nie obsługujemy; null, gdy obsługujemy.</summary>
        internal static string UnsupportedProblem(string path)
        {
            if (IsSupported(path))
            {
                return null;
            }

            var name = SafeFileName(path);
            var extension = Extension(path).ToLowerInvariant();
            if (extension == ".doc" || extension == ".dot")
            {
                return "BŁĄD: " + name + " to stary format Worda .doc — zapisz go jako .docx (umiejętność office: office_zapisz_jako) albo otwórz w Wordzie i zapisz jako .docx.";
            }

            return "BŁĄD: nie zamienię " + name + " na Markdown — obsługuję tylko " + string.Join(", ", SupportedExtensions) + ".";
        }

        /// <summary>
        /// Dzieli Markdown na części najwyżej po <paramref name="max"/> znaków na granicach pustych linii; blok dłuższy niż
        /// <paramref name="max"/> dzieli na końcach linii, a linię dłuższą — twardo.
        /// </summary>
        internal static IList<string> SplitParts(string text, int max)
        {
            max = Math.Max(100, max);
            var parts = new List<string>();
            var current = new StringBuilder();
            foreach (var block in (text ?? "").TrimEnd('\n').Split(new[] { "\n\n" }, StringSplitOptions.None))
            {
                if (current.Length > 0 && current.Length + 2 + block.Length <= max)
                {
                    current.Append("\n\n").Append(block);
                    continue;
                }

                if (current.Length > 0)
                {
                    parts.Add(current.ToString());
                    current.Clear();
                }

                var rest = block;
                while (rest.Length > max)
                {
                    var cut = rest.LastIndexOf('\n', max - 1);
                    if (cut < max / 2)
                    {
                        cut = char.IsHighSurrogate(rest[max - 1]) ? max - 1 : max;
                        parts.Add(rest.Substring(0, cut));
                        rest = rest.Substring(cut);
                    }
                    else
                    {
                        parts.Add(rest.Substring(0, cut));
                        rest = rest.Substring(cut + 1);
                    }
                }

                current.Append(rest);
            }

            if (current.Length > 0 || parts.Count == 0)
            {
                parts.Add(current.ToString());
            }

            return parts;
        }

        private string ReadPdf(string path, DocumentConversion conversion, CancellationToken cancellationToken, out string method)
        {
            var count = PdfTools.PageCount(path);
            conversion.Pages = count;
            var cleaner = Cleaner();
            var body = new StringBuilder();
            int textPages = 0, emptyPages = 0, withoutText = 0;
            double confidenceSum = 0;
            OcrException ocrFailure = null;
            for (var page = 1; page <= count; page++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var text = Clean(cleaner, PdfTools.GetText(path, page));
                var heading = "## Strona " + page.ToString(CultureInfo.InvariantCulture);
                var ocrUsed = false;
                var ocrTried = false;
                if (text.Length < MinPageText && _options.OcrWhenNoText && ocrFailure == null)
                {
                    try
                    {
                        ocrTried = true;
                        var result = _engine.RecognizePdf(path, new[] { page });
                        var ocrText = Escape(result.Text.Replace("--- strona " + page + " ---\n", "").Trim());
                        AddNotes(conversion, result.Notes);
                        if (ocrText.Length > 0 && ocrText.Length >= text.Length)
                        {
                            text = ocrText;
                            ocrUsed = true;
                            heading += " (OCR, " + Percent(result.MeanConfidence) + "% pewności)";
                            conversion.OcrPages++;
                            confidenceSum += result.MeanConfidence;
                        }
                    }
                    catch (OcrException e)
                    {
                        ocrFailure = e;
                        ocrTried = false;
                    }
                }

                // Każda strona trafia do jednej grupy: OCR, warstwa tekstowa, bez tekstu (OCR wyłączony albo nieudany), pusta.
                if (!ocrUsed)
                {
                    if (text.Length >= MinPageText || (ocrTried && text.Length > 0))
                    {
                        textPages++;
                    }
                    else if (!ocrTried)
                    {
                        withoutText++;
                    }
                    else
                    {
                        emptyPages++;
                    }
                }

                body.Append(heading).Append("\n\n").Append(text.Length == 0 ? "(pusta strona)" : text).Append("\n\n");
            }

            if (ocrFailure != null && textPages == 0 && conversion.OcrPages == 0)
            {
                throw ocrFailure;
            }

            if (ocrFailure != null)
            {
                conversion.Notes.Add("OCR nie zadziałał (" + ocrFailure.Message.Replace("BŁĄD: ", "") + ") — strony bez warstwy tekstowej pominięte: " + withoutText + ".");
            }
            else if (withoutText > 0)
            {
                conversion.Notes.Add(Count(withoutText, "strona", "strony", "stron") + " bez warstwy tekstowej — OCR stron bez tekstu jest wyłączony w ustawieniach.");
            }

            if (conversion.OcrPages > 0)
            {
                conversion.OcrConfidence = confidenceSum / conversion.OcrPages;
            }

            var parts = new List<string>();
            if (textPages > 0)
            {
                parts.Add("warstwa tekstowa " + Count(textPages, "strona", "strony", "stron"));
            }

            if (conversion.OcrPages > 0)
            {
                parts.Add("OCR " + Count(conversion.OcrPages, "strona", "strony", "stron") + " (" + _options.Languages + ", pewność " + Percent(conversion.OcrConfidence.Value) + "%)");
            }

            if (emptyPages > 0)
            {
                parts.Add(Count(emptyPages, "pusta strona", "puste strony", "pustych stron"));
            }

            if (withoutText > 0)
            {
                parts.Add("bez tekstu " + Count(withoutText, "strona", "strony", "stron"));
            }

            method = parts.Count == 0 ? "PDF bez stron" : string.Join(", ", parts);
            return count == 0 ? "(dokument bez stron)" : body.ToString();
        }

        private string ReadImage(string path, DocumentConversion conversion, CancellationToken cancellationToken, out string method)
        {
            conversion.Pages = 1;
            var extension = Extension(path).ToLowerInvariant();
            if (extension == ".tif" || extension == ".tiff")
            {
                var frames = ReadTiffFrames(path, conversion, cancellationToken, out method);
                if (frames != null)
                {
                    return frames;
                }
            }

            var result = _engine.RecognizeFile(path);
            AddResult(conversion, result);
            conversion.OcrPages = 1;
            conversion.OcrConfidence = result.MeanConfidence;
            method = "OCR (" + result.Languages + "), pewność " + Percent(result.MeanConfidence) + "%";
            var text = Escape(result.Text.Trim());
            return "## Tekst (OCR, " + Percent(result.MeanConfidence) + "% pewności)\n\n" + (text.Length == 0 ? "(nie rozpoznano tekstu)" : text);
        }

        /// <summary>Wielostronicowy TIFF: każda strona osobno przez OCR. Null, gdy plik ma jedną stronę (wtedy zwykły odczyt obrazu).</summary>
        private string ReadTiffFrames(string path, DocumentConversion conversion, CancellationToken cancellationToken, out string method)
        {
            method = null;
            PixArray frames;
            try
            {
                frames = PixArray.LoadMultiPageTiffFromFile(path);
            }
            catch (Exception e) when (e is IOException || e is TesseractException || e is ArgumentException || e is InvalidOperationException)
            {
                return null;   // zwykły odczyt obrazu poda właściwy błąd
            }

            using (frames)
            {
                if (frames.Count <= 1)
                {
                    return null;
                }

                var body = new StringBuilder();
                double confidenceSum = 0;
                string languages = _options.Languages;
                for (var i = 0; i < frames.Count; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    using (var pix = frames.GetPix(i))
                    {
                        var result = _engine.Recognize(pix, null, null);
                        languages = result.Languages;
                        AddResult(conversion, result);
                        confidenceSum += result.MeanConfidence;
                        var text = Escape(result.Text.Trim());
                        body.Append("## Strona ").Append(i + 1).Append(" (OCR, ").Append(Percent(result.MeanConfidence)).Append("% pewności)\n\n")
                            .Append(text.Length == 0 ? "(nie rozpoznano tekstu)" : text).Append("\n\n");
                    }
                }

                conversion.Pages = frames.Count;
                conversion.OcrPages = frames.Count;
                conversion.OcrConfidence = confidenceSum / frames.Count;
                conversion.Notes.Add("TIFF ma " + Count(frames.Count, "stronę", "strony", "stron") + " — każda przeczytana przez OCR.");
                method = "OCR " + Count(frames.Count, "strona", "strony", "stron") + " (" + languages + "), pewność " + Percent(conversion.OcrConfidence.Value) + "%";
                return body.ToString();
            }
        }

        private static void AddResult(DocumentConversion conversion, OcrResult result)
        {
            if (result.RotationApplied != 0)
            {
                AddNotes(conversion, new[] { "Obraz obrócony o " + result.RotationApplied + "° przed OCR" + (result.RotationDetected ? " (orientacja wykryta)." : ".") });
            }

            AddNotes(conversion, result.Notes);
        }

        private static void AddNotes(DocumentConversion conversion, IEnumerable<string> notes)
        {
            foreach (var note in notes.Where(n => !string.IsNullOrWhiteSpace(n) && !conversion.Notes.Contains(n)))
            {
                conversion.Notes.Add(note);
            }
        }

        /// <summary>Silnik tylko do obróbki tekstu (łączenie dzielonych wyrazów, puste linie) — bez reguł ignorowania linii z OCR.</summary>
        private OcrEngine Cleaner()
        {
            var options = _options.Clone();
            options.IgnorePatterns = new List<string>();
            return new OcrEngine(options);
        }

        /// <summary>Tekst strony: bez znaków sterujących, bez spacji na końcach linii, najwyżej jedna pusta linia z rzędu.</summary>
        private static string Clean(OcrEngine cleaner, string text)
        {
            var visible = new StringBuilder(text.Length);
            foreach (var c in text.Replace("\r\n", "\n").Replace('\r', '\n'))
            {
                if (c == '\n' || c == '\t' || !char.IsControl(c))
                {
                    visible.Append(c);
                }
            }

            return Escape(cleaner.PostProcess(visible.ToString(), new OcrResult()).Trim());
        }

        /// <summary>Linia zaczynająca się od „#” w zwykłym tekście nie może stać się nagłówkiem Markdown.</summary>
        private static string Escape(string text)
        {
            if (text.IndexOf('#') < 0)
            {
                return text;
            }

            var lines = text.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                if (lines[i].TrimStart().StartsWith("#", StringComparison.Ordinal))
                {
                    var indent = lines[i].Length - lines[i].TrimStart().Length;
                    lines[i] = lines[i].Substring(0, indent) + "\\" + lines[i].Substring(indent);
                }
            }

            return string.Join("\n", lines);
        }

        private static string Compose(DocumentConversion conversion, string method, string body)
        {
            var text = new StringBuilder();
            text.Append("---\n");
            text.Append("zrodlo: ").Append(Yaml(conversion.SourcePath)).Append('\n');
            text.Append("typ: ").Append(conversion.Kind).Append('\n');
            text.Append("utworzono: ").Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)).Append('\n');
            text.Append("metoda: ").Append(Yaml(method)).Append('\n');
            text.Append("program: Amadeusz (bez AI)\n");
            if (conversion.Notes.Count > 0)
            {
                text.Append("uwagi:\n");
                foreach (var note in conversion.Notes)
                {
                    text.Append("  - ").Append(Yaml(note)).Append('\n');
                }
            }

            text.Append("---\n\n");
            text.Append("# ").Append(Path.GetFileName(conversion.SourcePath)).Append("\n\n");
            text.Append(body.Trim('\n', ' '));
            return text.ToString().TrimEnd() + "\n";
        }

        /// <summary>Wartość YAML w jednej linii: zwykła, a w cudzysłowie pojedynczym, gdy zwykła zmieniłaby znaczenie.</summary>
        private static string Yaml(string value)
        {
            value = (value ?? "").Replace("\r", " ").Replace("\n", " ");
            var plain = value.Length > 0
                && "-?:,[]{}#&*!|>'\"%@` ".IndexOf(value[0]) < 0
                && !value.EndsWith(" ", StringComparison.Ordinal) && !value.EndsWith(":", StringComparison.Ordinal)
                && value.IndexOf(": ", StringComparison.Ordinal) < 0 && value.IndexOf(" #", StringComparison.Ordinal) < 0
                && value.IndexOf('\t') < 0;
            return plain ? value : "'" + value.Replace("'", "''") + "'";
        }

        /// <summary>Procent 0–100 bez miejsc po przecinku.</summary>
        internal static string Percent(double value) => Math.Round(value * 100).ToString("0", CultureInfo.InvariantCulture);

        /// <summary>Liczba z polską odmianą rzeczownika i spacją co trzy cyfry: „1 strona”, „3 strony”, „23 456 znaków”.</summary>
        internal static string Count(int number, string one, string few, string many)
            => number.ToString("#,0", GroupedNumbers) + " " + Plural(number, one, few, many);

        /// <summary>Polska odmiana: 1 — <paramref name="one"/>, 2–4 (bez 12–14) — <paramref name="few"/>, reszta — <paramref name="many"/>.</summary>
        internal static string Plural(int number, string one, string few, string many)
        {
            if (number == 1)
            {
                return one;
            }

            var last = number % 10;
            var lastTwo = number % 100;
            return last >= 2 && last <= 4 && (lastTwo < 12 || lastTwo > 14) ? few : many;
        }

        private static string Extension(string path)
        {
            try
            {
                return Path.GetExtension(path ?? "") ?? "";
            }
            catch (ArgumentException)
            {
                return "";
            }
        }

        private static string SafeFileName(string path)
        {
            try
            {
                return Path.GetFileName(path ?? "");
            }
            catch (ArgumentException)
            {
                return path ?? "";
            }
        }

        /// <summary>
        /// Odczyt .docx bez Worda i bez dodatkowych paczek: pakiet ZIP (OpenXML) i XML części <c>document</c>, <c>styles</c>,
        /// <c>numbering</c>, <c>footnotes</c>. Nagłówki stron i stopki są pomijane.
        /// </summary>
        private sealed class DocxReader
        {
            private static readonly XNamespace Mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";
            private static readonly XNamespace MathMl = "http://schemas.openxmlformats.org/officeDocument/2006/math";
            private const int NotCounted = int.MinValue;
            private static readonly XNamespace Relationships = "http://schemas.openxmlformats.org/package/2006/relationships";
            private static readonly Regex HeadingName = new Regex(@"^heading\s*([1-9])$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            private static readonly Regex HeadingId = new Regex(@"^(heading|nag(w|ł)ek)([1-9])$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

            /// <summary>Elementy bez treści do odczytu: usunięte zmiany, kody pól, właściwości, znaczniki.</summary>
            private static readonly HashSet<string> Skipped = new HashSet<string>(StringComparer.Ordinal)
            {
                "del", "moveFrom", "delText", "delInstrText", "instrText", "pPr", "rPr", "sym", "fldChar", "footnoteRef", "endnoteRef",
                "endnoteReference", "annotationRef", "commentReference", "commentRangeStart", "commentRangeEnd", "lastRenderedPageBreak",
                "bookmarkStart", "bookmarkEnd", "proofErr", "permStart", "permEnd", "sdtPr", "sdtEndPr", "tcPr", "tblPr", "trPr",
                "tblGrid", "sectPr", "pPrChange", "rPrChange", "separator", "continuationSeparator",
            };

            private readonly DocumentConversion _conversion;
            private readonly Dictionary<string, Style> _styles = new Dictionary<string, Style>(StringComparer.Ordinal);
            private readonly Dictionary<string, string> _numToAbstract = new Dictionary<string, string>(StringComparer.Ordinal);
            private readonly Dictionary<string, Dictionary<int, Level>> _abstractLevels = new Dictionary<string, Dictionary<int, Level>>(StringComparer.Ordinal);
            private readonly Dictionary<string, int[]> _counters = new Dictionary<string, int[]>(StringComparer.Ordinal);
            private XNamespace _w;
            private int _images;

            public DocxReader(DocumentConversion conversion) => _conversion = conversion;

            private sealed class Style
            {
                public string Name;
                public string BasedOn;
                public int? OutlineLevel;
                public string NumId;
                public int? Ilvl;
            }

            private sealed class Level
            {
                public string Format;
                public int Start = 1;
            }

            /// <summary>Blok treści; kolejne pozycje listy idą bez pustej linii między sobą.</summary>
            private sealed class Block
            {
                public string Text;
                public bool ListItem;
            }

            public string Read(string path, CancellationToken cancellationToken)
            {
                var name = Path.GetFileName(path);
                try
                {
                    using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        var head = new byte[4];
                        var read = stream.Read(head, 0, 4);
                        if (read == 4 && head[0] == 0xD0 && head[1] == 0xCF && head[2] == 0x11 && head[3] == 0xE0)
                        {
                            throw new OcrException("BŁĄD: " + name + " jest zaszyfrowany hasłem albo to stary format .doc z rozszerzeniem .docx — otwórz go w Wordzie i zapisz jako .docx bez hasła.");
                        }

                        if (read < 2 || head[0] != (byte)'P' || head[1] != (byte)'K')
                        {
                            throw new OcrException("BŁĄD: " + name + " nie jest poprawnym plikiem .docx (to nie pakiet ZIP — plik uszkodzony?).");
                        }

                        stream.Position = 0;
                        using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
                        {
                            return Read(zip, name, cancellationToken);
                        }
                    }
                }
                catch (Exception e) when (e is InvalidDataException || e is XmlException)
                {
                    throw new OcrException("BŁĄD: nie udało się odczytać " + name + " (" + e.Message + ") — plik uszkodzony?", e);
                }
            }

            private string Read(ZipArchive zip, string name, CancellationToken cancellationToken)
            {
                var documentPart = Target(zip, "_rels/.rels", "/officeDocument", "") ?? "word/document.xml";
                var document = Load(zip, documentPart);
                var body = document?.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "body");
                if (body == null)
                {
                    throw new OcrException("BŁĄD: " + name + " nie ma treści dokumentu Word (" + documentPart + ") — plik uszkodzony albo to nie dokument Word.");
                }

                _w = body.Name.Namespace;
                var folder = documentPart.Contains("/") ? documentPart.Substring(0, documentPart.LastIndexOf('/') + 1) : "";
                var rels = folder + "_rels/" + documentPart.Substring(folder.Length) + ".rels";
                ReadStyles(Load(zip, Target(zip, rels, "/styles", folder) ?? folder + "styles.xml"));
                ReadNumbering(Load(zip, Target(zip, rels, "/numbering", folder) ?? folder + "numbering.xml"));

                var blocks = new List<Block>();
                RenderBlocks(body, blocks, cancellationToken);
                var text = new StringBuilder();
                for (var i = 0; i < blocks.Count; i++)
                {
                    if (i > 0)
                    {
                        text.Append(blocks[i].ListItem && blocks[i - 1].ListItem ? "\n" : "\n\n");
                    }

                    text.Append(blocks[i].Text);
                }

                var notes = Footnotes(Load(zip, Target(zip, rels, "/footnotes", folder) ?? folder + "footnotes.xml"));
                if (notes.Count > 0)
                {
                    text.Append(text.Length > 0 ? "\n\n" : "").Append("## Przypisy\n\n").Append(string.Join("\n", notes));
                }

                if (_images > 0)
                {
                    _conversion.Notes.Add(Count(_images, "obraz w dokumencie pominięty", "obrazy w dokumencie pominięte", "obrazów w dokumencie pominiętych")
                        + " (tekstu z obrazów nie czytam)");
                }

                return text.Length == 0 ? "(dokument bez tekstu)" : text.ToString();
            }

            /// <summary>Część pakietu wskazana relacją danego typu (np. <c>/styles</c>); null, gdy brak relacji.</summary>
            private static string Target(ZipArchive zip, string relsPart, string typeSuffix, string folder)
            {
                var rels = Load(zip, relsPart);
                var relation = rels?.Root?.Elements(Relationships + "Relationship")
                    .FirstOrDefault(r => ((string)r.Attribute("Type") ?? "").EndsWith(typeSuffix, StringComparison.OrdinalIgnoreCase)
                                         && !string.Equals((string)r.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase));
                var target = (string)relation?.Attribute("Target");
                if (string.IsNullOrWhiteSpace(target))
                {
                    return null;
                }

                var segments = new List<string>();
                foreach (var segment in (target.StartsWith("/", StringComparison.Ordinal) ? target.TrimStart('/') : folder + target).Split('/'))
                {
                    if (segment == "..")
                    {
                        if (segments.Count > 0)
                        {
                            segments.RemoveAt(segments.Count - 1);
                        }
                    }
                    else if (segment.Length > 0 && segment != ".")
                    {
                        segments.Add(segment);
                    }
                }

                return string.Join("/", segments);
            }

            private static XDocument Load(ZipArchive zip, string part)
            {
                var entry = part == null ? null : zip.GetEntry(part);
                if (entry == null)
                {
                    return null;
                }

                using (var stream = entry.Open())
                using (var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
                {
                    // Bez PreserveWhitespace XDocument gubi <w:t xml:space="preserve"> </w:t> (sama spacja między wyrazami).
                    return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
                }
            }

            private string Val(XElement element) => (string)element?.Attribute(_w + "val");

            private static int? Int(string text) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : (int?)null;

            private void ReadStyles(XDocument styles)
            {
                var root = styles?.Root;
                if (root == null)
                {
                    return;
                }

                var w = root.Name.Namespace;
                foreach (var element in root.Elements(w + "style"))
                {
                    var id = (string)element.Attribute(w + "styleId");
                    if (string.IsNullOrEmpty(id) || _styles.ContainsKey(id))
                    {
                        continue;
                    }

                    var pPr = element.Element(w + "pPr");
                    var numPr = pPr?.Element(w + "numPr");
                    _styles[id] = new Style
                    {
                        Name = (string)element.Element(w + "name")?.Attribute(w + "val"),
                        BasedOn = (string)element.Element(w + "basedOn")?.Attribute(w + "val"),
                        OutlineLevel = Int((string)pPr?.Element(w + "outlineLvl")?.Attribute(w + "val")),
                        NumId = (string)numPr?.Element(w + "numId")?.Attribute(w + "val"),
                        Ilvl = Int((string)numPr?.Element(w + "ilvl")?.Attribute(w + "val")),
                    };
                }
            }

            private void ReadNumbering(XDocument numbering)
            {
                var root = numbering?.Root;
                if (root == null)
                {
                    return;
                }

                var w = root.Name.Namespace;
                foreach (var abstractNum in root.Elements(w + "abstractNum"))
                {
                    var id = (string)abstractNum.Attribute(w + "abstractNumId");
                    if (id == null)
                    {
                        continue;
                    }

                    var levels = new Dictionary<int, Level>();
                    foreach (var lvl in abstractNum.Elements(w + "lvl"))
                    {
                        var ilvl = Int((string)lvl.Attribute(w + "ilvl"));
                        if (ilvl.HasValue)
                        {
                            levels[ilvl.Value] = new Level
                            {
                                Format = (string)lvl.Element(w + "numFmt")?.Attribute(w + "val") ?? "decimal",
                                Start = Int((string)lvl.Element(w + "start")?.Attribute(w + "val")) ?? 1,
                            };
                        }
                    }

                    _abstractLevels[id] = levels;
                }

                foreach (var num in root.Elements(w + "num"))
                {
                    var id = (string)num.Attribute(w + "numId");
                    var abstractId = (string)num.Element(w + "abstractNumId")?.Attribute(w + "val");
                    if (id != null && abstractId != null)
                    {
                        _numToAbstract[id] = abstractId;
                    }
                }
            }

            /// <summary>Style od stylu akapitu w górę po <c>basedOn</c> (najwyżej 10, zabezpieczenie przed pętlą).</summary>
            private IEnumerable<Style> StyleChain(string id)
            {
                for (var depth = 0; depth < 10 && id != null && _styles.TryGetValue(id, out var style); depth++)
                {
                    yield return style;
                    id = style.BasedOn;
                }
            }

            /// <summary>
            /// Poziom nagłówka: -1 = zwykły akapit, 0 = tytuł (styl „Title”), 1–9 = „heading N” albo poziom konspektu.
            /// Polski Word nadaje stylom identyfikatory „Nagwek1”, „Tytu”, ale nazwy zostają angielskie („heading 1”, „Title”),
            /// więc rozpoznajemy po nazwie, potem po <c>w:outlineLvl</c> (akapitu, a potem stylu i jego przodków).
            /// </summary>
            private int HeadingLevel(XElement paragraph)
            {
                var pPr = paragraph.Element(_w + "pPr");
                var styleId = Val(pPr?.Element(_w + "pStyle"));
                foreach (var style in StyleChain(styleId))
                {
                    var name = (style.Name ?? "").Trim();
                    if (name.Equals("Title", StringComparison.OrdinalIgnoreCase))
                    {
                        return 0;
                    }

                    var match = HeadingName.Match(name);
                    if (match.Success)
                    {
                        return int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
                    }
                }

                var outline = Int(Val(pPr?.Element(_w + "outlineLvl"))) ?? StyleChain(styleId).Select(s => s.OutlineLevel).FirstOrDefault(l => l.HasValue);
                if (outline.HasValue)
                {
                    return outline.Value >= 0 && outline.Value <= 8 ? outline.Value + 1 : -1;   // 9 = tekst podstawowy
                }

                if (styleId != null && !_styles.ContainsKey(styleId))
                {
                    var match = HeadingId.Match(styleId);   // brak styles.xml: zgadujemy po identyfikatorze
                    if (match.Success)
                    {
                        return int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture);
                    }
                }

                return -1;
            }

            /// <summary>Znacznik listy z wcięciem (2 spacje na poziom) albo null, gdy akapit nie jest pozycją listy.</summary>
            private string ListMarker(XElement paragraph, out int indent)
            {
                indent = 0;
                var pPr = paragraph.Element(_w + "pPr");
                var numPr = pPr?.Element(_w + "numPr");
                var styleId = Val(pPr?.Element(_w + "pStyle"));
                var numId = Val(numPr?.Element(_w + "numId")) ?? StyleChain(styleId).Select(s => s.NumId).FirstOrDefault(n => n != null);
                if (numId == null || numId == "0")
                {
                    return null;
                }

                var ilvl = Int(Val(numPr?.Element(_w + "ilvl"))) ?? StyleChain(styleId).Select(s => s.Ilvl).FirstOrDefault(l => l.HasValue) ?? 0;
                ilvl = System.Math.Max(0, System.Math.Min(8, ilvl));
                Level level = null;
                if (_numToAbstract.TryGetValue(numId, out var abstractId) && _abstractLevels.TryGetValue(abstractId, out var levels))
                {
                    levels.TryGetValue(ilvl, out level);
                }

                var format = level?.Format ?? "bullet";
                if (format == "none")
                {
                    return null;
                }

                indent = 2 * ilvl;
                if (format == "bullet")
                {
                    return "- ";
                }

                // Numeracja liczona jak w Wordzie dla jednej listy (numId): wyższy poziom zeruje niższe.
                if (!_counters.TryGetValue(numId, out var counters))
                {
                    counters = Enumerable.Repeat(NotCounted, 9).ToArray();
                    _counters[numId] = counters;
                }

                counters[ilvl] = counters[ilvl] == NotCounted ? level.Start : counters[ilvl] + 1;
                for (var deeper = ilvl + 1; deeper < counters.Length; deeper++)
                {
                    counters[deeper] = NotCounted;
                }

                return counters[ilvl].ToString(CultureInfo.InvariantCulture) + ". ";
            }

            private void RenderBlocks(XElement container, List<Block> blocks, CancellationToken cancellationToken)
            {
                foreach (var child in container.Elements())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (child.Name == _w + "p")
                    {
                        RenderParagraph(child, blocks);
                    }
                    else if (child.Name == _w + "tbl")
                    {
                        var table = RenderTable(child);
                        if (table != null)
                        {
                            blocks.Add(new Block { Text = table });
                        }
                    }
                    else if (child.Name == _w + "sdt")
                    {
                        var content = child.Element(_w + "sdtContent");
                        if (content != null)
                        {
                            RenderBlocks(content, blocks, cancellationToken);
                        }
                    }
                    else if (child.Name == _w + "customXml")
                    {
                        RenderBlocks(child, blocks, cancellationToken);
                    }
                    else if (child.Name == Mc + "AlternateContent")
                    {
                        var choice = child.Element(Mc + "Choice") ?? child.Element(Mc + "Fallback");
                        if (choice != null)
                        {
                            RenderBlocks(choice, blocks, cancellationToken);
                        }
                    }
                }
            }

            /// <summary>
            /// Akapit. Nagłówki: tytuł pliku to jedyny „#”, więc styl „Title” daje „##”, a „heading N” — N+1 znaków „#”
            /// (najwyżej 6): „heading 1” jest na poziomie tytułu dokumentu, który zwykle stoi tylko na początku.
            /// </summary>
            private void RenderParagraph(XElement paragraph, List<Block> blocks)
            {
                var text = Tidy(ParagraphText(paragraph));
                if (text.Length == 0)
                {
                    return;
                }

                var level = HeadingLevel(paragraph);
                if (level >= 0)
                {
                    var hashes = level == 0 ? 2 : System.Math.Min(6, level + 1);
                    blocks.Add(new Block { Text = new string('#', hashes) + " " + Regex.Replace(text, @"\s+", " ") });
                    return;
                }

                var marker = ListMarker(paragraph, out var indent);
                if (marker == null)
                {
                    blocks.Add(new Block { Text = Escape(text) });
                    return;
                }

                var lines = text.Split('\n');
                var item = new StringBuilder(new string(' ', indent)).Append(marker).Append(lines[0]);
                for (var i = 1; i < lines.Length; i++)
                {
                    item.Append('\n').Append(' ', indent + marker.Length).Append(lines[i]);
                }

                blocks.Add(new Block { Text = item.ToString(), ListItem = true });
            }

            private string ParagraphText(XElement paragraph)
            {
                var text = new StringBuilder();
                AppendInline(paragraph, text);
                return text.ToString();
            }

            /// <summary>Tekst przebiegów w kolejności dokumentu; pomija usunięte zmiany, kody pól i treść obrazów.</summary>
            private void AppendInline(XElement element, StringBuilder text)
            {
                foreach (var child in element.Elements())
                {
                    if (child.Name == Mc + "AlternateContent")
                    {
                        var choice = child.Element(Mc + "Choice") ?? child.Element(Mc + "Fallback");
                        if (choice != null)
                        {
                            AppendInline(choice, text);
                        }

                        continue;
                    }

                    if (child.Name.Namespace == MathMl)
                    {
                        // Równanie Worda: sam tekst (m:t) w kolejności zapisu.
                        text.Append(string.Concat(child.DescendantsAndSelf(MathMl + "t").Select(t => t.Value)));
                        continue;
                    }

                    if (child.Name.Namespace != _w)
                    {
                        AppendInline(child, text);
                        continue;
                    }

                    var name = child.Name.LocalName;
                    if (Skipped.Contains(name))
                    {
                        continue;
                    }

                    switch (name)
                    {
                        case "t":
                            text.Append(child.Value);
                            break;
                        case "tab":
                        case "ptab":
                            text.Append('\t');
                            break;
                        case "br":
                        case "cr":
                            text.Append('\n');
                            break;
                        case "noBreakHyphen":
                            text.Append('-');
                            break;
                        case "softHyphen":
                            break;
                        case "drawing":
                        case "pict":
                        case "object":
                            _images++;
                            text.Append("[obraz]");
                            break;
                        case "footnoteReference":
                            text.Append("[^").Append((string)child.Attribute(_w + "id")).Append(']');
                            break;
                        case "tbl":
                            text.Append(FlatTable(child));
                            break;
                        default:
                            AppendInline(child, text);   // r, hyperlink, ins, moveTo, fldSimple, smartTag, sdt, sdtContent…
                            break;
                    }
                }
            }

            /// <summary>Tabela Markdown: pierwszy wiersz to nagłówek, scalone komórki (gridSpan) dopełnione pustymi.</summary>
            private string RenderTable(XElement table)
            {
                var rows = new List<List<string>>();
                foreach (var row in Children(table, "tr"))
                {
                    var cells = new List<string>();
                    var before = Int(Val(row.Element(_w + "trPr")?.Element(_w + "gridBefore"))) ?? 0;
                    for (var i = 0; i < before; i++)
                    {
                        cells.Add("");
                    }

                    foreach (var cell in Children(row, "tc"))
                    {
                        cells.Add(Cell(CellText(cell)));
                        var span = Int(Val(cell.Element(_w + "tcPr")?.Element(_w + "gridSpan"))) ?? 1;
                        for (var i = 1; i < span; i++)
                        {
                            cells.Add("");
                        }
                    }

                    if (cells.Count > 0)
                    {
                        rows.Add(cells);
                    }
                }

                if (rows.Count == 0)
                {
                    return null;
                }

                var columns = rows.Max(r => r.Count);
                var text = new StringBuilder();
                for (var r = 0; r < rows.Count; r++)
                {
                    while (rows[r].Count < columns)
                    {
                        rows[r].Add("");
                    }

                    text.Append("| ").Append(string.Join(" | ", rows[r])).Append(" |\n");
                    if (r == 0)
                    {
                        text.Append('|').Append(string.Concat(Enumerable.Repeat(" --- |", columns))).Append('\n');
                    }
                }

                return text.ToString().TrimEnd('\n');
            }

            /// <summary>Wiersze albo komórki, także zawinięte w kontrolki zawartości (<c>w:sdt</c>) i <c>w:customXml</c>.</summary>
            private IEnumerable<XElement> Children(XElement parent, string localName)
            {
                foreach (var child in parent.Elements())
                {
                    if (child.Name == _w + localName)
                    {
                        yield return child;
                    }
                    else if (child.Name == _w + "sdt" || child.Name == _w + "sdtContent" || child.Name == _w + "customXml")
                    {
                        foreach (var inner in Children(child, localName))
                        {
                            yield return inner;
                        }
                    }
                }
            }

            /// <summary>Akapity komórki połączone „&lt;br&gt;”; tabela w komórce spłaszczona do tekstu.</summary>
            private string CellText(XElement cell)
            {
                var parts = new List<string>();
                foreach (var block in BlockElements(cell))
                {
                    var text = block.Name == _w + "tbl" ? FlatTable(block) : Tidy(ParagraphText(block));
                    if (text.Length > 0)
                    {
                        parts.Add(text);
                    }
                }

                return string.Join("<br>", parts);
            }

            private IEnumerable<XElement> BlockElements(XElement container)
            {
                foreach (var child in container.Elements())
                {
                    if (child.Name == _w + "p" || child.Name == _w + "tbl")
                    {
                        yield return child;
                    }
                    else if (child.Name == _w + "sdt" || child.Name == _w + "sdtContent" || child.Name == _w + "customXml")
                    {
                        foreach (var inner in BlockElements(child))
                        {
                            yield return inner;
                        }
                    }
                }
            }

            /// <summary>Tabela zagnieżdżona jako tekst: komórki rozdzielone „; ”, wiersze — nową linią.</summary>
            private string FlatTable(XElement table)
            {
                var rows = Children(table, "tr")
                    .Select(row => string.Join("; ", Children(row, "tc").Select(CellText).Where(t => t.Length > 0)))
                    .Where(r => r.Length > 0);
                return string.Join("\n", rows);
            }

            private static string Cell(string text)
                => text.Replace("\\", "\\\\").Replace("|", "\\|").Replace("\t", " ").Replace("\r", "").Replace("\n", "<br>").Trim();

            private static string Tidy(string text)
            {
                var lines = text.Replace("\r", "").Split('\n').Select(l => l.TrimEnd());
                return string.Join("\n", lines).Trim();
            }

            private List<string> Footnotes(XDocument footnotes)
            {
                var result = new List<string>();
                var root = footnotes?.Root;
                if (root == null)
                {
                    return result;
                }

                foreach (var note in root.Elements(_w + "footnote"))
                {
                    var id = Int((string)note.Attribute(_w + "id"));
                    var type = (string)note.Attribute(_w + "type");
                    if (!id.HasValue || id.Value < 1 || (type != null && type != "normal"))
                    {
                        continue;
                    }

                    var text = string.Join(" ", BlockElements(note)
                        .Select(b => b.Name == _w + "tbl" ? FlatTable(b) : Tidy(ParagraphText(b)))
                        .Where(t => t.Length > 0));
                    text = Regex.Replace(text, @"\s+", " ").Trim();
                    if (text.Length > 0)
                    {
                        result.Add("[^" + id.Value.ToString(CultureInfo.InvariantCulture) + "]: " + text);
                    }
                }

                return result;
            }
        }
    }
}
