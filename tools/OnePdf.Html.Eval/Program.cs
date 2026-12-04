using OnePdf;

namespace OnePdf.Html.Eval;

internal static class Program
{
    private const string Usage = @"OnePdf.Html.Eval: measures PDF to HTML converters against the bar (see README.md).

  fixed     --set <fixed.csv> [--files <dir>] --converter <onepdf-html> [--pdf2htmlex <exe>] [--dropin name=folder] [--competitor name=exe|args]
            Renders each page in headless Chrome and compares it with the PDF renderer's picture; also text error, size and time.
  semantic  --set <semantic.csv> --converter <onepdf-html> [--dropin name=folder] [--pdf2htmlex <exe>] [--tagged]
            Scores the HTML's structure and reading order against the truth trees.
  untag     --set <folder> --out <folder>
            Copies the PDFs of a folder with their tags removed.
  items     --set <file.pdf|truth.json>
            Prints the structure items of a PDF's tags or of a truth file.
  gen       --out <dir> [--set heldout|refusals|rotated]
            Writes the generated tagged test documents with their truth trees (and checks the tags written against the construction);
            with --set refusals, the small untagged pages the table refusal and join tests read; with --set rotated,
            the generated tables turned (page /Rotate 90, 180, 270) or drawn sideways on an upright page.

common: --results <dir> --work <dir> --chrome <exe> --dpi 96 --timeout 300 --only <text|category> --limit <n>
        --converter-args ""{in} -o {outfile} --mode {mode}""  --page-selector ""[data-page-no], .pf""";

    private static int Main(string[] args)
    {
        Options? o = Options.Parse(args, out string error);
        if (o is null)
        {
            Console.Error.WriteLine((error.Length > 0 ? "error: " + error + "\n\n" : "") + Usage);
            return 2;
        }

        try
        {
            switch (o.Command)
            {
                case "fixed":
                    return Needs(o) ?? FixedRun.Run(o);
                case "semantic":
                    return Needs(o) ?? SemanticRun.Run(o);
                case "gen":
                    return Generate(o);
                case "untag":
                    return Untag(o);
                case "items":
                    return Items(o);
                default:
                    Console.Error.WriteLine(Usage);
                    return 2;
            }
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or ArgumentException or FormatException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine("error: " + e.Message);
            return 1;
        }
    }

    private static int? Needs(Options o)
    {
        if (o.Set.Length == 0 || o.Converters.Count == 0)
        {
            Console.Error.WriteLine("error: --set and at least one of --converter, --pdf2htmlex, --dropin, --competitor are required\n\n" + Usage);
            return 2;
        }

        return null;
    }

    // Writes copies of the PDFs of a folder with their tags removed, the input the semantic run gives a converter, to look at one case quickly.
    private static int Untag(Options o)
    {
        string target = o.OutDir ?? "untagged";
        Directory.CreateDirectory(target);
        foreach (string pdf in Directory.GetFiles(o.Set, "*.pdf"))
        {
            SemanticRun.Untag(pdf, Path.Combine(target, Path.GetFileName(pdf)));
        }

        return 0;
    }

    // Prints the structure items read from a PDF's tags (or from a truth file), to see what a file's truth is made of.
    private static int Items(Options o)
    {
        Node? root = o.Set.EndsWith(".json", StringComparison.Ordinal) ? Node.LoadTruth(o.Set) : TagTruth.FromPdf(o.Set);
        if (root is null)
        {
            Console.WriteLine("no structure tree");
            return 1;
        }

        foreach (Item i in Structure.Items(root))
        {
            Console.WriteLine($"{i.Kind} [{i.Attrs}] {(i.Text.Length > 70 ? i.Text[..70] + "..." : i.Text)}");
        }

        return 0;
    }

    private static int Generate(Options o)
    {
        if (o.Set == "refusals")
        {
            RefusalGen.Write(o.OutDir ?? "refusals");
            return 0;
        }

        if (o.Set == "rotated")
        {
            RotatedGen.Write(o.OutDir ?? "rotated");
            return 0;
        }

        string dir = o.OutDir ?? "semantic";
        Directory.CreateDirectory(dir);
        bool ok = true;
        // EVAL_ONLY keeps the documents whose name starts with it (the held-out set holds fonts-dependent ones that not every machine can rebuild).
        string only = Environment.GetEnvironmentVariable("EVAL_ONLY") ?? string.Empty;
        foreach (GenDoc d in (o.Set == "heldout" ? HeldOutGen.Documents() : SemanticGen.Documents()).Where(x => x.Name.StartsWith(only, StringComparison.Ordinal)))
        {
            string pdf = Path.Combine(dir, d.Name + ".pdf");
            SemanticGen.WritePdf(d, pdf);
            SemanticGen.WriteTruth(Path.Combine(dir, d.Name + ".truth.json"), d, SemanticGen.Truth(d));
            using PdfDocument doc = PdfDocument.Open(pdf);
            (double f1, string detail) = SemanticGen.Check(d, pdf);
            Console.WriteLine($"{d.Name}: {doc.Pages.Count} page(s); tags read back vs construction F1 {f1:0.000} [{detail}] (matched/truth/found)");
            ok &= f1 >= 0.999 || !d.TagCheck;
        }

        return ok ? 0 : 1;
    }
}
