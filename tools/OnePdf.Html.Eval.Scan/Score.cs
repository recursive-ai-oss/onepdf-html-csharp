using System.Diagnostics;
using System.Text.RegularExpressions;
using OnePdf.Html.Ocr;
using OnePdf.Text;

namespace OnePdf.Html.Eval.Scan;

internal static partial class Score
{
    internal static int Run(Dictionary<string, string> opt)
    {
        string eval = opt.TryGetValue("--eval", out string? e) ? e : throw new ArgumentException("--eval is required");
        string dir = Path.Combine(eval, "scan");
        OcrMode mode = opt.TryGetValue("--ocr", out string? m) ? Enum.Parse<OcrMode>(m, true) : OcrMode.Auto;
        string modes = opt.TryGetValue("--mode", out string? mo) ? mo : "both";
        opt.TryGetValue("--only", out string? only);
        int parallel = opt.TryGetValue("--parallel", out string? par) ? int.Parse(par, CultureInfo.InvariantCulture) : 1;

        var set = new List<SetEntry>();
        foreach (string line in File.ReadLines(Path.Combine(dir, "scan.csv")).Skip(1))
        {
            string[] f = line.Split(',');
            if (f.Length >= 6 && (only is null || f[0] == only || f[2] == only || f[1] == only))
            {
                set.Add(new SetEntry(f[0], f[1], f[2], f[3], f[4], f[5]));
            }
        }

        string[] langs = opt.TryGetValue("--ocr-lang", out string? l) ? l.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [];
        using var source = new OcrTextSource(new OcrTextSourceOptions { Mode = mode, Languages = langs });
        var rows = new List<Row>();
        foreach (PdfHtmlMode runMode in new[] { PdfHtmlMode.Semantic, PdfHtmlMode.FixedLayout })
        {
            if (modes != "both" && !string.Equals(modes, runMode == PdfHtmlMode.Semantic ? "semantic" : "fixed", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (SetEntry s in set)
            {
                byte[] pdf = File.ReadAllBytes(Path.Combine(dir, s.File));
                string truth = File.ReadAllText(Path.Combine(dir, s.Truth));
                var options = new PdfHtmlOptions { Mode = runMode, TextSource = mode == OcrMode.Never ? null : source, MaxDegreeOfParallelism = parallel };
                var sw = Stopwatch.StartNew();
                using var ms = new MemoryStream();
                PdfHtmlResult result = PdfHtml.Convert(new MemoryStream(pdf), ms, options);
                sw.Stop();
                string html = Encoding.UTF8.GetString(ms.ToArray());
                string text = TextOf(html);
                TextMetrics.Score sc = TextMetrics.ScorePage(truth, text);
                int ocr = result.Diagnostics.Count(d => d.Code == "ocr-page");
                rows.Add(new Row(runMode == PdfHtmlMode.Semantic ? "semantic" : "fixed", s, sc, ocr, sw.ElapsedMilliseconds, html.Length));
                Console.WriteLine($"{runMode,-12} {s.Script,-9} {s.Kind,-18} {s.File,-44} content {sc.ContentRate,6:P1} order {sc.OrderRate,6:P1} ocr {ocr} {sw.ElapsedMilliseconds,6} ms");
            }
        }

        if (opt.TryGetValue("--p2h", out string? p2h))
        {
            // The same files through pdf2htmlEX, run as a black box. It has no recognizer, so a scan comes out as a picture.
            foreach (SetEntry s in set)
            {
                string dest = Path.Combine(Path.GetTempPath(), "scan-p2h-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dest);
                try
                {
                    var sw = Stopwatch.StartNew();
                    var psi = new ProcessStartInfo(p2h) { RedirectStandardError = true, RedirectStandardOutput = true };
                    psi.ArgumentList.Add("--dest-dir");
                    psi.ArgumentList.Add(dest);
                    psi.ArgumentList.Add(Path.GetFullPath(Path.Combine(dir, s.File)));
                    using Process proc = Process.Start(psi)!;
                    proc.StandardOutput.ReadToEnd();
                    proc.StandardError.ReadToEnd();
                    proc.WaitForExit();
                    sw.Stop();
                    string html = File.ReadAllText(Directory.GetFiles(dest, "*.html").First());
                    TextMetrics.Score sc = TextMetrics.ScorePage(File.ReadAllText(Path.Combine(dir, s.Truth)), TextOf(html));
                    rows.Add(new Row("pdf2htmlEX", s, sc, 0, sw.ElapsedMilliseconds, html.Length));
                    Console.WriteLine($"pdf2htmlEX   {s.Script,-9} {s.Kind,-18} {s.File,-44} content {sc.ContentRate,6:P1} order {sc.OrderRate,6:P1}");
                }
                finally
                {
                    Directory.Delete(dest, true);
                }
            }
        }

        var md = new StringBuilder();
        md.AppendLine($"Text error of converted pages against the truth text, OCR mode `{mode}`, default converter options.");
        md.AppendLine();
        foreach (string runMode in new[] { "semantic", "fixed", "pdf2htmlEX" })
        {
            List<Row> r = rows.Where(x => x.Mode == runMode).ToList();
            if (r.Count == 0)
            {
                continue;
            }

            md.AppendLine($"### {runMode}");
            md.AppendLine();
            md.AppendLine("| group | files | content error | order error | pages recognised | ms per file |");
            md.AppendLine("|---|---|---|---|---|---|");
            foreach (var g in r.GroupBy(x => x.Entry.Kind.StartsWith("broken", StringComparison.Ordinal) ? "broken layer" : "image only: " + x.Entry.Script).OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                Line(md, g.Key, g.ToList());
            }

            Line(md, "all", r);
            md.AppendLine();
        }

        string outPath = opt.TryGetValue("--out", out string? o) ? o : Path.Combine(dir, "scan-results.md");
        File.WriteAllText(outPath, md.ToString());
        Console.WriteLine(md.ToString());
        return 0;
    }

    private static void Line(StringBuilder md, string name, List<Row> rows)
    {
        TextMetrics.Score total = default;
        foreach (Row r in rows)
        {
            total += r.Score;
        }

        md.AppendLine(CultureInfo.InvariantCulture, $"| {name} | {rows.Count} | {total.ContentRate:P1} | {total.OrderRate:P1} | {rows.Sum(x => x.Ocr)} | {rows.Average(x => x.Ms):0} |");
    }

    private sealed record Row(string Mode, SetEntry Entry, TextMetrics.Score Score, int Ocr, long Ms, int Bytes);

    /// <summary>The text a reader would copy from the page: markup removed, block ends as line ends.</summary>
    internal static string TextOf(string html)
    {
        string s = StyleRx().Replace(html, " ");
        s = BlockEndRx().Replace(s, "\n");
        s = TagRx().Replace(s, string.Empty);
        s = System.Net.WebUtility.HtmlDecode(s);
        return s;
    }

    [GeneratedRegex(@"<(style|script|svg|head)\b.*?</\1>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex StyleRx();

    [GeneratedRegex(@"</(p|h[1-6]|li|td|th|tr|div|section|figure|figcaption|table|ul|ol)>|<br\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex BlockEndRx();

    [GeneratedRegex(@"<[^>]*>")]
    private static partial Regex TagRx();
}

internal static class Detect
{
    internal static int Run(Dictionary<string, string> opt)
    {
        string files = opt.TryGetValue("--files", out string? f) ? f : throw new ArgumentException("--files is required");
        int pages = opt.TryGetValue("--pages", out string? p) ? int.Parse(p, CultureInfo.InvariantCulture) : 3;
        IEnumerable<string> pdfs = Directory.Exists(files) ? Directory.EnumerateFiles(files, "*.pdf", SearchOption.AllDirectories).Order(StringComparer.Ordinal) : [files];
        var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        int total = 0;
        int failed = 0;
        foreach (string pdf in pdfs)
        {
            var recorder = new Recorder();
            PdfHtmlConverter conv;
            try
            {
                conv = PdfHtmlConverter.Open(pdf, new PdfHtmlOptions { TextSource = recorder });
            }
            catch (Exception ex) when (ex is PdfFormatException or PdfPasswordException or PdfEncryptionException or PdfLimitException or IOException)
            {
                failed++;
                continue;
            }

            using (conv)
            {
                for (int i = 0; i < Math.Min(pages, conv.PageCount); i++)
                {
                    try
                    {
                        conv.Analyze(i);
                    }
                    catch (Exception ex) when (ex is PdfFormatException or PdfLimitException)
                    {
                        failed++;
                        continue;
                    }
                }
            }

            foreach ((int page, PdfHtmlTextLayerAssessment a) in recorder.Results.OrderBy(x => x.Page))
            {
                total++;
                counts[a.Code] = counts.GetValueOrDefault(a.Code) + 1;
                if (a.NeedsRecognition)
                {
                    Console.WriteLine($"{Path.GetFileName(pdf)} p{page + 1}: {a.Verdict} ({a.Code})");
                }
            }
        }

        Console.WriteLine($"{total} pages; {failed} not analysed");
        foreach ((string code, int n) in counts)
        {
            Console.WriteLine($"  {code}: {n}");
        }

        return 0;
    }

    private sealed class Recorder : IPdfHtmlTextSource
    {
        private readonly object _lock = new();

        internal List<(int Page, PdfHtmlTextLayerAssessment Assessment)> Results { get; } = [];

        public PdfHtmlPageText GetPageText(PdfHtmlTextRequest request, CancellationToken cancellationToken)
        {
            PdfHtmlTextLayerAssessment a = PdfHtmlTextSources.Assess(request, cancellationToken);
            if (a.NeedsRecognition && Environment.GetEnvironmentVariable("SCAN_DUMP") == "1")
            {
                string t = request.TextLayer.Text.Replace('\n', ' ');
                Console.WriteLine($"   p{request.PageIndex + 1} text: {(t.Length > 200 ? t[..200] : t)}");
            }

            lock (_lock)
            {
                Results.Add((request.PageIndex, a));
            }

            return PdfHtmlTextSources.TextLayer.GetPageText(request, cancellationToken);
        }
    }
}


internal static class Sizes
{
    /// <summary>Compares the font size estimated for recognised words with the size the source page really uses, word by word.</summary>
    internal static int Run(Dictionary<string, string> opt)
    {
        string eval = opt["--eval"];
        string dir = Path.Combine(eval, "scan");
        using var source = new OcrTextSource(new OcrTextSourceOptions());
        var ratios = new List<double>();
        foreach (string line in File.ReadLines(Path.Combine(dir, "scan.csv")).Skip(1))
        {
            string[] f = line.Split(',');
            if (f[2] != "scan" || f[0] != "latin")
            {
                continue;
            }

            string src = f[5];
            string pdf = File.Exists(Path.Combine(eval, "semantic", src + ".pdf")) ? Path.Combine(eval, "semantic", src + ".pdf") : Path.Combine(eval, "files", src + ".pdf");
            using PdfDocument doc = PdfDocument.Open(pdf);
            PdfPageText truth = doc.Pages[0].ExtractText(new PdfTextOptions { RetainGlyphs = true });
            var real = new Dictionary<string, List<double>>(StringComparer.Ordinal);
            foreach (PdfTextBlock b in truth.Blocks)
            {
                foreach (PdfTextLine l in b.Lines)
                {
                    foreach (PdfTextWord w in l.Words)
                    {
                        if (w.GlyphIndices.Count > 0)
                        {
                            if (!real.TryGetValue(w.Text, out List<double>? list))
                            {
                                real[w.Text] = list = [];
                            }

                            list.Add(truth.Glyphs[w.GlyphIndices[0]].Size);
                        }
                    }
                }
            }

            using PdfHtmlConverter conv = PdfHtmlConverter.Open(Path.Combine(dir, f[3]), new PdfHtmlOptions { TextSource = source });
            PdfHtmlPageAnalysis a = conv.Analyze(0);
            var perFile = new List<double>();
            foreach (PdfHtmlTextBlock b in a.Text.Blocks)
            {
                foreach (PdfHtmlTextLine l in b.Lines)
                {
                    foreach (PdfHtmlTextWord w in l.Words)
                    {
                        if (real.TryGetValue(w.Text, out List<double>? list) && list.Count == 1 && list[0] > 0)
                        {
                            perFile.Add(w.FontSize / list[0]);
                        }
                    }
                }
            }

            perFile.Sort();
            if (perFile.Count > 0)
            {
                Console.WriteLine($"{f[3],-40} {perFile.Count,4} words  estimated/real: p10 {perFile[perFile.Count / 10]:0.00} median {perFile[perFile.Count / 2]:0.00} p90 {perFile[perFile.Count * 9 / 10]:0.00}");
                ratios.AddRange(perFile);
            }
        }

        ratios.Sort();
        Console.WriteLine($"all {ratios.Count} words: p10 {ratios[ratios.Count / 10]:0.00} median {ratios[ratios.Count / 2]:0.00} p90 {ratios[ratios.Count * 9 / 10]:0.00}");
        return 0;
    }
}


internal static class Dump
{
    /// <summary>Prints the recognised blocks of page 1: kind, role, then each line with its box and the size given to its first word.</summary>
    internal static int Run(Dictionary<string, string> opt)
    {
        using var source = new OcrTextSource(new OcrTextSourceOptions { Mode = OcrMode.Always });
        using PdfHtmlConverter conv = PdfHtmlConverter.Open(opt["--file"], new PdfHtmlOptions { TextSource = source });
        PdfHtmlPageAnalysis a = conv.Analyze(0);
        int i = 0;
        foreach (PdfHtmlTextBlock b in a.Text.Blocks)
        {
            Console.WriteLine($"block {i++} {b.Kind} {b.Role} table={b.IsTable}");
            foreach (PdfHtmlTextLine l in b.Lines)
            {
                Console.WriteLine($"  [{l.Bounds.Left:0.#},{l.Bounds.Bottom:0.#},{l.Bounds.Right:0.#},{l.Bounds.Top:0.#}] size {l.Words[0].FontSize:0.#}: {l.Text}");
            }
        }

        return 0;
    }
}
