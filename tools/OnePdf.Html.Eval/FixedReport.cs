namespace OnePdf.Html.Eval;

/// <summary>Turns per-page and per-file rows into the markdown tables and CSV files of a fixed-layout run.</summary>
internal static class FixedReport
{
    internal static string Build(Options o, List<SetEntry> set, List<PageRow> pages, List<FileRow> files, string load0, string load1, string chromeVersion)
    {
        var sb = new StringBuilder();
        string[] names = [.. o.Converters.Select(c => c.Name)];
        string[] categories = [.. set.Select(e => e.Category).Distinct()];
        sb.AppendLine("# Fixed-layout results");
        sb.AppendLine();
        sb.AppendLine($"- Machine: {Machine.Describe()} (load at start {load0}, at end {load1})");
        sb.AppendLine($"- Browser: {chromeVersion}; reference: RecursiveAI.OneImage.Pdf render at {o.Dpi} dpi; text reference: RecursiveAI.OnePdf extraction (default options)");
        foreach (Converter c in o.Converters)
        {
            sb.AppendLine($"- {c.Name}: {(c.Exe is null ? "drop-in folder " + c.DropIn : c.Exe + " " + c.Args)}");
        }

        sb.AppendLine($"- Set: {set.Count} files, {pages.Select(p => (p.File, p.Page)).Distinct().Count()} pages. A page a converter does not produce scores as the worst case (SSIM 0, ink mismatch 100 %, text error as if empty).");
        sb.AppendLine("- Conversion time and size are per file and indicative: wall time of the converter process, bytes of every file it wrote, divided by the pages judged.");
        sb.AppendLine();

        Table(sb, "Visual similarity: SSIM (higher is better, 1 = identical)", categories, names, pages, (rows, _) => rows.Count == 0 ? double.NaN : rows.Average(r => r.Visual.Ssim), "0.000");
        Table(sb, "Visual difference: ink mismatch % (3x3-block averages; lower is better)", categories, names, pages, (rows, _) => rows.Count == 0 ? double.NaN : 100 * rows.Average(r => r.Visual.InkMismatch), "0.0");
        Table(sb, "Text content error % against the PDF's extraction (lower is better)", categories, names, pages, (rows, _) => rows.Count == 0 ? double.NaN : 100 * Sum(rows).ContentRate, "0.0");
        Table(sb, "Text reading-order error % against the PDF's extraction (lower is better)", categories, names, pages, (rows, _) => rows.Count == 0 ? double.NaN : 100 * Sum(rows).OrderRate, "0.0");

        sb.AppendLine("## Output size, KiB per page (lower is better)");
        sb.AppendLine();
        FileTable(sb, categories, names, files, rows => rows.Average(f => f.Bytes / 1024.0 / Math.Max(1, f.Pages)), "0.0");
        sb.AppendLine("## Web fonts: faces the browser loaded of those declared, and font bytes, KiB per page");
        sb.AppendLine();
        sb.AppendLine("| converter | faces declared | faces rejected | font KiB per page |");
        sb.AppendLine("|---|---:|---:|---:|");
        foreach (string n in names)
        {
            List<FileRow> rows = [.. files.Where(f => f.Converter == n && f.Ok)];
            sb.AppendLine($"| {n} | {rows.Sum(f => f.Faces)} | {rows.Sum(f => f.FacesFailed)} | {(rows.Count == 0 ? 0 : rows.Average(f => f.FontBytes / 1024.0 / Math.Max(1, f.Pages))).ToString("0.0", CultureInfo.InvariantCulture)} |");
        }

        sb.AppendLine();
        sb.AppendLine("## Conversion time, ms per page (lower is better, indicative)");
        sb.AppendLine();
        FileTable(sb, categories, names, files, rows => rows.Average(f => f.Millis / Math.Max(1, f.Pages)), "0");

        sb.AppendLine("## Pages not produced");
        sb.AppendLine();
        sb.AppendLine("| " + string.Join(" | ", ["converter", .. names.Skip(0).Take(0)]) + " | pages missing | of | files failed | of |");
        sb.AppendLine("|---|---:|---:|---:|---:|");
        foreach (string n in names)
        {
            List<PageRow> pr = [.. pages.Where(p => p.Converter == n)];
            List<FileRow> fr = [.. files.Where(f => f.Converter == n)];
            sb.AppendLine($"| {n} | {pr.Count(p => !p.Ok)} | {pr.Count} | {fr.Count(f => !f.Ok)} | {fr.Count} |");
        }

        sb.AppendLine();
        List<FileRow> refFail = [.. files.Where(f => f.Converter == "(reference)")];
        if (refFail.Count > 0)
        {
            sb.AppendLine("Files skipped because the reference could not be made: " + string.Join(", ", refFail.Select(f => f.File)));
            sb.AppendLine();
        }

        sb.AppendLine("Per-page rows: `fixed-pages.csv`; per-file rows: `fixed-files.csv`; the worst pages (reference | converted | difference) are in `worst/<converter>/`.");
        return sb.ToString();
    }

    private static TextMetrics.Score Sum(List<PageRow> rows)
    {
        TextMetrics.Score s = default;
        foreach (PageRow r in rows)
        {
            s += r.Text;
        }

        return s;
    }

    private static void Table(StringBuilder sb, string title, string[] categories, string[] names, List<PageRow> pages, Func<List<PageRow>, string, double> value, string format)
    {
        sb.AppendLine("## " + title);
        sb.AppendLine();
        sb.AppendLine("| category | pages | " + string.Join(" | ", names) + " |");
        sb.AppendLine("|---|---:|" + string.Concat(names.Select(_ => "---:|")));
        foreach (string cat in categories.Append("**overall**"))
        {
            bool all = cat == "**overall**";
            int count = pages.Where(p => (all || p.Category == cat) && p.Converter == names[0]).Count();
            sb.Append($"| {cat} | {count} |");
            foreach (string n in names)
            {
                List<PageRow> rows = [.. pages.Where(p => (all || p.Category == cat) && p.Converter == n)];
                double v = value(rows, n);
                sb.Append(' ').Append(double.IsNaN(v) ? "n/a" : v.ToString(format, CultureInfo.InvariantCulture)).Append(" |");
            }

            sb.AppendLine();
        }

        sb.AppendLine();
    }

    private static void FileTable(StringBuilder sb, string[] categories, string[] names, List<FileRow> files, Func<List<FileRow>, double> value, string format)
    {
        sb.AppendLine("| category | files | " + string.Join(" | ", names) + " |");
        sb.AppendLine("|---|---:|" + string.Concat(names.Select(_ => "---:|")));
        foreach (string cat in categories.Append("**overall**"))
        {
            bool all = cat == "**overall**";
            int count = files.Count(f => (all || f.Category == cat) && f.Converter == names[0]);
            sb.Append($"| {cat} | {count} |");
            foreach (string n in names)
            {
                // Time and size are judged on the files a converter produced; a failure is counted in the table below.
                List<FileRow> rows = [.. files.Where(f => (all || f.Category == cat) && f.Converter == n && f.Ok)];
                sb.Append(' ').Append(rows.Count == 0 ? "n/a" : value(rows).ToString(format, CultureInfo.InvariantCulture)).Append(" |");
            }

            sb.AppendLine();
        }

        sb.AppendLine();
    }

    internal static string PagesCsv(List<PageRow> pages)
    {
        var sb = new StringBuilder("category,file,page,converter,ok,ssim,ink_mismatch,diff_share,content_distance,content_size,order_distance,order_size,note\n");
        foreach (PageRow p in pages)
        {
            sb.AppendLine(string.Join(',', p.Category, p.File, p.Page.ToString(CultureInfo.InvariantCulture), p.Converter, p.Ok ? "1" : "0",
                p.Visual.Ssim.ToString("0.0000", CultureInfo.InvariantCulture), p.Visual.InkMismatch.ToString("0.0000", CultureInfo.InvariantCulture),
                p.Visual.DiffShare.ToString("0.0000", CultureInfo.InvariantCulture), p.Text.ContentDistance, p.Text.ContentSize, p.Text.OrderDistance, p.Text.OrderSize,
                p.Note.Replace(',', ';').Replace('\n', ' ')));
        }

        return sb.ToString();
    }

    internal static string FilesCsv(List<FileRow> files)
    {
        var sb = new StringBuilder("category,file,converter,ok,millis,bytes,pages,error\n");
        foreach (FileRow f in files)
        {
            sb.AppendLine(string.Join(',', f.Category, f.File, f.Converter, f.Ok ? "1" : "0", f.Millis.ToString("0", CultureInfo.InvariantCulture), f.Bytes, f.Pages, f.Error.Replace(',', ';').Replace('\n', ' ')));
        }

        return sb.ToString();
    }
}
