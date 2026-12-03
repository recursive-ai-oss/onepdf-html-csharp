using System.Text.Json.Nodes;
using OnePdf;
using OnePdf.Text;

namespace OnePdf.Html.Eval;

/// <summary>One line of a corpus list: a category, a file and the pages to judge.</summary>
internal sealed record SetEntry(string Category, string File, string PageSpec)
{
    internal string Id => Path.GetFileNameWithoutExtension(File);

    /// <summary>Reads <c>category,file,pages</c> rows. <c>pages</c> is <c>all</c>, a count (<c>2</c> means the first two) or <c>from-to</c> (1-based).</summary>
    internal static List<SetEntry> Load(string csv)
    {
        var list = new List<SetEntry>();
        foreach (string raw in System.IO.File.ReadLines(csv))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] == '#' || line.StartsWith("category,", StringComparison.Ordinal))
            {
                continue;
            }

            string[] f = line.Split(',');
            list.Add(new SetEntry(f[0].Trim(), f[1].Trim(), f.Length > 2 ? f[2].Trim() : "2"));
        }

        return list;
    }

    /// <summary>The zero-based page range this entry selects out of a document with the given page count.</summary>
    internal (int Start, int Count) Range(int pageCount)
    {
        string s = PageSpec;
        int start = 0, count = pageCount;
        if (s != "all")
        {
            int dash = s.IndexOf('-', StringComparison.Ordinal);
            if (dash > 0)
            {
                start = int.Parse(s.AsSpan(0, dash), CultureInfo.InvariantCulture) - 1;
                count = int.Parse(s.AsSpan(dash + 1), CultureInfo.InvariantCulture) - start;
            }
            else
            {
                count = int.Parse(s, CultureInfo.InvariantCulture);
            }
        }

        start = Math.Clamp(start, 0, Math.Max(0, pageCount - 1));
        count = Math.Clamp(count, 1, Math.Max(1, pageCount - start));
        return (start, count);
    }
}

internal sealed record PageRow(string Category, string File, int Page, string Converter, bool Ok, VisualScore Visual, TextMetrics.Score Text, string Note);

internal sealed record FileRow(string Category, string File, string Converter, bool Ok, double Millis, long Bytes, int Pages, string Error, int Faces = 0, int FacesFailed = 0, long FontBytes = 0);

/// <summary>
/// The fixed-layout measurement. For every page of the set it renders the PDF with the published renderer (the reference), converts
/// the page with each converter, opens the result in headless Chrome, takes a screenshot of the page's box at the reference's pixel
/// size, and compares: visual similarity, text error against the PDF library's own extraction, output size, conversion time.
/// </summary>
internal static class FixedRun
{
    private const int WorstKept = 10;

    internal static int Run(Options o)
    {
        List<SetEntry> set = SetEntry.Load(o.Set);
        if (o.Only is not null)
        {
            set = [.. set.Where(e => e.Id.Contains(o.Only, StringComparison.OrdinalIgnoreCase) || e.Category.Equals(o.Only, StringComparison.OrdinalIgnoreCase))];
        }

        if (o.Limit > 0)
        {
            set = [.. set.Take(o.Limit)];
        }

        Directory.CreateDirectory(o.Results);
        string work = Path.Combine(o.Work, "fixed");
        Directory.CreateDirectory(work);
        string filesDir = o.FilesDir ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(o.Set))!, "files");
        string load0 = Machine.Load();
        var pages = new List<PageRow>();
        var files = new List<FileRow>();
        var worst = new Dictionary<string, List<(double Score, string Path)>>();
        using ChromeSession chrome = ChromeSession.Start(o.Chrome, o.Work);
        Console.WriteLine($"fixed: {set.Count} files, converters: {string.Join(", ", o.Converters.Select(c => c.Name))}; {chrome.Version}");

        foreach (SetEntry entry in set)
        {
            string source = Path.Combine(filesDir, entry.File);
            try
            {
                Evaluate(o, entry, source, work, chrome, pages, files, worst);
            }
            catch (Exception e) when (e is IOException or InvalidOperationException or FormatException or ArgumentException or PdfException or UnauthorizedAccessException)
            {
                Console.WriteLine($"  {entry.Id}: skipped, reference failed: {e.Message}");
                files.Add(new FileRow(entry.Category, entry.Id, "(reference)", false, 0, 0, 0, e.Message));
            }
        }

        string load1 = Machine.Load();
        string report = FixedReport.Build(o, set, pages, files, load0, load1, chrome.Version);
        File.WriteAllText(Path.Combine(o.Results, "fixed-results.md"), report);
        File.WriteAllText(Path.Combine(o.Results, "fixed-pages.csv"), FixedReport.PagesCsv(pages));
        File.WriteAllText(Path.Combine(o.Results, "fixed-files.csv"), FixedReport.FilesCsv(files));
        Console.WriteLine(report);
        return 0;
    }

    private static void Evaluate(Options o, SetEntry entry, string source, string work, ChromeSession chrome, List<PageRow> pages, List<FileRow> files, Dictionary<string, List<(double, string)>> worst)
    {
        string trimmed = Path.Combine(work, "pdf", entry.Id + ".pdf");
        Directory.CreateDirectory(Path.GetDirectoryName(trimmed)!);
        string[] referenceText = Trim(source, trimmed, entry);
        List<Pixels> reference = Imaging.RenderPdf(trimmed, o.Dpi);
        int n = Math.Min(reference.Count, referenceText.Length);
        Console.WriteLine($"  {entry.Category}/{entry.Id}: {n} page(s)");

        foreach (Converter c in o.Converters)
        {
            Converter.Result r = c.Run(trimmed, work, "fixed", o.Timeout);
            int faces = 0, facesFailed = 0;
            var shots = new List<(Pixels Shot, string Text)?>();
            string note = r.Error;
            if (r.Ok && r.Html is not null)
            {
                try
                {
                    shots = Capture(chrome, r.Html, c.PageSelector ?? o.PageSelector, reference, n, out faces, out facesFailed);
                }
                catch (Exception e) when (e is InvalidOperationException or IOException or System.Text.Json.JsonException or ArgumentException or OperationCanceledException)
                {
                    note = "browser: " + e.Message;
                }
            }

            files.Add(new FileRow(entry.Category, entry.Id, c.Name, r.Ok, r.Millis, r.Bytes, n, r.Error, faces, facesFailed, r.Ok ? FontBytes(r.OutDir, r.Html) : 0));
            for (int p = 0; p < n; p++)
            {
                (Pixels Shot, string Text)? got = p < shots.Count ? shots[p] : null;
                if (got is null)
                {
                    pages.Add(new PageRow(entry.Category, entry.Id, p + 1, c.Name, false, VisualScore.Worst, TextMetrics.Score.Missing(referenceText[p]), note.Length > 0 ? note : "page missing"));
                    continue;
                }

                VisualScore v = Imaging.Compare(reference[p], got.Value.Shot);
                TextMetrics.Score t = TextMetrics.ScorePage(referenceText[p], got.Value.Text);
                pages.Add(new PageRow(entry.Category, entry.Id, p + 1, c.Name, true, v, t, ""));
                KeepWorst(o, c.Name, entry.Id, p + 1, v.Ssim, reference[p], got.Value.Shot, worst);
            }
        }
    }

    /// <summary>
    /// Writes the selected pages to a new PDF and returns the extraction of each. A file that cannot be split is judged on its
    /// own first pages (the converter then sees the whole file).
    /// </summary>
    private static string[] Trim(string source, string target, SetEntry entry)
    {
        using PdfDocument doc = PdfDocument.Open(source);
        (int start, int count) = entry.Range(doc.Pages.Count);
        bool whole = start == 0 && count == doc.Pages.Count;
        if (whole)
        {
            File.Copy(source, target, overwrite: true);
        }
        else
        {
            try
            {
                IReadOnlyList<PdfDocument> parts = PdfDocument.Split(doc, [new PdfPageRange(start, count)]);
                using PdfDocument part = parts[0];
                part.Save(target);
                foreach (PdfDocument extra in parts.Skip(1))
                {
                    extra.Dispose();
                }
            }
            catch (Exception e) when (e is PdfException or InvalidOperationException or ArgumentException or IOException)
            {
                File.Copy(source, target, overwrite: true);
                count = Math.Min(count, doc.Pages.Count);
                start = 0;
            }
        }

        using PdfDocument t = PdfDocument.Open(target);
        int total = Math.Min(t.Pages.Count, whole ? t.Pages.Count : Math.Max(count, 1));
        var text = new string[total];
        for (int i = 0; i < total; i++)
        {
            text[i] = t.Pages[i].ExtractText().Text;
        }

        return text;
    }

    /// <summary>Opens the HTML in Chrome and screenshots each page element at the reference's pixel size.</summary>
    private static List<(Pixels, string)?> Capture(ChromeSession chrome, string html, string selector, List<Pixels> reference, int n, out int faces, out int facesFailed)
    {
        chrome.Open(html);
        // Every font the page declares must be loaded by the browser: a face it rejected shows as status "error".
        JsonNode status = JsonNode.Parse(chrome.Evaluate("JSON.stringify([...document.fonts].map(f => f.status))")) ?? new JsonArray();
        faces = status.AsArray().Count;
        facesFailed = status.AsArray().Count(s => s?.GetValue<string>() != "loaded");
        string js = "(() => { const sel = " + new JsonValueLiteral(selector).Json + "; let els = [...document.querySelectorAll(sel)];" +
            "els = els.filter(e => !els.some(o => o !== e && o.contains(e)));" +
            "if (els.length === 0 && " + (n == 1 ? "true" : "false") + ") els = [document.body];" +
            "return JSON.stringify(els.map(e => { const r = e.getBoundingClientRect(); return { x: r.left + window.scrollX, y: r.top + window.scrollY, w: r.width, h: r.height, t: e.innerText }; })); })()";
        JsonNode boxes = JsonNode.Parse(chrome.Evaluate(js), documentOptions: new System.Text.Json.JsonDocumentOptions { MaxDepth = 64 }) ?? new JsonArray();
        var result = new List<(Pixels, string)?>();
        foreach (JsonNode? b in boxes.AsArray().Take(n))
        {
            double w = b!["w"]!.GetValue<double>(), h = b["h"]!.GetValue<double>();
            int i = result.Count;
            if (w < 1 || h < 1)
            {
                result.Add(null);
                continue;
            }

            double scale = reference[i].Width / w;
            byte[] png = chrome.Screenshot(b["x"]!.GetValue<double>(), b["y"]!.GetValue<double>(), w, h, scale);
            result.Add((Pixels.FromPng(png), b["t"]?.GetValue<string>() ?? ""));
        }

        return result;
    }

    /// <summary>Bytes of the fonts a converter wrote: font files beside the HTML and fonts embedded in it as data URLs.</summary>
    private static long FontBytes(string dir, string? html)
    {
        long total = 0;
        foreach (string f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
        {
            string ext = Path.GetExtension(f).ToLowerInvariant();
            if (ext is ".woff" or ".woff2" or ".ttf" or ".otf" or ".eot")
            {
                total += new FileInfo(f).Length;
            }
            else if (ext is ".html" or ".htm" or ".css")
            {
                string text = File.ReadAllText(f);
                foreach (string prefix in new[] { "data:font/", "data:application/font" })
                {
                    int at = 0;
                    while ((at = text.IndexOf(prefix, at, StringComparison.Ordinal)) >= 0)
                    {
                        int start = text.IndexOf("base64,", at, StringComparison.Ordinal);
                        if (start < 0)
                        {
                            break;
                        }

                        start += 7;
                        int end = start;
                        while (end < text.Length && (char.IsAsciiLetterOrDigit(text[end]) || text[end] is '+' or '/' or '='))
                        {
                            end++;
                        }

                        total += (end - start) * 3L / 4;
                        at = end;
                    }
                }
            }
        }

        _ = html;
        return total;
    }

    private static void KeepWorst(Options o, string converter, string file, int page, double score, Pixels reference, Pixels shot, Dictionary<string, List<(double Score, string Path)>> worst)
    {
        if (!worst.TryGetValue(converter, out List<(double Score, string Path)>? list))
        {
            list = [];
            worst[converter] = list;
        }

        if (list.Count >= WorstKept && score >= list[^1].Score)
        {
            return;
        }

        string path = Path.Combine(o.Results, "worst", converter, $"{score:0.000}-{file}-p{page}.png");
        Imaging.WriteSideBySide(path, reference, shot);
        list.Add((score, path));
        list.Sort((a, b) => a.Score.CompareTo(b.Score));
        while (list.Count > WorstKept)
        {
            File.Delete(list[^1].Path);
            list.RemoveAt(list.Count - 1);
        }
    }
}

/// <summary>A string as a JavaScript string literal.</summary>
internal readonly record struct JsonValueLiteral(string Value)
{
    internal string Json => JsonValue.Create(Value)!.ToJsonString();
}
