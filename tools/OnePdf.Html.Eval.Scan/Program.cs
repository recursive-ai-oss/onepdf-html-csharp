using OneImage;
using OneImage.Codecs.Jpeg;
using OneImage.Pdf;
using OnePdf.Html.Ocr;
using OnePdf.Layout;
using OnePdf.Text;

namespace OnePdf.Html.Eval.Scan;

internal static class Program
{
    private const string Usage = @"OnePdf.Html.Eval.Scan: the image-only and broken-text-layer set, and the recognised text scored on it.

  make    --eval <testdata/eval dir> [--dpi 200]
          Writes <eval>/scan/*.pdf (image-only pages and pages with a wrong character map), their truth texts and scan.csv.
  score   --eval <testdata/eval dir> [--ocr auto|always|never] [--mode semantic|fixed|both] [--only <script>] [--ocr-lang <tags>] [--out <results.md>]
          Converts each file in-process and scores the text against the truth, per script, in each mode.
  detect  --files <dir or pdf> [--pages <n>]
          Lists, for the first pages of each PDF, the verdict the text-layer rules give, and counts the pages that would be recognised.";

    private static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            Console.Error.WriteLine(Usage);
            return 2;
        }

        var opt = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 1; i < args.Length; i++)
        {
            if (args[i].StartsWith("--", StringComparison.Ordinal) && i + 1 < args.Length)
            {
                opt[args[i]] = args[++i];
            }
        }

        try
        {
            return args[0] switch
            {
                "make" => Make.Run(opt),
                "score" => Score.Run(opt),
                "detect" => Detect.Run(opt),
                "sizes" => Sizes.Run(opt),
                "dump" => Dump.Run(opt),
                _ => Fail(),
            };
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or ArgumentException or FormatException)
        {
            Console.Error.WriteLine("error: " + e.Message);
            return 1;
        }

        static int Fail()
        {
            Console.Error.WriteLine(Usage);
            return 2;
        }
    }
}

/// <summary>One file of the set.</summary>
internal sealed record SetEntry(string Script, string Lang, string Kind, string File, string Truth, string Source);

internal static class Make
{
    private sealed record Src(string Name, string Script, string Lang, string Pdf);

    internal static int Run(Dictionary<string, string> opt)
    {
        string eval = opt.TryGetValue("--eval", out string? e) ? e : throw new ArgumentException("--eval is required");
        int dpi = opt.TryGetValue("--dpi", out string? d) ? int.Parse(d, CultureInfo.InvariantCulture) : 200;
        string dir = Path.Combine(eval, "scan");
        Directory.CreateDirectory(dir);
        string tmp = Path.Combine(dir, ".tmp");
        Directory.CreateDirectory(tmp);

        var sources = new List<Src>();
        foreach (string n in new[] { "article", "lists", "tables", "columns", "footnotes", "report", "figures", "continued-table" })
        {
            sources.Add(new Src(n, "latin", "en", Path.Combine(eval, "semantic", n + ".pdf")));
        }

        foreach ((string n, string lang, string script, string[] paras) in GeneratedLanguages())
        {
            string p = Path.Combine(tmp, n + ".pdf");
            WriteLanguageDoc(p, n, lang, paras);
            sources.Add(new Src(n, script, lang, p));
        }

        foreach (string n in new[] { "chrome-single-column-en", "tex-article", "old-02-gov714612", "report-02-gov840034" })
        {
            sources.Add(new Src(n, "latin", "en", Path.Combine(eval, "files", n + ".pdf")));
        }

        sources.Add(new Src("chrome-cjk-ja", "cjk", "ja", Path.Combine(eval, "files", "chrome-cjk-ja.pdf")));
        sources.Add(new Src("chrome-cjk-ja-vertical", "cjk", "ja", Path.Combine(eval, "files", "chrome-cjk-ja-vertical.pdf")));
        sources.Add(new Src("chrome-cjk-ko", "cjk", "ko", Path.Combine(eval, "files", "chrome-cjk-ko.pdf")));
        sources.Add(new Src("cjk-03-zen17338282", "cjk", "zh", Path.Combine(eval, "files", "cjk-03-zen17338282.pdf")));
        sources.Add(new Src("chrome-rtl-arabic", "rtl", "ar", Path.Combine(eval, "files", "chrome-rtl-arabic.pdf")));
        sources.Add(new Src("chrome-rtl-hebrew", "rtl", "he", Path.Combine(eval, "files", "chrome-rtl-hebrew.pdf")));
        sources.Add(new Src("rtl-06-zen21756935", "rtl", "ar", Path.Combine(eval, "files", "rtl-06-zen21756935.pdf")));

        var entries = new List<SetEntry>();
        foreach (Src s in sources)
        {
            using PdfDocument doc = PdfDocument.Open(s.Pdf);
            string truth = doc.Pages[0].ExtractText().Text.Trim();
            if (truth.Length < 20)
            {
                Console.WriteLine($"skip {s.Name}: no text on page 1");
                continue;
            }

            string name = "scan-" + s.Name;
            File.WriteAllText(Path.Combine(dir, name + ".truth.txt"), truth + "\n", new UTF8Encoding(false));
            WriteScan(s.Pdf, Path.Combine(dir, name + ".pdf"), dpi);
            entries.Add(new SetEntry(s.Script, s.Lang, "scan", name + ".pdf", name + ".truth.txt", s.Name));
            Console.WriteLine($"{name}: {truth.Length} characters of truth");
        }

        // Pages whose character map is wrong: the text is drawn right but extracts as something else.
        foreach ((string kind, string src) in new[] { ("scrambled", "article"), ("scrambled", "report"), ("private-use", "article"), ("private-use", "lists"), ("no-map", "article"), ("no-map", "report") })
        {
            string from = Path.Combine(eval, "semantic", src + ".pdf");
            string name = $"broken-{kind}-{src}";
            string truthName = "scan-" + src + ".truth.txt";
            Break(from, Path.Combine(dir, name + ".pdf"), kind);
            using PdfDocument d2 = PdfDocument.Open(Path.Combine(dir, name + ".pdf"));
            string got = d2.Pages[0].ExtractText().Text.Replace('\n', ' ');
            Console.WriteLine($"{name}: layer reads \"{(got.Length > 60 ? got[..60] : got)}\"");
            entries.Add(new SetEntry("latin", "en", "broken-" + kind, name + ".pdf", truthName, src));
        }

        var csv = new StringBuilder("script,lang,kind,file,truth,source\n");
        foreach (SetEntry en in entries)
        {
            csv.Append(CultureInfo.InvariantCulture, $"{en.Script},{en.Lang},{en.Kind},{en.File},{en.Truth},{en.Source}\n");
        }

        File.WriteAllText(Path.Combine(dir, "scan.csv"), csv.ToString(), new UTF8Encoding(false));
        Directory.Delete(tmp, true);
        return 0;
    }

    private static IEnumerable<(string Name, string Lang, string Script, string[] Paras)> GeneratedLanguages()
    {
        yield return ("greek-article", "el", "greek",
        [
            "Το λιμάνι",
            "Οι παλίρροιες του λιμανιού ακολουθούν το φεγγάρι, και οι παλιοί πλοηγοί κρατούσαν δικούς τους πίνακες για την πλημμυρίδα και την άμπωτη.",
            "Κάθε άνοιξη ο οπωρώνας πίσω από τον μύλο ρίχνει τα άνθη του στο νερό, και τα παιδιά κάνουν αγώνες με χάρτινες βάρκες.",
            "Το καθολικό δείχνει ένα μικρό πλεόνασμα το τρίτο τρίμηνο, κυρίως από επισκευές που αναβλήθηκαν.",
        ]);
        yield return ("cyrillic-article", "ru", "cyrillic",
        [
            "Гавань",
            "Приливы в гавани следуют за луной, а старые лоцманы вели собственные таблицы высокой и низкой воды.",
            "Каждую весну сад за мельницей роняет цвет на воду, и дети пускают по ней бумажные кораблики.",
            "Книга учёта показывает небольшой излишек в третьем квартале, в основном из-за отложенных ремонтов.",
        ]);
    }

    private static void WriteLanguageDoc(string path, string name, string lang, string[] paras)
    {
        LayoutDocument.Compose(doc =>
        {
            doc.Title(name).Language(lang);
            doc.Page(page =>
            {
                page.Size(PageSize.A5);
                page.Margin(36);
                page.Content().Column(col =>
                {
                    col.Spacing(8);
                    col.Item().Heading(1).Text(paras[0]).FontSize(20).Bold();
                    for (int i = 1; i < paras.Length; i++)
                    {
                        col.Item().Text(paras[i]).FontSize(10);
                    }
                });
            });
        }).Save(path);
    }

    /// <summary>Draws page 1 as a grey JPEG and writes a PDF of that picture alone.</summary>
    private static void WriteScan(string source, string target, int dpi)
    {
        double w, h;
        using (PdfDocument doc = PdfDocument.Open(source))
        {
            PdfPageSize size = doc.Pages[0].GetDisplaySize();
            w = size.Width;
            h = size.Height;
        }

        var load = new LoadOptions { Configuration = new ImageConfiguration().Add(new PdfFormat(new PdfRenderOptions { Dpi = dpi, FirstPage = 0, PageCount = 1 })) };
        OneImage.Image page = OneImage.Image.Load(source, load);
        OneImage.Image grey = page.ConvertTo(PixelFormat.Gray8);
        using var jpg = new MemoryStream();
        grey.Save(jpg, JpegFormat.Instance, new SaveOptions { EncoderOptions = new JpegEncoderOptions { Quality = 70 } });
        byte[] image = jpg.ToArray();
        File.WriteAllBytes(target, ImageOnlyPdf(image, grey.Width, grey.Height, w, h));
    }

    internal static byte[] ImageOnlyPdf(byte[] jpeg, int pw, int ph, double w, double h)
    {
        var ms = new MemoryStream();
        var offsets = new List<long>();
        void Text(string s) => ms.Write(Encoding.Latin1.GetBytes(s));
        void Begin() { offsets.Add(ms.Position); }
        string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        Text("%PDF-1.4\n%\u00E2\u00E3\u00CF\u00D3\n");
        Begin();
        Text("1 0 obj\n<</Type/Catalog/Pages 2 0 R>>\nendobj\n");
        Begin();
        Text("2 0 obj\n<</Type/Pages/Kids[3 0 R]/Count 1>>\nendobj\n");
        Begin();
        Text($"3 0 obj\n<</Type/Page/Parent 2 0 R/MediaBox[0 0 {F(w)} {F(h)}]/Resources<</XObject<</Im0 4 0 R>>>>/Contents 5 0 R>>\nendobj\n");
        Begin();
        Text($"4 0 obj\n<</Type/XObject/Subtype/Image/Width {pw}/Height {ph}/ColorSpace/DeviceGray/BitsPerComponent 8/Filter/DCTDecode/Length {jpeg.Length}>>\nstream\n");
        ms.Write(jpeg);
        Text("\nendstream\nendobj\n");
        string content = $"q {F(w)} 0 0 {F(h)} 0 0 cm /Im0 Do Q\n";
        Begin();
        Text($"5 0 obj\n<</Length {content.Length}>>\nstream\n{content}endstream\nendobj\n");
        long xref = ms.Position;
        Text($"xref\n0 6\n0000000000 65535 f \n");
        foreach (long o in offsets)
        {
            Text(o.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
        }

        Text($"trailer\n<</Size 6/Root 1 0 R>>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }

    /// <summary>Gives every font of the document a character map that is wrong, or none.</summary>
    private static void Break(string source, string target, string kind)
    {
        using PdfDocument doc = PdfDocument.Open(source, new PdfOpenOptions { AllowEditing = true });
        var seen = new HashSet<PdfDictionary>();
        foreach (PdfPage page in doc.Pages)
        {
            PdfDictionary? fonts = page.Resources.GetDictionary("Font");
            if (fonts is null)
            {
                continue;
            }

            foreach (string key in fonts.Keys.ToList())
            {
                PdfDictionary? font = fonts.GetDictionary(key);
                if (font is null || !seen.Add(font))
                {
                    continue;
                }

                if (kind == "no-map")
                {
                    font.RemoveEntry("ToUnicode");
                    continue;
                }

                var entries = new Dictionary<int, string>();
                for (int code = 1; code < 1200; code++)
                {
                    entries[code] = kind == "private-use" ? char.ConvertFromUtf32(0xE000 + code) : ((char)('a' + ((code * 7) + 3) % 26)).ToString();
                }

                doc.SetToUnicode(font, entries, overrideExisting: true);
            }
        }

        doc.Save(target);
    }
}
