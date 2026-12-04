using System.Globalization;
using System.Text;

namespace OnePdf.Html.Eval;

/// <summary>
/// Small generated pages for the table finder's refusals and joins: a grid drawn as art, a column of line numbers, a form, cells that wrap or are centred,
/// note marks raised over numbers, and tables and paragraphs that a page break cuts with a note in between. Each file is one page (or two) of Helvetica text
/// and ruling lines, so a test can say exactly what the page is and what the converter should make of it.
/// </summary>
internal static class RefusalGen
{
    private static string N(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    private static string T(double x, double y, double size, string text, string font = "F1") =>
        $"BT /{font} {N(size)} Tf 1 0 0 1 {N(x)} {N(y)} Tm ({text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("(", "\\(", StringComparison.Ordinal).Replace(")", "\\)", StringComparison.Ordinal)}) Tj ET\n";

    private static string Line(double x1, double y1, double x2, double y2) => $"0.5 w {N(x1)} {N(y1)} m {N(x2)} {N(y2)} l S\n";

    /// <summary>Writes every file into <paramref name="dir"/>.</summary>
    internal static void Write(string dir)
    {
        Directory.CreateDirectory(dir);
        Save(dir, "art-grid.pdf", [ArtGrid(art: true)]);
        Save(dir, "art-grid-control.pdf", [ArtGrid(art: false)]);
        Save(dir, "pleading-numbers.pdf", [Pleading()]);
        Save(dir, "form-grid.pdf", [FormGrid()]);
        Save(dir, "wrapped-cells.pdf", [WrappedCells()]);
        Save(dir, "centred-rows.pdf", [CentredRows()]);
        Save(dir, "note-marks.pdf", [NoteMarks()]);
        Save(dir, "table-note-break.pdf", TableNoteBreak());
        Save(dir, "paragraph-note-break.pdf", ParagraphNoteBreak());
        Save(dir, "cards.pdf", [Cards()]);
        Save(dir, "numbered-heading-table.pdf", [NumberedHeadingTable()]);
        Save(dir, "wrapped-header-cells.pdf", [WrappedHeaderCells()]);
        Save(dir, "double-rule.pdf", [DoubleRule()]);
        Save(dir, "chart-legend.pdf", [ChartLegend()]);
        Save(dir, "box-diagram.pdf", [BoxDiagram()]);
        Save(dir, "equation-array.pdf", [EquationArray()]);
        Save(dir, "header-strip.pdf", [HeaderStrip()]);
        Save(dir, "poem.pdf", [Poem()]);
        Save(dir, "contents-leaders.pdf", [ContentsLeaders()]);
        Save(dir, "outline-definitions.pdf", [OutlineDefinitions()]);
        Save(dir, "pleading-caption.pdf", [PleadingCaption()]);
        Save(dir, "outline-ids-control.pdf", [OutlineIdsControl()]);
        Save(dir, "rowspan-second-column.pdf", [RowSpanSecondColumn()]);
        Save(dir, "wrapped-header-lines.pdf", [WrappedHeaderLines()]);
        Save(dir, "sparse-frame.pdf", [SparseFrame()]);
    }

    private static readonly string[] Stops = ["Aldbury", "Bexley", "Carrow", "Dunmore", "Eastwick", "Fenton", "Garsby", "Hollin", "Ingram", "Jesmond", "Kelby", "Lowick"];

    // A ruled grid of stops and times with a route drawn across it: many slanted strokes lie inside the grid, so its lines are a drawing's.
    private static string ArtGrid(bool art)
    {
        var sb = new StringBuilder();
        sb.Append(T(72, 740, 14, "Route map", "F2"));
        double[] xs = [72, 172, 272, 372, 472];
        for (int r = 0; r <= 6; r++)
        {
            sb.Append(Line(72, 700 - (24 * r), 472, 700 - (24 * r)));
        }

        foreach (double x in xs)
        {
            sb.Append(Line(x, 700, x, 700 - (24 * 6)));
        }

        string[] head = ["Stop", "Arrive", "Depart", "Fare"];
        for (int c = 0; c < 4; c++)
        {
            sb.Append(T(xs[c] + 6, 683, 10, head[c], "F2"));
        }

        for (int r = 1; r <= 5; r++)
        {
            sb.Append(T(78, 683 - (24 * r), 10, Stops[r - 1]));
            sb.Append(T(178, 683 - (24 * r), 10, $"{8 + r}:{(r * 7) % 60:D2}"));
            sb.Append(T(278, 683 - (24 * r), 10, $"{8 + r}:{((r * 7) + 5) % 60:D2}"));
            sb.Append(T(378, 683 - (24 * r), 10, $"{r + 1}.{(r * 35) % 100:D2}"));
        }

        if (art)
        {
            for (int i = 0; i < 14; i++)
            {
                sb.Append(Line(400 + (i * 4), 560, 412 + (i * 4), 580));
            }
        }

        return sb.ToString();
    }

    // Numbers down the margin of a legal paper, one to a line, beside a signature block set in short lines (a date at the left, a name and a title at the
    // right): the lines read as rows of cells beside a column of numbers that count up.
    private static string Pleading()
    {
        string[] right = ["JOHN SARABIA, individually", "as an Officer of the company", "Universal Bancom, LLC, and doing", "business as Nissan Bancorp.", "BARBARA Y.K. CHUN of counsel", "Attorney for the Plaintiff", "Federal Trade Commission staff", "Paul Gabbert, Esq. for the court"];
        var sb = new StringBuilder();
        sb.Append(T(200, 750, 12, "Stipulated order", "F2"));
        for (int i = 0; i < 29; i++)
        {
            double y = 720 - (i * 26);
            sb.Append(T(64, y, 10, (i + 1).ToString(CultureInfo.InvariantCulture)));
            if (i % 3 == 0)
            {
                sb.Append(T(110, y, 12, "DATED:"));
            }

            sb.Append(T(300, y, 12, right[i % right.Length]));
        }

        return sb.ToString();
    }

    // The boxes of an application form: each holds a numbered label and room to write in, so the grid is ragged and the labels are sentences.
    private static string FormGrid()
    {
        var sb = new StringBuilder();
        sb.Append(T(72, 740, 14, "Application for a mooring permit", "F2"));
        // Rows of boxes: y from, height, and the x cuts of the row.
        (double Top, double H, double[] Cuts)[] rows =
        [
            (710, 50, [72, 340, 540]),
            (660, 50, [72, 200, 340, 540]),
            (610, 70, [72, 540]),
            (540, 50, [72, 280, 540]),
        ];
        string[][] labels =
        [
            ["1. Name of the vessel owner", "2. Telephone number of the owner"],
            ["3. Vessel length in metres", "4. Registration number of vessel", "5. Date of arrival at the pier"],
            ["6. Address at which the owner can be reached during the stay and the name of a person to contact"],
            ["7. Insurance company and policy number", "8. Signature of the owner of the vessel"],
        ];
        for (int r = 0; r < rows.Length; r++)
        {
            (double top, double h, double[] cuts) = rows[r];
            sb.Append(Line(cuts[0], top, cuts[^1], top));
            sb.Append(Line(cuts[0], top - h, cuts[^1], top - h));
            foreach (double x in cuts)
            {
                sb.Append(Line(x, top, x, top - h));
            }

            for (int c = 0; c < labels[r].Length; c++)
            {
                sb.Append(T(cuts[c] + 4, top - 12, 8, labels[r][c]));
            }
        }

        return sb.ToString();
    }

    // Rows whose last cell wraps over three lines, so the lines between the rows are single and close together.
    private static string WrappedCells()
    {
        var sb = new StringBuilder();
        sb.Append(T(72, 740, 14, "Stock", "F2"));
        sb.Append(T(72, 700, 10, "Code", "F2"));
        sb.Append(T(140, 700, 10, "Item", "F2"));
        sb.Append(T(260, 700, 10, "Description", "F2"));
        string[] codes = ["A-101", "B-207", "C-310", "D-422"];
        string[] items = ["Anchor chain", "Fender", "Mooring rope", "Lamp"];
        string[][] desc =
        [
            ["Galvanised short link chain,", "sold by the metre, for moorings", "in sheltered water"],
            ["Inflatable fender with a rope", "eye at each end, for pontoons", "and quay walls"],
            ["Three strand nylon rope braided", "at the ends, in several lengths", "and colours for berths"],
            ["Battery lamp for the mast", "with a spare cell and a", "clip for the rail"],
        ];
        for (int r = 0; r < 4; r++)
        {
            double y = 670 - (r * 56);
            sb.Append(T(72, y, 10, codes[r]));
            sb.Append(T(140, y, 10, items[r]));
            for (int k = 0; k < 3; k++)
            {
                sb.Append(T(260, y - (k * 11), 10, desc[r][k]));
            }
        }

        return sb.ToString();
    }

    // Rows whose first cell is three lines, the middle one on the baseline of the values and the first one a little above it: that first line is not a row
    // of its own.
    private static string CentredRows()
    {
        var sb = new StringBuilder();
        sb.Append(T(72, 740, 14, "Weather", "F2"));
        sb.Append(T(72, 700, 10, "Measure", "F2"));
        sb.Append(T(260, 700, 10, "2022", "F2"));
        sb.Append(T(340, 700, 10, "2023", "F2"));
        sb.Append(T(420, 700, 10, "2024", "F2"));
        string[][] label = [["Mean wind", "speed", "at ten metres"], ["Hours of", "sunshine", "in the year"], ["Days of", "frost", "at the station"], ["Total", "rainfall", "in millimetres"]];
        string[][] vals = [["11.2", "10.8", "12.1"], ["1,540", "1,612", "1,498"], ["34", "29", "41"], ["812", "790", "856"]];
        for (int r = 0; r < 4; r++)
        {
            double y = 668 - (r * 38);
            sb.Append(T(72, y + 5, 10, label[r][0]));
            sb.Append(T(72, y, 10, label[r][1]));
            sb.Append(T(72, y - 11, 10, label[r][2]));
            sb.Append(T(260, y, 10, vals[r][0]));
            sb.Append(T(340, y, 10, vals[r][1]));
            sb.Append(T(420, y, 10, vals[r][2]));
        }

        return sb.ToString();
    }

    // Figures with a note mark raised and smaller, right after the number: the mark is not a line of its own.
    private static string NoteMarks()
    {
        var sb = new StringBuilder();
        sb.Append(T(72, 740, 14, "Harbour dues", "F2"));
        sb.Append(T(72, 700, 10, "Harbour", "F2"));
        sb.Append(T(220, 700, 10, "Berths", "F2"));
        sb.Append(T(320, 700, 10, "Dues", "F2"));
        sb.Append(T(420, 700, 10, "Change", "F2"));
        string[] marks = ["a", "", "b", "", "a", ""];
        for (int r = 0; r < 6; r++)
        {
            double y = 676 - (r * 22);
            sb.Append(T(72, y, 10, Stops[r]));
            sb.Append(T(220, y, 10, $"{20 + (r * 7)}"));
            string dues = $"{1000 + (r * 213)}.5";
            sb.Append(T(320, y, 10, dues));
            if (marks[r].Length > 0)
            {
                // Helvetica 10 pt: about 5.56 pt for a digit, 2.78 for the point.
                sb.Append(T(320 + (4 * 5.56) + 2.78 + 5.56 + 0.5, y + 5.5, 6.5, marks[r]));
            }

            sb.Append(T(420, y, 10, $"+{r + 1}.{(r * 3) % 10}%"));
        }

        return sb.ToString();
    }

    // A table of two pages whose first page ends with a note, set above the foot of the page, and whose second page goes on at the top.
    private static string[] TableNoteBreak()
    {
        var p1 = new StringBuilder();
        p1.Append(T(72, 740, 14, "Visits", "F2"));
        p1.Append(T(72, 710, 10, "Town", "F2"));
        p1.Append(T(240, 710, 10, "Visits", "F2"));
        p1.Append(T(340, 710, 10, "Revenue", "F2"));
        p1.Append(T(440, 710, 10, "Change", "F2"));
        for (int r = 0; r < 24; r++)
        {
            Row(p1, 690 - (r * 22), r);
        }

        p1.Append(T(72, 150, 8, "Note: figures for the last quarter are provisional."));
        var p2 = new StringBuilder();
        for (int r = 24; r < 32; r++)
        {
            Row(p2, 720 - ((r - 24) * 22), r);
        }

        return [p1.ToString(), p2.ToString()];
    }

    // A table with no rules in which the second column names a group once, over the rows of the group.
    private static string RowSpanSecondColumn()
    {
        var sb = new StringBuilder();
        sb.Append(T(72, 740, 14, "Counts by group", "F2"));
        string[] head = ["Zone", "Class", "Species", "Count"];
        for (int c = 0; c < 4; c++)
        {
            sb.Append(T(72 + (c * 110), 700, 10, head[c], "F2"));
        }

        sb.Append(Line(72, 692, 512, 692));
        string[][] rows =
        [
            ["North", "Mammals", "Fox", "12"], ["North", "", "Deer", "30"], ["North", "", "Hare", "18"],
            ["South", "Birds", "Owl", "7"], ["South", "", "Heron", "9"], ["South", "", "Kite", "4"],
        ];
        for (int r = 0; r < rows.Length; r++)
        {
            for (int c = 0; c < 4; c++)
            {
                if (rows[r][c].Length > 0)
                {
                    sb.Append(T(72 + (c * 110), 676 - (r * 18), 10, rows[r][c]));
                }
            }
        }

        return sb.ToString();
    }

    // Header cells that wrap to two and three lines, set against the bottom of the header row: their upper lines stand alone on baselines above it,
    // and the cells of one baseline are neighbours of different columns.
    private static string WrappedHeaderLines()
    {
        var sb = new StringBuilder();
        sb.Append(T(72, 740, 14, "Fuel pellets by region", "F2"));
        double[] x = [72, 190, 270, 350, 450];
        sb.Append(T(x[4], 712, 9, "1993-1994", "F2"));
        sb.Append(T(x[3], 702, 9, "Percent", "F2"));
        sb.Append(T(x[4], 702, 9, "U.S. Market Share", "F2"));
        string[] head = ["Region", "1993-1994", "1992-1993", "Change", "(percent)"];
        for (int c = 0; c < 5; c++)
        {
            sb.Append(T(x[c], 692, 9, head[c], "F2"));
        }

        sb.Append(Line(72, 686, 540, 686));
        string[] names = ["Northeast", "Southeast", "Great Lakes", "Central", "Mountain", "Pacific"];
        for (int r = 0; r < names.Length; r++)
        {
            double y = 672 - (r * 14);
            sb.Append(T(x[0], y, 9, names[r]));
            sb.Append(T(x[1], y, 9, ((r * 7919 % 90000) + 10000).ToString("N0", CultureInfo.InvariantCulture)));
            sb.Append(T(x[2], y, 9, ((r * 6113 % 90000) + 9000).ToString("N0", CultureInfo.InvariantCulture)));
            sb.Append(T(x[3], y, 9, ((r * 11 % 40) - 10).ToString(CultureInfo.InvariantCulture)));
            sb.Append(T(x[4], y, 9, ((r * 13 % 30) + 3).ToString(CultureInfo.InvariantCulture)));
        }

        return sb.ToString();
    }

    private static void Row(StringBuilder sb, double y, int r)
    {
        sb.Append(T(72, y, 10, Stops[r % Stops.Length] + (r >= Stops.Length ? " " + (r / Stops.Length + 1).ToString(CultureInfo.InvariantCulture) : string.Empty)));
        sb.Append(T(240, y, 10, ((r * 37 % 90) + 10).ToString(CultureInfo.InvariantCulture)));
        sb.Append(T(340, y, 10, ((r * 953 % 9000) + 1000).ToString(CultureInfo.InvariantCulture)));
        sb.Append(T(440, y, 10, $"+{(r % 9) + 1}.{r % 7}%"));
    }

    // A paragraph that runs to the foot of the first page, a footnote under it, and the rest of the paragraph at the top of the second page.
    private static string[] ParagraphNoteBreak()
    {
        string[] lines =
        [
            "The harbour board met in the spring to consider the request of the sailing club for a",
            "second pontoon on the north side of the basin, where the water is deep enough for the",
            "larger boats of the club and where the quay wall was rebuilt some years ago. The board",
            "heard the harbour master, who reported that the existing berths were full for most of",
            "the summer and that visiting boats had been turned away on forty nights of the season",
            "and the board noted that the cost of the new pontoon would be met by the club and by a",
            "grant from the county, which had asked for the work to be finished before the autumn",
        ];
        var p1 = new StringBuilder();
        p1.Append(T(72, 740, 11, "Minutes of the harbour board"));
        for (int i = 0; i < lines.Length; i++)
        {
            p1.Append(T(72, 700 - (i * 14), 11, lines[i]));
        }

        p1.Append(T(72, 150, 8, "1 The county grant was approved in the previous year."));
        var p2 = new StringBuilder();
        string[] rest =
        [
            "gales, and that the contractor would be chosen by tender from the firms on the list of",
            "the county. The chairman thanked the members for their attendance and closed the meeting.",
        ];
        for (int i = 0; i < rest.Length; i++)
        {
            p2.Append(T(72, 740 - (i * 14), 11, rest[i]));
        }

        return [p1.ToString(), p2.ToString()];
    }

    // Four filled boxes side by side, each holding a few centred lines: the lines of the boxes share baselines, which makes rows of cells, but each box is a card.
    private static string Cards()
    {
        var sb = new StringBuilder();
        sb.Append(T(72, 740, 14, "Change of approach", "F2"));
        string[][] lines =
        [
            ["Boat owners", "control all", "their records", "kept ashore", "(consent)"],
            ["Adapting the", "harbour and", "local trade", "to the season"],
            ["Self-rule in", "place of laws", "made by the", "port office"],
            ["The harbour board", "checks everything", "each autumn,", "in person,", "by boat"],
        ];
        for (int c = 0; c < 4; c++)
        {
            double x = 60 + (c * 125);
            sb.Append(c % 2 == 0 ? "0.35 g\n" : "0.45 0.55 0.6 rg\n").Append($"{N(x)} 560 115 100 re f\n1 g\n");
            double top = lines[c].Length == 5 ? 640 : 627;
            for (int l = 0; l < lines[c].Length; l++)
            {
                double w = lines[c][l].Length * 5.0;
                sb.Append(T(x + 57.5 - (w / 2), top - (l * 13), 10, lines[c][l]));
            }

            sb.Append("0 g\n");
        }

        return sb.ToString();
    }

    // A numbered heading right over a table whose header has a rule under it: "7.1" and its title are two pieces on one line, like a row of two cells.
    private static string NumberedHeadingTable()
    {
        var sb = new StringBuilder();
        sb.Append(T(72, 700, 11, "7.1", "F2")).Append(T(110, 700, 11, "Thirty day simulation of the ratio", "F2"));
        sb.Append(T(72, 676, 11, "System")).Append(T(250, 676, 11, "Ratio")).Append(T(400, 676, 11, "Rating"));
        sb.Append(Line(72, 668, 500, 668));
        string[] systems = ["Software with print", "Software only", "Hardware unit", "Tank agitator"];
        string[] ratios = ["1.02", "1.08", "1.85", "2.89"];
        string[] ratings = ["Stable", "Good", "Medium risk", "High risk"];
        for (int r = 0; r < 4; r++)
        {
            double y = 650 - (r * 19);
            sb.Append(T(72, y, 11, systems[r])).Append(T(250, y, 11, ratios[r])).Append(T(400, y, 11, ratings[r]));
        }

        sb.Append(Line(72, 570, 500, 570));
        return sb.ToString();
    }

    // A header cell that wraps and sits against the bottom of its row (its first line stands alone above), cells that wrap at a leading a little tighter
    // than the rows, and a last row whose first cell wraps over four lines.
    private static string WrappedHeaderCells()
    {
        var sb = new StringBuilder();
        double[] xs = [72, 190, 250, 310, 380];
        string[] head = ["System", "Cost", "Tank", "Tube", "age"];
        for (int c = 0; c < 5; c++)
        {
            sb.Append(T(xs[c], 700, 11, head[c], "F2"));
        }

        sb.Append(T(380, 713, 11, "Cover", "F2"));
        string[][] rows =
        [
            ["Tank agitator", "$35", "yes", "no", "Tank only"],
            ["Linked pump", "$100", "yes", "yes", "Tank and tube"],
            ["Siphon", "$170", "yes", "yes", "Tank and tube"],
            ["Direct unit", "$240", "yes", "yes", "Tank and damper"],
            ["Software", "$0", "yes", "yes", "All stages"],
        ];
        double[] ys = [680, 644.3, 625.6, 606.9, 588.2];
        for (int r = 0; r < rows.Length; r++)
        {
            for (int c = 0; c < 5; c++)
            {
                sb.Append(T(xs[c], ys[r], 11, rows[r][c]));
            }
        }

        // The wrapped lines of the first row (17 points apart) and of the last (13 points apart).
        sb.Append(T(72, 663, 11, "for the tank"));
        sb.Append(T(72, 575.2, 11, "(with the")).Append(T(72, 562.2, 11, "full report")).Append(T(72, 549.2, 11, "of the stage)"));
        return sb.ToString();
    }

    // A ruled grid whose frame is drawn twice: two rules two points apart bound a band too thin for a line of text.
    private static string DoubleRule()
    {
        var sb = new StringBuilder();
        double[] ys = [700, 676, 652, 628, 626, 602];
        foreach (double y in ys)
        {
            sb.Append(Line(72, y, 522, y));
        }

        foreach (double x in new double[] { 72, 222, 372, 522 })
        {
            sb.Append(Line(x, 700, x, 602));
        }

        string[][] cells =
        [
            ["Date", "Place", "Count"],
            ["03 / 0700", "Gorda", "150"],
            ["01 / 0845", "Grenada", "45"],
            ["04 / 1200", "Punta", "140"],
        ];
        double[] ty = [683, 659, 635, 609];
        for (int r = 0; r < 4; r++)
        {
            for (int c = 0; c < 3; c++)
            {
                sb.Append(T(78 + (c * 150), ty[r], 10, cells[r][c]));
            }
        }

        return sb.ToString();
    }

    // A line chart with its key in a ruled box set over the plot: the box makes a small grid of swatches and labels, and slanted data strokes surround it.
    private static string ChartLegend()
    {
        var sb = new StringBuilder();
        sb.Append(T(72, 740, 14, "Growth rate by filament temperature", "F2"));
        sb.Append(Line(100, 400, 580, 400));
        sb.Append(Line(100, 400, 100, 700));
        for (int i = 0; i < 29; i++)
        {
            sb.Append(Line(110 + (i * 16), 430 + ((i * 37) % 90), 126 + (i * 16), 470 + ((i * 53) % 110)));
            sb.Append(Line(110 + (i * 16), 560 + ((i * 29) % 80), 126 + (i * 16), 520 + ((i * 41) % 100)));
        }

        // The key: a box with two columns and three rows.
        foreach (double y in new double[] { 600, 582, 564, 546 })
        {
            sb.Append(Line(380, y, 480, y));
        }

        foreach (double x in new double[] { 380, 410, 448, 484 })
        {
            sb.Append(Line(x, 600, x, 546));
        }

        string[][] labels = [["H content", "C", "(%)"], ["E04", "gap", "(eV)"], ["Growth", "rate", "(A/s)"]];
        for (int r = 0; r < 3; r++)
        {
            sb.Append(Line(384, 591 - (18 * r), 406, 591 - (18 * r)));
            for (int c = 0; c < 3; c++)
            {
                sb.Append(T(412 + (c * 37), 587 - (18 * r), 7, labels[r][c]));
            }
        }

        sb.Append(T(160, 380, 9, "Filament temperature (C)"));
        return sb.ToString();
    }

    // A figure's frame: a wide ruled grid (a plot's coordinate lines) with a few words in it, set among paragraphs of running text. Almost every place is empty and
    // the words are the pieces of a sentence, so it is not a table.
    private static string SparseFrame()
    {
        var sb = new StringBuilder();
        sb.Append(T(72, 750, 12, "The search compares each image with the stored ones, as the figure shows."));
        for (int k = 0; k < 14; k++)
        {
            sb.Append(T(72, 730 - (k * 13), 10, "Running text of the paragraph goes on across the page in lines that reach the right margin of the column."));
        }

        for (int r = 0; r <= 10; r++)
        {
            sb.Append(Line(72, 520 - (r * 16), 456, 520 - (r * 16)));
        }

        for (int c = 0; c <= 12; c++)
        {
            sb.Append(Line(72 + (c * 32), 520, 72 + (c * 32), 360));
        }

        sb.Append(T(76, 504, 7, "similarity"));
        sb.Append(T(204, 488, 7, "search,"));
        sb.Append(T(300, 456, 7, "the"));
        sb.Append(T(108, 440, 7, "task of"));
        sb.Append(T(332, 408, 7, "finding a"));
        sb.Append(T(172, 376, 7, "region"));
        for (int k = 0; k < 10; k++)
        {
            sb.Append(T(72, 340 - (k * 13), 10, "More running text follows the figure and fills the lines out to the right margin of the column here."));
        }

        return sb.ToString();
    }

    // A block diagram: boxes in a grid joined by short arrows. The boxes' edges line up, but it is a drawing; its labels are names of steps.
    private static string BoxDiagram()
    {
        var sb = new StringBuilder();
        sb.Append(T(72, 740, 14, "Figure 4. Block diagram of the normaliser", "F2"));
        string[][] names = [["Load", "Parse", "Index"], ["Rank", "Merge", "Store"]];
        for (int r = 0; r < 2; r++)
        {
            for (int c = 0; c < 3; c++)
            {
                double x = 110 + (c * 130);
                double y = 650 - (r * 90);
                sb.Append($"0.8 w {N(x)} {N(y)} 80 40 re S\n");
                sb.Append(T(x + 8, y + 16, 10, names[r][c]));
                if (c < 2)
                {
                    sb.Append(Line(x + 80, y + 20, x + 130, y + 20));
                    sb.Append($"{N(x + 124)} {N(y + 24)} m {N(x + 130)} {N(y + 20)} l {N(x + 124)} {N(y + 16)} l f\n");
                }
            }
        }

        sb.Append(Line(190, 650, 230, 610));
        sb.Append(Line(320, 650, 360, 610));
        sb.Append(Line(450, 650, 490, 610));
        return sb.ToString();
    }

    // Display equations with stacked limits and fractions: the pieces sit on three lines at several sizes, so they fall into rows and columns of short cells.
    private static string EquationArray()
    {
        var sb = new StringBuilder();
        sb.Append(T(72, 740, 12, "The estimates are given by the following relations."));
        for (int k = 0; k < 4; k++)
        {
            double y = 680 - (k * 70);
            sb.Append(T(150, y, 11, $"s{k + 1}"));
            sb.Append(T(180, y, 11, "="));
            sb.Append(T(205, y + 8, 7, "1"));
            sb.Append(Line(200, y + 6, 214, y + 6));
            sb.Append(T(204, y - 6, 7, "n"));
            sb.Append(T(226, y + 14, 7, "n"));
            sb.Append(T(224, y, 14, "S", "F2"));
            sb.Append(T(224, y - 12, 7, "i = 1"));
            sb.Append(T(250, y, 11, "(x - m)"));
            sb.Append(T(286, y + 6, 7, "2"));
            sb.Append(T(440, y, 11, $"({k + 1})"));
        }

        sb.Append(T(72, 400, 12, "Here m is the mean and n the number of runs."));
        return sb.ToString();
    }

    // The strip over the first page of a journal article: title, volume, issue and dates in a row, a line of identifiers under it.
    private static string HeaderStrip()
    {
        var sb = new StringBuilder();
        sb.Append(T(72, 750, 9, "JOURNAL OF HARBOUR STUDIES", "F2"));
        sb.Append(T(240, 750, 9, "Volume 12", "F2"));
        sb.Append(T(340, 750, 9, "Issue 3", "F2"));
        sb.Append(T(440, 750, 9, "Pages 101 to 118", "F2"));
        sb.Append(T(72, 736, 8, "ISSN 1234 5678"));
        sb.Append(T(240, 736, 8, "Received 3 May"));
        sb.Append(T(340, 736, 8, "Accepted 9 July"));
        sb.Append(T(440, 736, 8, "Published 1 August"));
        sb.Append(Line(72, 728, 540, 728));
        sb.Append(T(72, 690, 16, "Tidal moorings in the old harbour", "F2"));
        sb.Append(T(72, 660, 11, "The harbour was built before the town and its moorings were cut into the rock by hand. This paper traces"));
        sb.Append(T(72, 646, 11, "the use of each berth through two centuries of ledgers and shows how the dues were set and changed."));
        return sb.ToString();
    }

    // A poem and its translation side by side: short lines in two columns that share baselines, as the pages of a bilingual edition do.
    private static string Poem()
    {
        var sb = new StringBuilder();
        sb.Append(T(72, 740, 14, "Autumn Song", "F2"));
        string[][] lines =
        [
            ["The long sobs of the violins", "Les sanglots longs des violons"],
            ["of autumn wound my heart", "de l'automne blessent mon coeur"],
            ["with a monotonous languor", "d'une langueur monotone"],
            ["All choked and pale", "Tout suffocant et blême"],
            ["when the hour strikes", "quand sonne l'heure"],
            ["I remember the days of old", "je me souviens des jours anciens"],
            ["and I weep", "et je pleure"],
        ];
        for (int i = 0; i < lines.Length; i++)
        {
            sb.Append(T(100, 690 - (i * 18), 11, lines[i][0]));
            sb.Append(T(330, 690 - (i * 18), 11, lines[i][1]));
        }

        return sb.ToString();
    }

    // A list of chapters: a number, the title, dots to the page number.
    private static string ContentsLeaders()
    {
        var sb = new StringBuilder();
        sb.Append(T(72, 740, 16, "Contents", "F2"));
        string[] titles = ["Introduction", "Scope of the work", "Method and materials", "Results in the field", "Discussion", "Conclusions", "References"];
        int[] pages = [3, 5, 9, 14, 22, 27, 31];
        for (int i = 0; i < titles.Length; i++)
        {
            double y = 700 - (i * 20);
            sb.Append(T(72, y, 11, $"{i + 1}"));
            sb.Append(T(100, y, 11, titles[i]));
            sb.Append(T(100 + (titles[i].Length * 5.6) + 6, y, 11, new string('.', 70 - titles[i].Length)));
            sb.Append(T(500, y, 11, pages[i].ToString(CultureInfo.InvariantCulture)));
        }

        return sb.ToString();
    }

    // Numbered definitions: 3.1, 3.2 ... in a column of their own and a paragraph each, as a regulation lists its terms.
    private static string OutlineDefinitions()
    {
        var sb = new StringBuilder();
        sb.Append(T(72, 740, 12, "3.", "F2"));
        sb.Append(T(110, 740, 12, "Definitions", "F2"));
        string[][] defs =
        [
            ["3.1", "Berth. A place on the quay where a vessel may lie."],
            ["3.2", "Master. The person in command of a vessel."],
            ["3.3", "Dues. The sums payable for the use of a berth."],
            ["3.4", "Warden. The officer who keeps the quay."],
            ["3.5", "Ledger. The book in which dues are recorded."],
            ["3.6", "Season. The months from April to September."],
        ];
        for (int i = 0; i < defs.Length; i++)
        {
            sb.Append(T(72, 716 - (i * 24), 11, defs[i][0]));
            sb.Append(T(110, 716 - (i * 24), 11, defs[i][1]));
        }

        return sb.ToString();
    }

    // The caption of a court paper: parties on the left, a column of closing brackets, the case number on the right.
    private static string PleadingCaption()
    {
        var sb = new StringBuilder();
        sb.Append(T(72, 750, 11, "Harbour Commission", "F2"));
        sb.Append(T(440, 750, 11, "HC 02-1645", "F2"));
        sb.Append(T(180, 730, 12, "Before the Harbour Commission", "F2"));
        string[] left = ["Quay Services, Inc.,", "Dock Systems, LLC,", "Pier Holdings, Ltd.,", "Complainants,", "v.", "Advanced Berths, Inc.,", "Defendant."];
        for (int i = 0; i < left.Length; i++)
        {
            sb.Append(T(72, 700 - (i * 20), 11, left[i]));
            sb.Append(T(290, 700 - (i * 20), 11, ")"));
        }

        sb.Append(T(330, 640, 11, "File No. HC-02-007"));
        sb.Append(T(180, 540, 12, "ORDER", "F2"));
        sb.Append(T(72, 510, 11, "Adopted: July 10, 2002"));
        sb.Append(T(330, 510, 11, "Released: July 10, 2002"));
        return sb.ToString();
    }

    // Control for the outline-number rule: a ruled table whose first column holds dotted row numbers beside figures is still a table.
    private static string OutlineIdsControl()
    {
        var sb = new StringBuilder();
        sb.Append(T(72, 740, 14, "Results by test", "F2"));
        string[] head = ["Test", "Mean", "Spread", "Runs"];
        for (int c = 0; c < 4; c++)
        {
            sb.Append(T(72 + (c * 110), 700, 10, head[c], "F2"));
        }

        sb.Append(Line(72, 692, 512, 692));
        string[][] rows = [["1.1", "14.2", "0.31", "12"], ["1.2", "15.8", "0.28", "12"], ["1.3", "13.9", "0.40", "10"], ["2.1", "22.4", "0.52", "8"], ["2.2", "21.7", "0.47", "8"]];
        for (int r = 0; r < rows.Length; r++)
        {
            for (int c = 0; c < 4; c++)
            {
                sb.Append(T(72 + (c * 110), 676 - (r * 18), 10, rows[r][c]));
            }
        }

        return sb.ToString();
    }

    private static void Save(string dir, string name, string[] pages)
    {
        var objs = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            string.Empty,
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>",
        };
        var kids = new StringBuilder();
        foreach (string content in pages)
        {
            int page = objs.Count + 1;
            kids.Append(page).Append(" 0 R ");
            objs.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> /Contents {page + 1} 0 R >>");
            objs.Add($"<< /Length {content.Length} >>\nstream\n{content}endstream");
        }

        objs[1] = $"<< /Type /Pages /Kids [{kids}] /Count {pages.Length} >>";
        var sb = new StringBuilder("%PDF-1.7\n");
        var offsets = new List<int>();
        for (int i = 0; i < objs.Count; i++)
        {
            offsets.Add(sb.Length);
            sb.Append(i + 1).Append(" 0 obj\n").Append(objs[i]).Append("\nendobj\n");
        }

        int xref = sb.Length;
        sb.Append("xref\n0 ").Append(objs.Count + 1).Append("\n0000000000 65535 f \n");
        foreach (int o in offsets)
        {
            sb.Append(o.ToString("D10", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
        }

        sb.Append("trailer\n<< /Size ").Append(objs.Count + 1).Append(" /Root 1 0 R >>\nstartxref\n").Append(xref).Append("\n%%EOF\n");
        File.WriteAllBytes(Path.Combine(dir, name), Encoding.Latin1.GetBytes(sb.ToString()));
    }
}
