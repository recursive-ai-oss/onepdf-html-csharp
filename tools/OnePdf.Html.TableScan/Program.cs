using OnePdf;
using OnePdf.Html;

namespace OnePdf.Html.TableScan;

// Lists the tables found on each page, one row per table, sorted by file, page and position, so two runs of the same build give the same bytes.
//
//   OnePdf.Html.TableScan (--dir <folder> | --list <file with one path per line>) [--out tables.csv] [--pages-per-file 12] [--jobs 4] [--dump name.pdf:page]
//
// Columns: file, page (1-based), rows, columns, ruled, header rows, bounds (left bottom right top, points), share of the page's words inside the table,
// and the first cells' text. Files that cannot be opened are listed with page 0 and the reason.
internal static class Program
{
    private static int Main(string[] args)
    {
        string? dir = null, list = null, dump = null;
        string outPath = "tables.csv";
        int perFile = 12, jobs = 4;
        for (int i = 0; i < args.Length; i++)
        {
            string Value() => i + 1 < args.Length ? args[++i] : throw new ArgumentException(args[i] + " needs a value");
            switch (args[i])
            {
                case "--dir": dir = Value(); break;
                case "--list": list = Value(); break;
                case "--dump": dump = Value(); break;
                case "--out": outPath = Value(); break;
                case "--pages-per-file": perFile = int.Parse(Value(), CultureInfo.InvariantCulture); break;
                case "--jobs": jobs = int.Parse(Value(), CultureInfo.InvariantCulture); break;
                default: Console.Error.WriteLine("unknown option " + args[i]); return 2;
            }
        }

        if ((dir is null) == (list is null))
        {
            Console.Error.WriteLine("usage: OnePdf.Html.TableScan (--dir <folder> | --list <file>) [--out file.csv] [--pages-per-file n] [--jobs n]");
            return 2;
        }

        string[] files = dir is not null
            ? [.. Directory.EnumerateFiles(dir, "*.pdf", SearchOption.AllDirectories).Order(StringComparer.Ordinal)]
            : [.. File.ReadAllLines(list!).Where(static l => l.Trim().Length > 0).Order(StringComparer.Ordinal)];
        var rows = new List<string>[files.Length];
        int pagesSeen = 0, pagesWithTable = 0;
        Parallel.For(0, files.Length, new ParallelOptions { MaxDegreeOfParallelism = jobs }, f =>
        {
            var local = new List<string>();
            string name = Path.GetFileName(files[f]);
            try
            {
                using PdfHtmlConverter c = PdfHtmlConverter.Open(files[f], new PdfHtmlOptions());
                int n = Math.Min(c.PageCount, perFile);
                for (int p = 0; p < n; p++)
                {
                    PdfHtmlPageAnalysis a = c.Analyze(p);
                    Interlocked.Increment(ref pagesSeen);
                    if (a.Tables.Count > 0)
                    {
                        Interlocked.Increment(ref pagesWithTable);
                    }

                    int words = Math.Max(1, a.Text.Blocks.Sum(static b => b.Lines.Sum(static l => l.Words.Count)));
                    foreach (PdfHtmlTable t in a.Tables)
                    {
                        if (dump == name + ":" + (p + 1).ToString(CultureInfo.InvariantCulture))
                        {
                            Console.WriteLine($"-- {name} page {p + 1}: {t.RowCount} x {t.ColumnCount}, {t.HeaderRowCount} header rows, bounds {t.Bounds.Left:0} {t.Bounds.Bottom:0} {t.Bounds.Right:0} {t.Bounds.Top:0}");
                            foreach (PdfHtmlTableCell cell in t.Cells)
                            {
                                Console.WriteLine($"   r{cell.Row} c{cell.Column} {cell.RowSpan}x{cell.ColumnSpan}: {cell.Text}");
                            }
                        }

                        int inside = 0;
                        foreach (PdfHtmlTableCell cell in t.Cells)
                        {
                            inside += cell.Words.Count;
                        }

                        string text = string.Join(" | ", t.Cells.Where(static x => x.Text.Length > 0).Take(6).Select(static x => x.Text));
                        if (text.Length > 90)
                        {
                            text = text[..90];
                        }

                        local.Add(string.Join(',', name, (p + 1).ToString(CultureInfo.InvariantCulture), t.RowCount, t.ColumnCount, t.IsRuled ? "ruled" : "unruled", t.HeaderRowCount,
                            string.Create(CultureInfo.InvariantCulture, $"{t.Bounds.Left:0} {t.Bounds.Bottom:0} {t.Bounds.Right:0} {t.Bounds.Top:0}"),
                            ((double)inside / words).ToString("0.00", CultureInfo.InvariantCulture), '"' + text.Replace("\"", "''", StringComparison.Ordinal).Replace('\n', ' ') + '"'));
                    }
                }
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                local.Add(name + ",0,,,,,,,\"" + e.GetType().Name + "\"");
            }

            rows[f] = local;
        });

        using var w = new StreamWriter(outPath, false, new UTF8Encoding(false)) { NewLine = "\n" };
        w.WriteLine("file,page,rows,columns,ruled,header_rows,bounds,word_share,text");
        foreach (List<string> l in rows)
        {
            foreach (string s in l)
            {
                w.WriteLine(s);
            }
        }

        Console.WriteLine($"files {files.Length}, pages {pagesSeen}, pages with a table {pagesWithTable}");
        return 0;
    }
}
