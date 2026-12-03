using OnePdf;

namespace OnePdf.Html.Eval;

internal sealed record SemRow(string Category, string File, string Converter, bool Ok, string Error, Dictionary<string, Tally> Tallies, TextMetrics.Score Text, double Millis, long Bytes, Uncovered Uncovered = default, int Pages = 0);

/// <summary>
/// The semantic measurement. The truth for each file is a tree (a PDF's own tags, or a document built in code). The file is converted
/// without its tags (they are removed first, unless <c>--tagged</c>), the resulting HTML is loaded in Chrome, its DOM is mapped to the shared
/// tree, and the structure items and the reading text are scored against the truth.
/// </summary>
internal static class SemanticRun
{
    internal static int Run(Options o)
    {
        string setDir = Path.GetDirectoryName(Path.GetFullPath(o.Set))!;
        var rows = new List<SemRow>();
        Directory.CreateDirectory(o.Results);
        string work = Path.Combine(o.Work, "semantic");
        Directory.CreateDirectory(Path.Combine(work, "untagged"));
        List<(string Category, string File, string Truth)> entries = [];
        foreach (string raw in File.ReadLines(o.Set))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] == '#' || line.StartsWith("category,", StringComparison.Ordinal))
            {
                continue;
            }

            string[] f = line.Split(',');
            entries.Add((f[0].Trim(), f[1].Trim(), f[2].Trim()));
        }

        if (o.Only is not null)
        {
            entries = [.. entries.Where(e => e.File.Contains(o.Only, StringComparison.OrdinalIgnoreCase) || e.Category.Equals(o.Only, StringComparison.OrdinalIgnoreCase))];
        }

        string load0 = Machine.Load();
        using ChromeSession chrome = ChromeSession.Start(o.Chrome, o.Work);
        Console.WriteLine($"semantic: {entries.Count} files, converters: {string.Join(", ", o.Converters.Select(c => c.Name))}; {chrome.Version}");
        foreach ((string category, string file, string truthRef) in entries)
        {
            string pdf = Path.Combine(setDir, file);
            string id = Path.GetFileNameWithoutExtension(file);
            Node? truth = truthRef == "tags" ? TagTruth.FromPdf(pdf) : Node.LoadTruth(Path.Combine(setDir, truthRef));
            if (truth is null)
            {
                Console.WriteLine($"  {id}: no truth, skipped");
                continue;
            }

            Structure.Coalesce(truth);
            List<Item> truthItems = Structure.Items(truth);
            if (truthItems.Count == 0)
            {
                Console.WriteLine($"  {id}: the truth has no structure items, skipped");
                continue;
            }

            string truthText = Structure.Text(truth);
            int pageCount;
            using (PdfDocument pd = PdfDocument.Open(pdf))
            {
                pageCount = pd.Pages.Count;
            }

            string input = o.Tagged ? pdf : Untag(pdf, Path.Combine(work, "untagged", id + ".pdf"));
            Console.WriteLine($"  {category}/{id}: {truthItems.Count} truth items");
            foreach (Converter c in o.Converters)
            {
                Converter.Result r = c.Run(input, work, "semantic", o.Timeout);
                var tallies = new Dictionary<string, Tally>();
                TextMetrics.Score text = TextMetrics.Score.Missing(truthText);
                string error = r.Error;
                bool ok = false;
                Uncovered uncovered = default;
                if (r.Ok && r.Html is not null)
                {
                    try
                    {
                        Node found = HtmlMap.Map(Dom.Read(chrome, r.Html));
                        Structure.Coalesce(found);
                        List<Item> foundItems = Structure.Items(found);
                        tallies = StructureScore.Score(truthItems, foundItems, !o.Tagged, out uncovered);
                        Dump(o, id, c.Name, truthItems, foundItems);
                        DumpText(o, id, c.Name, truthText, Structure.Text(found));
                        text = TextMetrics.ScorePage(truthText, Structure.Text(found));
                        ok = true;
                    }
                    catch (Exception e) when (e is InvalidOperationException or IOException or System.Text.Json.JsonException or OperationCanceledException)
                    {
                        error = "browser: " + e.Message;
                    }
                }

                if (!ok)
                {
                    tallies = StructureScore.Score(truthItems, [], !o.Tagged);
                }

                rows.Add(new SemRow(category, id, c.Name, ok, error, tallies, text, r.Millis, r.Bytes, uncovered, pageCount));
            }
        }

        string report = Report(o, entries.Select(e => e.Category).Distinct().ToArray(), rows, load0, chrome.Version);
        File.WriteAllText(Path.Combine(o.Results, "semantic-results.md"), report);
        File.WriteAllText(Path.Combine(o.Results, "semantic-files.csv"), FilesCsv(rows));
        Console.WriteLine(report);
        return 0;
    }

    /// <summary>Writes the truth items and the found items of one file as text, so a low score can be read item by item.</summary>
    private static void Dump(Options o, string id, string converter, List<Item> truth, List<Item> found)
    {
        string dir = Path.Combine(o.Results, "items");
        Directory.CreateDirectory(dir);
        static string Line(Item i) => i.Kind + " [" + i.Attrs + "] " + i.Text;
        File.WriteAllLines(Path.Combine(dir, id + "." + converter + ".truth.txt"), truth.Select(Line));
        File.WriteAllLines(Path.Combine(dir, id + "." + converter + ".found.txt"), found.Select(Line));
    }

    /// <summary>Writes the two texts the content and order errors compare, so a score can be traced to the words behind it.</summary>
    private static void DumpText(Options o, string id, string converter, string truth, string found)
    {
        string dir = Path.Combine(o.Results, "items");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, id + "." + converter + ".truth.text"), truth);
        File.WriteAllText(Path.Combine(dir, id + "." + converter + ".found.text"), found);
    }

    internal static string Untag(string source, string target)
    {
        using PdfDocument doc = PdfDocument.Open(source, new PdfOpenOptions { AllowEditing = true });
        doc.RemoveTags();
        doc.Save(target);
        return target;
    }

    private static Tally Total(IEnumerable<SemRow> rows, string? kind) =>
        rows.Aggregate(default(Tally), (acc, r) => acc + (kind is null ? r.Tallies.Where(t => t.Key != StructureScore.AltKind).Aggregate(default(Tally), (a, b) => a + b.Value) : r.Tallies.GetValueOrDefault(kind)));

    private static string Report(Options o, string[] categories, List<SemRow> rows, string load0, string chromeVersion)
    {
        string[] names = [.. o.Converters.Select(c => c.Name)];
        var sb = new StringBuilder();
        sb.AppendLine("# Semantic results");
        sb.AppendLine();
        sb.AppendLine($"- Machine: {Machine.Describe()} (load at start {load0})");
        sb.AppendLine($"- Browser: {chromeVersion}. Input to converters: {(o.Tagged ? "the tagged PDF" : "the PDF with its tags removed")}.");
        foreach (Converter c in o.Converters)
        {
            sb.AppendLine($"- {c.Name}: {(c.Exe is null ? "drop-in folder " + c.DropIn : c.Exe + " " + c.Args)}");
        }

        sb.AppendLine("- Structure F1 = 2 x matched / (truth items + found items), over headings (with level), paragraphs, lists (ordered, depth), list items (depth), tables (rows, columns), cells (position, spans, header), figures (alt text when tagged input is used; by presence and position when tags are removed, with alt agreement in its own row), captions, links (target) and notes; text must be at least 80 % similar. Reading order: content error and order error as in the extraction scorer, truth text against the HTML's text in document order. A file a converter fails on scores zero.");
        sb.AppendLine();

        sb.AppendLine("## Structure accuracy: F1 % (higher is better)");
        sb.AppendLine();
        sb.AppendLine("| category | files | truth items | " + string.Join(" | ", names) + " |");
        sb.AppendLine("|---|---:|---:|" + string.Concat(names.Select(_ => "---:|")));
        foreach (string cat in categories.Append("**overall**"))
        {
            bool all = cat == "**overall**";
            SemRow[] first = [.. rows.Where(r => (all || r.Category == cat) && r.Converter == names[0])];
            sb.Append($"| {cat} | {first.Length} | {Total(first, null).Truth} |");
            foreach (string n in names)
            {
                sb.Append($" {100 * Total(rows.Where(r => (all || r.Category == cat) && r.Converter == n), null).F1:0.0} |");
            }

            sb.AppendLine();
        }

        sb.AppendLine();
        sb.AppendLine("## Tables per category: cell F1 % (header cells, spans and positions must match) / table F1 % / false tables (tables found where the truth has none)");
        sb.AppendLine();
        sb.AppendLine("| category | tables | cells | " + string.Join(" | ", names) + " |");
        sb.AppendLine("|---|---:|---:|" + string.Concat(names.Select(_ => "---:|")));
        foreach (string cat in categories.Append("**overall**"))
        {
            bool all = cat == "**overall**";
            SemRow[] first = [.. rows.Where(r => (all || r.Category == cat) && r.Converter == names[0])];
            Tally t0 = Total(first, "Table");
            Tally c0 = Total(first, "Cell");
            if (t0.Truth + t0.Found == 0)
            {
                continue;
            }

            sb.Append($"| {cat} | {t0.Truth} | {c0.Truth} |");
            foreach (string n in names)
            {
                SemRow[] mine = [.. rows.Where(r => (all || r.Category == cat) && r.Converter == n)];
                Tally t = Total(mine, "Table");
                Tally c = Total(mine, "Cell");
                long falseTables = mine.Where(r => r.Tallies.GetValueOrDefault("Table").Truth == 0).Sum(r => r.Tallies.GetValueOrDefault("Table").Found);
                sb.Append($" {100 * c.F1:0.0} / {100 * t.F1:0.0} / {falseTables} |");
            }

            sb.AppendLine();
        }

        sb.AppendLine();
        sb.AppendLine("## Structure accuracy by kind, all files: F1 % (truth items)");
        sb.AppendLine();
        sb.AppendLine("| kind | truth | " + string.Join(" | ", names) + " |");
        sb.AppendLine("|---|---:|" + string.Concat(names.Select(_ => "---:|")));
        foreach (string kind in StructureScore.Kinds.Append(StructureScore.AltKind))
        {
            Tally t0 = Total(rows.Where(r => r.Converter == names[0]), kind);
            if (t0.Truth == 0)
            {
                continue;
            }

            sb.Append($"| {kind} | {t0.Truth} |");
            foreach (string n in names)
            {
                sb.Append($" {100 * Total(rows.Where(r => r.Converter == n), kind).F1:0.0} |");
            }

            sb.AppendLine();
        }

        sb.AppendLine();
        sb.AppendLine("## Reading order against the truth text: content error % / order error % (lower is better)");
        sb.AppendLine();
        sb.AppendLine("| category | " + string.Join(" | ", names) + " |");
        sb.AppendLine("|---|" + string.Concat(names.Select(_ => "---:|")));
        foreach (string cat in categories.Append("**overall**"))
        {
            bool all = cat == "**overall**";
            sb.Append($"| {cat} |");
            foreach (string n in names)
            {
                TextMetrics.Score s = default;
                foreach (SemRow r in rows.Where(r => (all || r.Category == cat) && r.Converter == n))
                {
                    s += r.Text;
                }

                sb.Append($" {100 * s.ContentRate:0.0} / {100 * s.OrderRate:0.0} |");
            }

            sb.AppendLine();
        }

        sb.AppendLine();
        sb.AppendLine("## Output size: KB of HTML per PDF page (total bytes / total pages)");
        sb.AppendLine();
        sb.AppendLine("| category | " + string.Join(" | ", names) + " |");
        sb.AppendLine("|---|" + string.Concat(names.Select(_ => "---:|")));
        foreach (string cat in categories.Append("**overall**"))
        {
            bool all = cat == "**overall**";
            sb.Append($"| {cat} |");
            foreach (string n in names)
            {
                SemRow[] sel = [.. rows.Where(r => (all || r.Category == cat) && r.Converter == n && r.Ok)];
                long pages = sel.Sum(r => r.Pages);
                sb.Append($" {(pages == 0 ? 0 : sel.Sum(r => r.Bytes) / 1024.0 / pages):0.0} |");
            }

            sb.AppendLine();
        }

        sb.AppendLine();
        sb.AppendLine("## Found text the truth does not cover: share of found heading/paragraph/list-item/caption/note characters, left out of the structure score (see README)");
        sb.AppendLine();
        sb.AppendLine("| category | " + string.Join(" | ", names) + " |");
        sb.AppendLine("|---|" + string.Concat(names.Select(_ => "---:|")));
        foreach (string cat in categories.Append("**overall**"))
        {
            bool all = cat == "**overall**";
            sb.Append($"| {cat} |");
            foreach (string n in names)
            {
                SemRow[] sel = [.. rows.Where(r => (all || r.Category == cat) && r.Converter == n)];
                long chars = sel.Sum(r => r.Uncovered.Chars), total = sel.Sum(r => r.Uncovered.TotalChars);
                sb.Append($" {(total == 0 ? 0 : 100.0 * chars / total):0.0} % ({sel.Sum(r => r.Uncovered.Items)} items) |");
            }

            sb.AppendLine();
        }

        sb.AppendLine();
        sb.AppendLine("## Failures");
        sb.AppendLine();
        foreach (string n in names)
        {
            SemRow[] bad = [.. rows.Where(r => r.Converter == n && !r.Ok)];
            sb.AppendLine($"- {n}: {bad.Length} of {rows.Count(r => r.Converter == n)} files failed" + (bad.Length > 0 ? " (" + string.Join("; ", bad.Take(5).Select(b => b.File + ": " + b.Error)) + ")" : ""));
        }

        sb.AppendLine();
        sb.AppendLine("Per-file rows: `semantic-files.csv`.");
        return sb.ToString();
    }

    private static string FilesCsv(List<SemRow> rows)
    {
        var sb = new StringBuilder("category,file,converter,ok,structure_f1,truth_items,found_items,matched,content_error,order_error,pages,uncovered_items,uncovered_chars,text_chars,millis,bytes,tables_truth,tables_found,tables_matched,cells_truth,cells_found,cells_matched,error\n");
        foreach (SemRow r in rows)
        {
            Tally t = Total([r], null);
            sb.AppendLine(string.Join(',', r.Category, r.File, r.Converter, r.Ok ? "1" : "0", t.F1.ToString("0.0000", CultureInfo.InvariantCulture), t.Truth, t.Found, t.Matched,
                r.Text.ContentRate.ToString("0.0000", CultureInfo.InvariantCulture), r.Text.OrderRate.ToString("0.0000", CultureInfo.InvariantCulture),
                r.Pages, r.Uncovered.Items, r.Uncovered.Chars, r.Uncovered.TotalChars,
                r.Millis.ToString("0", CultureInfo.InvariantCulture), r.Bytes,
                r.Tallies.GetValueOrDefault("Table").Truth, r.Tallies.GetValueOrDefault("Table").Found, r.Tallies.GetValueOrDefault("Table").Matched,
                r.Tallies.GetValueOrDefault("Cell").Truth, r.Tallies.GetValueOrDefault("Cell").Found, r.Tallies.GetValueOrDefault("Cell").Matched, r.Error.Replace(',', ';').Replace('\n', ' ')));
        }

        return sb.ToString();
    }
}
