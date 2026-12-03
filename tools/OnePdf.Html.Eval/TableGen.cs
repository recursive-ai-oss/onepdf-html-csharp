namespace OnePdf.Html.Eval;

/// <summary>
/// Generated documents whose tables come in every kind a converter has to tell apart: drawn with a full grid, with no lines at all, with only a rule under
/// the header, with striped rows; with spans, several header rows and header columns; running over pages with and without a repeated header; beside
/// body text; and layouts that look like tables but are not (label and value lines, contents lines).
/// </summary>
internal static class TableGen
{
    private static Cell H(string text, int colSpan = 1, int rowSpan = 1, bool right = false) => new(text, colSpan, rowSpan, true, right);

    private static Cell D(string text, int colSpan = 1, int rowSpan = 1) => new(text, colSpan, rowSpan);

    private static Cell N(string text) => new(text, Right: true);

    private static Cell RH(string text) => new(text, Header: true);

    private static readonly string[] Towns = ["Aldbury", "Bexley", "Carrow", "Dunmore", "Eastwick", "Fenton", "Garsby", "Hollin", "Ingram", "Jesmond", "Kelby", "Lowick"];

    private static Cell[][] Plain(int n, int offset = 0)
    {
        var rows = new List<Cell[]>();
        for (int i = 0; i < n; i++)
        {
            int k = i + offset;
            rows.Add([D(Towns[i % Towns.Length]), N(((k * 37 % 90) + 10).ToString(CultureInfo.InvariantCulture)), N(((k * 953 % 9000) + 1000).ToString("N0", CultureInfo.InvariantCulture)), N((k % 2 == 0 ? "+" : "-") + (k % 9 + 1).ToString(CultureInfo.InvariantCulture) + "." + (k % 7).ToString(CultureInfo.InvariantCulture) + "%")]);
        }

        return [.. rows];
    }

    private static readonly Cell[][] Head4 = [[H("Town"), H("Visits", right: true), H("Revenue", right: true), H("Change", right: true)]];

    private static Block[] Table(string title, TableBlock table) =>
    [
        new HeadingBlock(1, title),
        new ParagraphBlock([new Run("The table below was compiled from the visit records of the year.")]),
        table,
        new ParagraphBlock([new Run("Figures are rounded to the nearest unit.")]),
    ];

    internal static List<GenDoc> Documents()
    {
        var docs = new List<GenDoc>();

        docs.Add(new GenDoc("t-ruled", "A ruled table", Table("Visits by town", new TableBlock(Head4, Plain(6), new TableStyle(TableLook.Full, [2, 1, 1, 1]))), A4: true));
        docs.Add(new GenDoc("t-unruled", "An unruled table", Table("Visits by town", new TableBlock(Head4, Plain(6), new TableStyle(TableLook.None, [2, 1, 1, 1]))), A4: true));
        docs.Add(new GenDoc("t-headrule", "A table with a rule under its header", Table("Visits by town", new TableBlock(Head4, Plain(7), new TableStyle(TableLook.HeaderRule, [2, 1, 1, 1]))), A4: true));
        docs.Add(new GenDoc("t-zebra", "A table with striped rows", Table("Visits by town", new TableBlock(Head4, Plain(8), new TableStyle(TableLook.Zebra, [2, 1, 1, 1]))), A4: true));
        docs.Add(new GenDoc("t-rowrules", "A table with a line under every row", Table("Visits by town", new TableBlock(Head4, Plain(6), new TableStyle(TableLook.RowRules, [2, 1, 1, 1]))), A4: true));

        Cell[][] spanHead = [[H("Town", rowSpan: 2), H("2023", colSpan: 2), H("2024", colSpan: 2)], [H("Visits", right: true), H("Revenue", right: true), H("Visits", right: true), H("Revenue", right: true)]];
        Cell[][] spanBody =
        [
            [D("Aldbury"), N("41"), N("3,120"), N("44"), N("3,410")],
            [D("Bexley"), N("28"), N("2,075"), N("31"), N("2,230")],
            [D("Carrow"), N("63"), N("5,990"), N("58"), N("5,512")],
            [D("Dunmore"), N("17"), N("1,306"), N("22"), N("1,874")],
        ];
        docs.Add(new GenDoc("t-multihead-ruled", "Two header rows, ruled", Table("Two years", new TableBlock(spanHead, spanBody, new TableStyle(TableLook.Full, [2, 1, 1, 1, 1]))), A4: true));
        docs.Add(new GenDoc("t-multihead-unruled", "Two header rows, unruled", Table("Two years", new TableBlock(spanHead, spanBody, new TableStyle(TableLook.None, [2, 1, 1, 1, 1]))), A4: true));
        docs.Add(new GenDoc("t-multihead-headrule", "Two header rows, rule under them", Table("Two years", new TableBlock(spanHead, spanBody, new TableStyle(TableLook.HeaderRule, [2, 1, 1, 1, 1]))), A4: true));

        Cell[][] rowSpanBody =
        [
            [D("North", rowSpan: 2), D("Aldbury"), N("41"), N("3,120")],
            [D("Bexley"), N("28"), N("2,075")],
            [D("South", rowSpan: 3), D("Carrow"), N("63"), N("5,990")],
            [D("Dunmore"), N("17"), N("1,306")],
            [D("Eastwick"), N("52"), N("4,408")],
        ];
        Cell[][] rowSpanHead = [[H("Area"), H("Town"), H("Visits", right: true), H("Revenue", right: true)]];
        docs.Add(new GenDoc("t-rowspans-ruled", "Row spans, ruled", Table("Areas", new TableBlock(rowSpanHead, rowSpanBody, new TableStyle(TableLook.Full))), A4: true));
        docs.Add(new GenDoc("t-rowspans-unruled", "Row spans, unruled", Table("Areas", new TableBlock(rowSpanHead, rowSpanBody, new TableStyle(TableLook.None))), A4: true));

        Cell[][] colSpanBody =
        [
            [D("Aldbury"), N("41"), N("3,120")],
            [D("Bexley"), N("28"), N("2,075")],
            [D("Subtotal, north", colSpan: 1), N("69"), N("5,195")],
            [D("No visits were recorded in the winter months of this year", colSpan: 3)],
            [D("Carrow"), N("63"), N("5,990")],
            [D("Dunmore"), N("17"), N("1,306")],
        ];
        Cell[][] colSpanHead = [[H("Town"), H("Visits", right: true), H("Revenue", right: true)]];
        docs.Add(new GenDoc("t-colspans-ruled", "A full-width cell, ruled", Table("Notes in the table", new TableBlock(colSpanHead, colSpanBody, new TableStyle(TableLook.Full, [2, 1, 1]))), A4: true));

        Cell[][] rowHeads =
        [
            [RH("Rainfall"), N("812"), N("790"), N("856")],
            [RH("Sunshine hours"), N("1,540"), N("1,612"), N("1,498")],
            [RH("Frost days"), N("34"), N("29"), N("41")],
            [RH("Wind, mean speed"), N("11.2"), N("10.8"), N("12.1")],
        ];
        Cell[][] rowHeadHead = [[H(""), H("2022", right: true), H("2023", right: true), H("2024", right: true)]];
        docs.Add(new GenDoc("t-rowheaders-ruled", "Header column, ruled", Table("Weather", new TableBlock(rowHeadHead, rowHeads, new TableStyle(TableLook.Full, [2, 1, 1, 1], BoldHeader: true))), A4: true, TagCheck: false));
        docs.Add(new GenDoc("t-rowheaders-unruled", "Header column, unruled", Table("Weather", new TableBlock(rowHeadHead, rowHeads, new TableStyle(TableLook.None, [2, 1, 1, 1], BoldHeader: true))), A4: true, TagCheck: false));
        docs.Add(new GenDoc("t-rowheaders-headrule", "Header column, rule under the header", Table("Weather", new TableBlock(rowHeadHead, rowHeads, new TableStyle(TableLook.HeaderRule, [2, 1, 1, 1], BoldHeader: true))), A4: true, TagCheck: false));

        // Long tables over several pages, small paper.
        docs.Add(new GenDoc("t-cont-ruled", "A ruled table over pages", [new HeadingBlock(1, "Register"), new TableBlock(Head4, Plain(80), new TableStyle(TableLook.Full, [2, 1, 1, 1]))]));
        docs.Add(new GenDoc("t-cont-unruled", "An unruled table over pages, header repeated", [new HeadingBlock(1, "Register"), new TableBlock(Head4, Plain(80), new TableStyle(TableLook.None, [2, 1, 1, 1]))]));
        docs.Add(new GenDoc("t-cont-headrule", "A table with a header rule over pages, header repeated", [new HeadingBlock(1, "Register"), new TableBlock(Head4, Plain(80), new TableStyle(TableLook.HeaderRule, [2, 1, 1, 1]))]));
        docs.Add(new GenDoc("t-cont-norepeat-ruled", "A ruled table over pages, header once", [new HeadingBlock(1, "Register"), new TableBlock(Head4, Plain(80), new TableStyle(TableLook.Full, [2, 1, 1, 1], RepeatHeader: false))], TagCheck: false));
        docs.Add(new GenDoc("t-cont-norepeat-unruled", "An unruled table over pages, header once", [new HeadingBlock(1, "Register"), new TableBlock(Head4, Plain(80), new TableStyle(TableLook.None, [2, 1, 1, 1], RepeatHeader: false))], TagCheck: false));

        docs.Add(new GenDoc("t-beside", "A table beside body text",
        [
            new HeadingBlock(1, "Harbour notes"),
            new BesideBlock(
                [new ParagraphBlock([new Run("Harbour tides follow the moon, and the old pilots kept their own tables of high and low water. Every spring the orchard behind the mill drops its blossom on the water.")])],
                [new TableBlock(Head4, Plain(5), new TableStyle(TableLook.None, [2, 1, 1, 1], Padding: 4))]),
            new ParagraphBlock([new Run("Counts were made by hand each evening and checked against the harbour office log.")]),
        ], A4: true));
        docs.Add(new GenDoc("t-beside-ruled", "A ruled table beside body text",
        [
            new HeadingBlock(1, "Harbour notes"),
            new BesideBlock(
                [new ParagraphBlock([new Run("Harbour tides follow the moon, and the old pilots kept their own tables of high and low water. Every spring the orchard behind the mill drops its blossom on the water.")])],
                [new TableBlock(Head4, Plain(5), new TableStyle(TableLook.Full, [2, 1, 1, 1], Padding: 4))]),
            new ParagraphBlock([new Run("Counts were made by hand each evening and checked against the harbour office log.")]),
        ], A4: true));

        Cell[][] wrapHead = [[H("Code"), H("Item"), H("Description")]];
        Cell[][] wrapBody =
        [
            [D("A-101"), D("Anchor chain"), D("Galvanised short link chain, sold by the metre, suited to moorings in sheltered water where the bottom is soft.")],
            [D("B-207"), D("Fender"), D("Inflatable fender with a rope eye at each end.")],
            [D("C-310"), D("Mooring rope"), D("Three strand nylon rope, braided at the ends, available in several lengths and colours for different berths.")],
            [D("D-422"), D("Lamp"), D("Battery lamp.")],
        ];
        docs.Add(new GenDoc("t-wrapped-ruled", "Cells with several lines, ruled", Table("Stock", new TableBlock(wrapHead, wrapBody, new TableStyle(TableLook.Full, [1, 2, 5]))), A4: true));
        docs.Add(new GenDoc("t-wrapped-unruled", "Cells with several lines, unruled", Table("Stock", new TableBlock(wrapHead, wrapBody, new TableStyle(TableLook.None, [1, 2, 5]))), A4: true));
        docs.Add(new GenDoc("t-wrapped-headrule", "Cells with several lines, rule under the header", Table("Stock", new TableBlock(wrapHead, wrapBody, new TableStyle(TableLook.HeaderRule, [1, 2, 5]))), A4: true));

        // Layouts that are not tables.
        docs.Add(new GenDoc("n-keyvalue", "Label and value lines",
        [
            new HeadingBlock(1, "Booking"),
            new KeyValueBlock([["Name:", "Jan Holloway"], ["Vessel:", "Marguerite"], ["Berth:", "North pier, 14"], ["Arrival:", "12 June"], ["Departure:", "19 June"]], Joined: true),
            new ParagraphBlock([new Run("Please bring the confirmation with you.")]),
        ], A4: true));
        docs.Add(new GenDoc("n-keyvalue-plain", "Label and value lines without colons",
        [
            new HeadingBlock(1, "Booking"),
            new KeyValueBlock([["Name", "Jan Holloway"], ["Vessel", "Marguerite"], ["Berth", "North pier, 14"], ["Arrival", "12 June"]], Joined: true),
            new ParagraphBlock([new Run("Please bring the confirmation with you.")]),
        ], A4: true));
        docs.Add(new GenDoc("n-toc", "A contents list",
        [
            new HeadingBlock(1, "Contents"),
            new TocBlock([["Introduction", "3"], ["The harbour", "5"], ["Early records", "9"], ["Later records", "14"], ["Notes on method", "21"], ["Index", "30"]], Joined: true),
        ], A4: true, TagCheck: false));
        return docs;
    }
}
