namespace OnePdf.Html.Eval;

/// <summary>
/// A second, separate set of table documents that is never used to tune the detector. It varies what the first set holds fixed: the generator seed, the
/// font family and size, the number of columns and rows, the padding, the rule weight and colour, the language and direction (Latin, Cyrillic, Arabic,
/// Japanese), the number format, and which cells are spanned. Everything is drawn from a fixed seed, so the files are reproducible.
/// </summary>
internal static class HeldOutGen
{
    /// <summary>A small deterministic generator, so the set does not depend on the runtime's random implementation.</summary>
    private sealed class Rng(ulong seed)
    {
        private ulong _s = seed * 0x9E3779B97F4A7C15UL + 0x1234567UL;

        internal int Next(int n)
        {
            _s ^= _s << 13;
            _s ^= _s >> 7;
            _s ^= _s << 17;
            return (int)((_s >> 11) % (ulong)n);
        }

        internal int Between(int lo, int hi) => lo + Next(hi - lo + 1);

        internal T Pick<T>(T[] items) => items[Next(items.Length)];
    }

    private sealed record Lang(string Code, bool Rtl, string? Family, string[] Fonts, string[] Heads, string[] Names, string Title, string Intro, string Note, string Decimal, string Group);

    /// <summary>Where the Noto Naskh Arabic files are (EVAL_NOTO_DIR) and the Noto Sans JP file (EVAL_JP_FONT); the PDFs embed subsets, so the fonts are only needed to regenerate them.</summary>
    private static readonly string Noto = Path.Combine(Environment.GetEnvironmentVariable("EVAL_NOTO_DIR") ?? "/usr/share/fonts/truetype/noto", "");

    private static readonly string JpFont = Environment.GetEnvironmentVariable("EVAL_JP_FONT") ?? "NotoSansJP-Regular.otf";

    private static readonly Lang[] Languages =
    [
        new("en", false, null, [], ["Region", "Sales", "Orders", "Returns", "Margin", "Stock", "Target"],
            ["Ashford", "Brenton", "Calder", "Dalton", "Elmwood", "Farnley", "Grafton", "Hadley", "Irwell", "Jarrow", "Kendal", "Linton", "Marden", "Netley"],
            "Quarterly results", "The figures below come from the ledgers of the quarter.", "All amounts are in thousands.", ".", ","),
        new("de", false, "Serif", [], ["Bezirk", "Umsatz", "Aufträge", "Retouren", "Marge", "Bestand", "Soll"],
            ["Aachen", "Bamberg", "Coburg", "Detmold", "Erfurt", "Fulda", "Gotha", "Hameln", "Ilmenau", "Jena", "Kassel", "Lindau", "Mainz", "Neuss"],
            "Quartalsergebnis", "Die folgenden Zahlen stammen aus den Büchern des Quartals.", "Alle Beträge in Tausend.", ",", "."),
        new("ru", false, "Mono", [], ["Район", "Продажи", "Заказы", "Возвраты", "Маржа", "Запас", "План"],
            ["Архангельск", "Брянск", "Владимир", "Вологда", "Грозный", "Дубна", "Ейск", "Иваново", "Казань", "Липецк", "Мурманск", "Нальчик", "Омск", "Пермь"],
            "Итоги квартала", "Цифры ниже взяты из книг учёта за квартал.", "Суммы указаны в тысячах.", ",", " "),
        new("ar", true, "Naskh", [Noto + "NotoNaskhArabic-Regular.ttf", Noto + "NotoNaskhArabic-Bold.ttf"], ["المنطقة", "المبيعات", "الطلبات", "المرتجعات", "الهامش", "المخزون", "الهدف"],
            ["القاهرة", "الإسكندرية", "الجيزة", "أسوان", "الأقصر", "طنطا", "دمياط", "السويس", "بورسعيد", "الفيوم", "المنيا", "سوهاج", "قنا", "أسيوط"],
            "نتائج الربع", "الأرقام التالية مأخوذة من دفاتر الربع.", "المبالغ بالآلاف.", ".", ","),
        new("ja", false, "JP", [JpFont], ["地域", "売上", "注文", "返品", "利益率", "在庫", "目標"],
            ["札幌", "仙台", "東京", "横浜", "名古屋", "京都", "大阪", "神戸", "広島", "高松", "福岡", "長崎", "熊本", "那覇"],
            "四半期の結果", "以下の数字は四半期の帳簿から取ったものです。", "金額は千円単位です。", ".", ","),
    ];

    private static readonly TableLook[] Looks = [TableLook.Full, TableLook.None, TableLook.HeaderRule, TableLook.Zebra, TableLook.RowRules];

    private static string Num(Rng r, Lang l, int width)
    {
        int whole = r.Between(1, (int)Math.Pow(10, width) - 1);
        string grouped = whole.ToString("N0", CultureInfo.InvariantCulture).Replace(",", l.Group, StringComparison.Ordinal);
        return r.Next(3) == 0 ? grouped + l.Decimal + r.Next(10).ToString(CultureInfo.InvariantCulture) : grouped;
    }

    private static TableBlock MakeTable(Rng r, Lang l, TableLook look, int rows, int cols, bool spanned, bool repeat, bool boldHeader)
    {
        string[] heads = l.Heads;
        var head = new List<Cell[]>();
        var first = new List<Cell>();
        if (spanned && cols >= 4)
        {
            // A group header over the last columns, and a first column that spans both header rows.
            first.Add(new Cell(heads[0], RowSpan: 2, Header: true));
            first.Add(new Cell(heads[1], ColSpan: cols - 1, Header: true));
            head.Add([.. first]);
            var second = new List<Cell>();
            for (int c = 1; c < cols; c++)
            {
                second.Add(new Cell(heads[c % heads.Length] + (c > heads.Length - 1 ? " " + c.ToString(CultureInfo.InvariantCulture) : ""), Header: true, Right: true));
            }

            head.Add([.. second]);
        }
        else
        {
            for (int c = 0; c < cols; c++)
            {
                first.Add(new Cell(heads[c % heads.Length] + (c > heads.Length - 1 ? " " + c.ToString(CultureInfo.InvariantCulture) : ""), Header: true, Right: c > 0));
            }

            head.Add([.. first]);
        }

        var body = new List<Cell[]>();
        int offset = r.Next(l.Names.Length);
        for (int i = 0; i < rows; i++)
        {
            var row = new List<Cell> { new(l.Names[(i + offset) % l.Names.Length] + (i >= l.Names.Length ? " " + (i / l.Names.Length + 1).ToString(CultureInfo.InvariantCulture) : "")) };
            for (int c = 1; c < cols; c++)
            {
                row.Add(new Cell(Num(r, l, 2 + c % 3), Right: true));
            }

            body.Add([.. row]);
        }

        var widths = new double[cols];
        widths[0] = r.Between(2, 3);
        for (int c = 1; c < cols; c++)
        {
            widths[c] = r.Between(1, 2);
        }

        double padding = r.Pick(new double[] { 2, 3, 4, 6, 8 });
        double size = r.Pick(new double[] { 8, 9, 10, 11, 12 });
        double border = look == TableLook.Full ? r.Pick(new[] { 0.25, 0.5, 1.0, 1.5 }) : 0.5;
        return new TableBlock([.. head], [.. body], new TableStyle(look, widths, repeat, boldHeader, padding, size, border, r.Next(2) == 0));
    }

    private static GenDoc Make(string name, Lang l, params Block[] blocks) =>
        new(name, l.Title, blocks, A4: true, TagCheck: !l.Rtl && !name.StartsWith("hn-", StringComparison.Ordinal), Lang: l.Code, Rtl: l.Rtl, Family: l.Family, FontFiles: l.Fonts.Length == 0 ? null : l.Fonts);

    internal static List<GenDoc> Documents()
    {
        var docs = new List<GenDoc>();
        ulong seed = 9100;

        // One table per language and look, with sizes, spacing and spans drawn from the seed.
        foreach (Lang l in Languages)
        {
            foreach (TableLook look in Looks)
            {
                seed++;
                var r = new Rng(seed);
                int cols = r.Between(3, 7);
                int rows = r.Between(4, 14);
                bool spanned = r.Next(3) == 0;
                bool bold = look != TableLook.HeaderRule || r.Next(2) == 0;
                string name = $"h-{l.Code}-{look.ToString().ToLowerInvariant()}";
                docs.Add(Make(name, l,
                    new HeadingBlock(1, l.Title),
                    new ParagraphBlock([new Run(l.Intro)]),
                    MakeTable(r, l, look, rows, cols, spanned, true, bold),
                    new ParagraphBlock([new Run(l.Note)])));
            }
        }

        // Tables continued over pages, with and without the header repeated, long enough for two or three pages.
        string[] contLangs = ["en", "de", "ru", "ar", "ja", "en"];
        TableLook[] contLooks = [TableLook.Full, TableLook.None, TableLook.HeaderRule, TableLook.Zebra, TableLook.RowRules, TableLook.None];
        for (int k = 0; k < contLangs.Length; k++)
        {
            seed++;
            Lang l = Languages.First(x => x.Code == contLangs[k]);
            var r = new Rng(seed);
            bool repeat = k % 2 == 0;
            docs.Add(new GenDoc($"h-cont-{l.Code}-{contLooks[k].ToString().ToLowerInvariant()}-{(repeat ? "head" : "once")}", l.Title,
                [new HeadingBlock(1, l.Title), MakeTable(r, l, contLooks[k], r.Between(70, 110), r.Between(3, 5), false, repeat, true)],
                Lang: l.Code, Rtl: l.Rtl, Family: l.Family, FontFiles: l.Fonts.Length == 0 ? null : l.Fonts, TagCheck: false));
        }

        // A table next to a paragraph of the same language.
        foreach (string code in new[] { "en", "ru", "ar" })
        {
            seed++;
            Lang l = Languages.First(x => x.Code == code);
            var r = new Rng(seed);
            docs.Add(Make($"h-beside-{code}", l,
                new HeadingBlock(1, l.Title),
                new BesideBlock([new ParagraphBlock([new Run(string.Join(' ', Enumerable.Repeat(l.Intro + " " + l.Note, 3)))])],
                    [MakeTable(r, l, r.Pick([TableLook.None, TableLook.Full]), 5, 3, false, true, true)]),
                new ParagraphBlock([new Run(l.Note)])));
        }

        // Layouts that look like tables and are not: label and value lines, contents lines, running text in columns.
        foreach (Lang l in Languages)
        {
            seed++;
            var r = new Rng(seed);
            string[][] pairs = [.. Enumerable.Range(0, r.Between(4, 7)).Select(i => new[] { l.Heads[i % l.Heads.Length] + (l.Code == "ja" ? "：" : ":"), l.Names[(i + 3) % l.Names.Length] })];
            string[][] toc = [.. Enumerable.Range(0, r.Between(5, 9)).Select(i => new[] { l.Names[i % l.Names.Length] + " " + l.Heads[i % l.Heads.Length], (i * 7 + 3).ToString(CultureInfo.InvariantCulture) })];
            docs.Add(Make($"hn-{l.Code}-keyvalue", l, new HeadingBlock(1, l.Title), new KeyValueBlock(pairs), new ParagraphBlock([new Run(l.Note)])));
            docs.Add(Make($"hn-{l.Code}-toc", l, new HeadingBlock(1, l.Title), new TocBlock(toc), new ParagraphBlock([new Run(l.Intro)])));
        }

        // A table that a page break leaves with a single row on the last page, with and without the header repeated above it.
        (string Code, TableLook Look, bool Repeat)[] lone = [("en", TableLook.None, false), ("en", TableLook.Full, false), ("de", TableLook.HeaderRule, false), ("ru", TableLook.Zebra, false), ("en", TableLook.RowRules, true)];
        foreach ((string code, TableLook look, bool repeat) in lone)
        {
            seed++;
            Lang l = Languages.First(x => x.Code == code);
            docs.Add(LoneRowDocument($"h-cont-{l.Code}-{look.ToString().ToLowerInvariant()}-lonerow{(repeat ? "-head" : string.Empty)}", l, look, repeat, seed));
        }

        AddStructureDocuments(docs, ref seed);
        return docs;
    }

    private static readonly string[] Sentences =
    [
        "The committee reviewed the proposal at its spring meeting and asked for a revised budget.",
        "Local agencies reported that demand for the service had grown steadily over the last three years.",
        "A short survey of residents showed that most of them used the route at least once a week.",
        "Funding for the first year came from a grant, and the remainder was raised by the partner organisations.",
        "Staff members were trained in the new procedures before the pilot began in the autumn.",
        "The results were compared with those of earlier studies, which had used a smaller sample.",
        "Several problems appeared during the first months, most of them caused by delays in delivery.",
        "The final report sets out what was learned and what the next steps should be.",
    ];

    /// <summary>A paragraph of running text, long enough to fill several lines, drawn from the seed.</summary>
    private static ParagraphBlock Prose(Rng r, int sentences) =>
        new([new Run(string.Join(' ', Enumerable.Range(0, sentences).Select(_ => r.Pick(Sentences))))]);

    /// <summary>
    /// Pages for the structure rules of untagged pages: a headline bullet set larger than the detail bullets under it, arrow bullets, a caption under a picture
    /// inside two columns of text, and a picture that repeats in the header of every page.
    /// </summary>
    private static void AddStructureDocuments(List<GenDoc> docs, ref ulong seed)
    {
        Lang en = Languages.First(x => x.Code == "en");
        foreach (string bullet in new[] { "\u2022", "\u00B7" })
        {
            seed++;
            var r = new Rng(seed);
            ListBlock nested = new(false,
            [
                new Entry("Data sharing is mature", new ListBlock(false, [new Entry("Thanks to data management policies"), new Entry("Most journals now ask for a statement")])),
                new Entry("Code is the weak link", new ListBlock(false, [new Entry("Only a share of the code is shared")])),
                new Entry("Preprints are climbing fast", new ListBlock(false, [new Entry("Up from a small start years ago"), new Entry("Now a fifth of all submissions")])),
            ]);
            docs.Add(new GenDoc(bullet == "\u2022" ? "hs-nested-sizes-round" : "hs-nested-sizes-dot", en.Title, [new HeadingBlock(1, en.Title), Prose(r, 6), new SizedListBlock(nested, 10, 10, bullet, true), Prose(r, 4)], A4: true, TagCheck: false));
        }

        foreach (string arrow in new[] { "\u2192" })
        {
            seed++;
            var r = new Rng(seed);
            int offset = (int)(seed % (ulong)Sentences.Length);
            ListBlock flat = new(false, [.. Enumerable.Range(0, 5).Select(i => new Entry(Sentences[(i + offset) % Sentences.Length]))]);
            docs.Add(new GenDoc("hs-arrow-bullets-right", en.Title, [new HeadingBlock(1, en.Title), Prose(r, 5), new SizedListBlock(flat, 10, 10, arrow, false), Prose(r, 3)], A4: true, TagCheck: false));
        }

        seed++;
        {
            var r = new Rng(seed);
            docs.Add(new GenDoc("hs-caption-two-columns", en.Title,
            [
                new HeadingBlock(1, en.Title),
                Prose(r, 4),
                new ColumnsBlock(
                [
                    [Prose(r, 8)],
                    [new FigureBlock("A chart of the weekly ridership", 3), new CaptionBlock("Figure 1. Weekly ridership by route, measured at the three main stops over the first year of the service.")],
                ]),
                Prose(r, 4),
            ], A4: true, TagCheck: false));
        }

        seed++;
        {
            var r = new Rng(seed);
            var blocks = new List<Block> { new HeadingBlock(1, en.Title) };
            for (int i = 0; i < 34; i++)
            {
                blocks.Add(Prose(r, r.Between(5, 8)));
            }

            docs.Add(new GenDoc("hs-letterhead", en.Title, [.. blocks], A4: true, Letterhead: true));
        }
    }

    /// <summary>
    /// A table of the given look with as many rows as leave exactly one body row on the last page: found by laying the table out with 20, 21, ... rows and
    /// counting the baselines the last page carries (the one row, and the header when it repeats).
    /// </summary>
    private static GenDoc LoneRowDocument(string name, Lang l, TableLook look, bool repeat, ulong seed)
    {
        string probe = Path.Combine(Path.GetTempPath(), "onepdf-lonerow-" + Guid.NewGuid().ToString("N") + ".pdf");
        try
        {
            for (int rows = 20; rows <= 200; rows++)
            {
                var r = new Rng(seed);
                var d = new GenDoc(name, l.Title, [new HeadingBlock(1, l.Title), MakeTable(r, l, look, rows, 4, false, repeat, true)], A4: true, Lang: l.Code, Rtl: l.Rtl, Family: l.Family,
                    FontFiles: l.Fonts.Length == 0 ? null : l.Fonts, TagCheck: false);
                SemanticGen.WritePdf(d, probe);
                using PdfDocument doc = PdfDocument.Open(probe);
                if (doc.Pages.Count < 2)
                {
                    continue;
                }

                int lines = doc.Pages[doc.Pages.Count - 1].ExtractText().Words.Select(static w => (int)Math.Round(w.Bounds.Bottom)).Distinct().Count();
                if (lines == (repeat ? 2 : 1))
                {
                    return d;
                }
            }

            throw new InvalidOperationException("no row count leaves a single row on the last page for " + name);
        }
        finally
        {
            File.Delete(probe);
        }
    }
}
