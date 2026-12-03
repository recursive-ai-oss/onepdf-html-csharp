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
        for (int i = 0; i < 24; i++)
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
