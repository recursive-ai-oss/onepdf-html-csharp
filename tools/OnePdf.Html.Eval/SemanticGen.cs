using OnePdf.Layout;

namespace OnePdf.Html.Eval;

/// <summary>A run of paragraph text, optionally a link.</summary>
internal sealed record Run(string Text, string? Href = null);

/// <summary>A cell of a generated table.</summary>
internal sealed record Cell(string Text, int ColSpan = 1, int RowSpan = 1, bool Header = false, bool Right = false);

/// <summary>A list entry; <c>Nested</c> is a list inside the entry.</summary>
internal sealed record Entry(string Text, ListBlock? Nested = null);

internal abstract record Block;

internal sealed record HeadingBlock(int Level, string Text) : Block;

internal sealed record ParagraphBlock(Run[] Runs) : Block;

internal sealed record ListBlock(bool Ordered, Entry[] Entries) : Block;

internal sealed record TableBlock(Cell[][] HeaderRows, Cell[][] Rows, TableStyle? Style = null) : Block;

/// <summary>How a generated table is drawn; the structure (cells, spans, header cells) is the same whatever the look.</summary>
internal enum TableLook { Full, None, HeaderRule, Zebra, RowRules }

/// <summary>Look, column weights, and whether the layout repeats the header rows on every page (otherwise they are an ordinary first row).</summary>
internal sealed record TableStyle(TableLook Look = TableLook.Full, double[]? Widths = null, bool RepeatHeader = true, bool BoldHeader = true, double Padding = 6, double FontSize = 10, double BorderWidth = 0.5, bool DarkBorder = false);

/// <summary>Two blocks side by side; the truth reads the left one first.</summary>
internal sealed record BesideBlock(Block[] Left, Block[] Right) : Block;

/// <summary>A label and a value on each line, side by side. It is not a table: the truth is one paragraph per line. With <paramref name="Joined"/> each pair is one text (one tagged paragraph, as the truth has it); otherwise the label and the value are two texts side by side.</summary>
internal sealed record KeyValueBlock(string[][] Pairs, bool Joined = false) : Block;

/// <summary>Contents lines: a title and a page number at the right edge. Not a table: one paragraph per line. With <paramref name="Joined"/> each entry is one text (one tagged paragraph); otherwise title and page number are two texts side by side.</summary>
internal sealed record TocBlock(string[][] Entries, bool Joined = false) : Block;

internal sealed record FigureBlock(string Alt, int Seed) : Block;

internal sealed record NoteBlock(string Text) : Block;

/// <summary>A caption set under a picture: a short line of small type. The truth is a caption, not a paragraph.</summary>
internal sealed record CaptionBlock(string Text) : Block;

/// <summary>
/// A bulleted list whose first level is set larger (and bold) than the lists nested in its entries, with the given bullet character at every level: the
/// way slide decks and reports set a headline bullet over its detail bullets.
/// </summary>
internal sealed record SizedListBlock(ListBlock List, double HeadSize, double SubSize, string Bullet, bool BoldHeads) : Block;

internal sealed record ColumnsBlock(Block[][] Columns) : Block;

/// <summary>A generated document: the blocks it is built from. The same blocks make the PDF and the truth tree, so the truth is exact.</summary>
internal sealed record GenDoc(string Name, string Title, Block[] Blocks, bool A4 = false, bool TagCheck = true, string Lang = "en", bool Rtl = false, string? Family = null, string[]? FontFiles = null, int Turn = 0, bool Letterhead = false);

/// <summary>
/// Builds tagged test documents with known structure: each block list is laid out as a PDF by the layout writer and, from the same
/// description, as the tree a perfect converter would reproduce. <see cref="Check"/> reads the tags back out of the written PDF and
/// scores them against the construction, which checks the writer's tagging and the scorer together.
/// </summary>
internal static class SemanticGen
{
    private const string Lorem1 = "Harbour tides follow the moon, and the old pilots kept their own tables of high and low water.";
    private const string Lorem2 = "Every spring the orchard behind the mill drops its blossom on the water, and the children race paper boats down the race.";
    private const string Lorem3 = "The ledger shows a small surplus in the third quarter, mostly from repairs that were postponed rather than avoided.";

    internal static List<GenDoc> Documents()
    {
        var docs = new List<GenDoc>();

        docs.Add(new GenDoc("article", "A short article",
        [
            new HeadingBlock(1, "The harbour"),
            new ParagraphBlock([new Run(Lorem1 + " See the "), new Run("tide tables", "https://example.com/tides"), new Run(" for this month.")]),
            new HeadingBlock(2, "Early records"),
            new ParagraphBlock([new Run(Lorem2)]),
            new HeadingBlock(2, "Later records"),
            new ParagraphBlock([new Run(Lorem3)]),
            new HeadingBlock(3, "Notes on method"),
            new ParagraphBlock([new Run("Counts were made by hand each evening and checked against the harbour office log.")]),
        ]));

        docs.Add(new GenDoc("lists", "Lists",
        [
            new HeadingBlock(1, "Shopping and chores"),
            new ListBlock(false,
            [
                new Entry("Bread and butter"),
                new Entry("Garden tools", new ListBlock(true, [new Entry("Spade"), new Entry("Rake"), new Entry("Hand fork", new ListBlock(false, [new Entry("Stainless head"), new Entry("Ash handle")]))])),
                new Entry("Paint for the gate"),
            ]),
            new HeadingBlock(2, "Steps"),
            new ListBlock(true,
            [
                new Entry("Fill the kettle"),
                new Entry("Bring it to the boil"),
                new Entry("Pour over the leaves and wait four minutes"),
            ]),
        ]));

        docs.Add(new GenDoc("tables", "Tables",
        [
            new HeadingBlock(1, "Quarterly figures"),
            new TableBlock(
                [[new Cell("Region", Header: true), new Cell("Sales", ColSpan: 2, Header: true)], [new Cell("", Header: true), new Cell("Units", Header: true), new Cell("Value", Header: true)]],
                [
                    [new Cell("North"), new Cell("120"), new Cell("1,204")],
                    [new Cell("South", RowSpan: 2), new Cell("98"), new Cell("987")],
                    [new Cell("45"), new Cell("410")],
                    [new Cell("Total", ColSpan: 1), new Cell("263"), new Cell("2,601")],
                ]),
            new ParagraphBlock([new Run("Values are in thousands of dollars.")]),
        ]));

        var longRows = new List<Cell[]>();
        for (int i = 1; i <= 70; i++)
        {
            longRows.Add([new Cell("Item " + i.ToString(CultureInfo.InvariantCulture)), new Cell((i * 7 % 50).ToString(CultureInfo.InvariantCulture)), new Cell("Row " + i.ToString(CultureInfo.InvariantCulture) + " note")]);
        }

        docs.Add(new GenDoc("continued-table", "A table over several pages",
        [
            new HeadingBlock(1, "Inventory"),
            new TableBlock([[new Cell("Name", Header: true), new Cell("Count", Header: true), new Cell("Remark", Header: true)]], [.. longRows]),
        ]));

        docs.Add(new GenDoc("figures", "Figures",
        [
            new HeadingBlock(1, "Photographs"),
            new FigureBlock("A chequered blue square", 0),
            new ParagraphBlock([new Run("The first figure shows the pattern used for alignment.")]),
            new FigureBlock("A second chequered pattern in a different shade", 1),
        ]));

        docs.Add(new GenDoc("columns", "Two columns",
        [
            new HeadingBlock(1, "Harbour Gazette"),
            new ColumnsBlock(
            [
                [new HeadingBlock(2, "Tides"), new ParagraphBlock([new Run(Lorem1)]), new ParagraphBlock([new Run("High water is at seven and again at nineteen hours.")])],
                [new HeadingBlock(2, "Orchard"), new ParagraphBlock([new Run(Lorem2)]), new ParagraphBlock([new Run("Pruning starts when the frost has gone.")])],
            ]),
        ]));

        docs.Add(new GenDoc("footnotes", "Footnotes",
        [
            new HeadingBlock(1, "Remarks"),
            new ParagraphBlock([new Run("The figures were checked twice. " + Lorem3)]),
            new NoteBlock("The second check was made by a different clerk."),
            new ParagraphBlock([new Run("Further detail is given in the appendix, with a "), new Run("link to the archive", "https://example.org/archive"), new Run(".")]),
        ]));

        docs.Add(new GenDoc("report", "Annual report",
        [
            new HeadingBlock(1, "Annual report"),
            new ParagraphBlock([new Run("This report covers the year in four parts. " + Lorem3)]),
            new HeadingBlock(2, "Highlights"),
            new ListBlock(false, [new Entry("Revenue rose in every region"), new Entry("Two depots opened"), new Entry("Staff turnover fell", new ListBlock(false, [new Entry("Mostly in the north")]))]),
            new HeadingBlock(2, "Results by region"),
            new TableBlock([[new Cell("Region", Header: true), new Cell("Revenue", Header: true), new Cell("Change", Header: true)]],
                [[new Cell("North"), new Cell("1,204"), new Cell("+4%")], [new Cell("South"), new Cell("987"), new Cell("+2%")], [new Cell("East"), new Cell("640"), new Cell("-1%")]]),
            new FigureBlock("Chart of revenue by region", 2),
            new HeadingBlock(2, "Outlook"),
            new ParagraphBlock([new Run("We expect modest growth. Read the "), new Run("full statement", "https://example.com/statement"), new Run(" for detail.")]),
            new NoteBlock("Forecasts assume stable exchange rates."),
        ]));

        docs.AddRange(TableGen.Documents());
        return docs;
    }

    /// <summary>Writes the PDF for a document.</summary>
    internal static void WritePdf(GenDoc d, string path)
    {
        LayoutDocument.Compose(doc =>
        {
            doc.Title(d.Title).Language(d.Lang);
            if (d.Rtl)
            {
                doc.RightToLeft();
            }

            foreach (string file in d.FontFiles ?? [])
            {
                doc.Fonts.Add(File.ReadAllBytes(file), d.Family!);
            }

            doc.Page(page =>
            {
                if (d.Family is not null)
                {
                    page.DefaultTextStyle(t => t.FontFamily(d.Family));
                }

                page.Size(d.A4 ? PageSize.A4 : PageSize.A5);
                page.Margin(d.A4 ? 48 : 36);
                if (d.Letterhead)
                {
                    // A picture in the page header repeats on every page: letterhead, not content.
                    page.Header().Width(90).Image(Imaging.TestPng(90, 40, 7));
                }

                // A turned document draws its content sideways on an upright page, as a landscape table in a portrait file is drawn.
                Slot content = page.Content();
                if (d.Turn != 0)
                {
                    content = content.Rotate(d.Turn);
                }

                content.Column(col =>
                {
                    col.Spacing(8);
                    foreach (Block b in d.Blocks)
                    {
                        Emit(b, col.Item());
                    }
                });
            });
        }).Save(path);
    }

    // A4 width less the margins the generator uses.
    private const double PageContentWidth = 595.28 - 96;

    private static void Emit(Block b, Slot slot)
    {
        switch (b)
        {
            case HeadingBlock h:
                slot.Heading(h.Level).Text(h.Text).FontSize(h.Level switch { 1 => 20, 2 => 15, _ => 12 }).Bold();
                break;
            case ParagraphBlock p:
                slot.Text(t =>
                {
                    foreach (Run r in p.Runs)
                    {
                        if (r.Href is null)
                        {
                            t.Span(r.Text).FontSize(10);
                        }
                        else
                        {
                            t.Span(r.Text).FontSize(10).Hyperlink(r.Href).Underline();
                        }
                    }
                });
                break;
            case ListBlock l:
                slot.List(list => FillList(list, l));
                break;
            case SizedListBlock sl:
                slot.List(list => FillSizedList(list, sl.List, sl, 0));
                break;
            case CaptionBlock cap:
                slot.Text(cap.Text).FontSize(8);
                break;
            case TableBlock t:
                EmitTable(t, slot);
                break;
            case BesideBlock bs:
                slot.Row(r =>
                {
                    r.Spacing(24);
                    r.RelativeItem(1).Column(c => { c.Spacing(8); foreach (Block x in bs.Left) { Emit(x, c.Item()); } });
                    r.RelativeItem(2).Column(c => { c.Spacing(8); foreach (Block x in bs.Right) { Emit(x, c.Item()); } });
                });
                break;
            case KeyValueBlock kv:
                // One paragraph per pair, as the truth has it: the label and the value are an inline box and a span of one text, so they
                // stay a row on the page and become a single tagged paragraph in the file.
                slot.Column(c =>
                {
                    c.Spacing(4);
                    foreach (string[] p in kv.Pairs)
                    {
                        if (!kv.Joined)
                        {
                            c.Item().Row(r =>
                            {
                                r.ConstantItem(130).Text(p[0]).FontSize(10).Bold();
                                r.RelativeItem().Text(p[1]).FontSize(10);
                            });
                            continue;
                        }

                        c.Item().Text(t =>
                        {
                            t.Inline(s => s.Text(p[0]).FontSize(10).Bold()).Width(130);
                            t.Span(p[1]).FontSize(10);
                        });
                    }
                });
                break;
            case TocBlock toc:
                slot.Column(c =>
                {
                    c.Spacing(4);
                    foreach (string[] p in toc.Entries)
                    {
                        if (!toc.Joined)
                        {
                            c.Item().Row(r =>
                            {
                                r.RelativeItem().Text(p[0]).FontSize(10);
                                r.ConstantItem(30).Text(p[1]).FontSize(10).AlignRight();
                            });
                            continue;
                        }

                        c.Item().Text(t =>
                        {
                            t.Inline(s => s.Text(p[0]).FontSize(10)).Width(PageContentWidth - 30);
                            t.Inline(s => s.Text(p[1]).FontSize(10).AlignRight()).Width(30);
                        });
                    }
                });
                break;
            case FigureBlock f:
                slot.Width(110).Image(Imaging.TestPng(110, 70, f.Seed)).AltText(f.Alt);
                break;
            case NoteBlock n:
                slot.Footnote().Text(n.Text).FontSize(9);
                break;
            case ColumnsBlock c:
                slot.MultiColumn(cols =>
                {
                    cols.Count(c.Columns.Length);
                    cols.Spacing(8);
                    for (int i = 0; i < c.Columns.Length; i++)
                    {
                        foreach (Block inner in c.Columns[i])
                        {
                            Emit(inner, cols.Item());
                        }

                        if (i < c.Columns.Length - 1)
                        {
                            cols.ColumnBreak();
                        }
                    }
                });
                break;
        }
    }

    private static void EmitTable(TableBlock t, Slot slot)
    {
        TableStyle st = t.Style ?? new TableStyle();
        slot.Table(table =>
        {
            int cols = t.Rows.Concat(t.HeaderRows).Max(r => r.Sum(c => c.ColSpan));
            table.Columns(c =>
            {
                for (int i = 0; i < cols; i++)
                {
                    c.Relative(st.Widths is not null && i < st.Widths.Length ? st.Widths[i] : 1);
                }
            });
            if (st.Look == TableLook.Full)
            {
                table.CellBorder(st.BorderWidth, st.DarkBorder ? Colors.Black : Colors.Grey);
            }

            if (st.Look == TableLook.Zebra)
            {
                table.RowBackground(i => i % 2 == 1 ? Colors.LightGrey : null);
            }

            table.CellPadding(st.Padding);
            bool rule = st.Look is TableLook.HeaderRule or TableLook.RowRules;
            foreach (Cell[] row in t.HeaderRows)
            {
                if (st.RepeatHeader)
                {
                    table.HeaderRow(r => Cells(r, row, st, rule, st.BoldHeader));
                }
                else
                {
                    table.Row(r => Cells(r, row, st, rule, st.BoldHeader));
                }
            }

            for (int i = 0; i < t.Rows.Length; i++)
            {
                Cell[] row = t.Rows[i];
                bool last = i == t.Rows.Length - 1;
                bool rowRule = st.Look == TableLook.RowRules || (st.Look == TableLook.HeaderRule && last);
                table.Row(r => Cells(r, row, st, rowRule, false));
            }
        });
    }

    private static void Cells(TableRowDescriptor r, Cell[] row, TableStyle st, bool rule, bool bold)
    {
        foreach (Cell c in row)
        {
            TableCellSlot cell = r.Cell();
            if (c.ColSpan > 1 || c.RowSpan > 1)
            {
                cell.Span(c.ColSpan, c.RowSpan);
            }

            if (rule)
            {
                cell.CellBorderBottom(0.75, Colors.Black);
            }

            bool strong = bold || c.Header;
            if (c.Header && !bold)
            {
                cell.RowHeader();
            }

            TextDescriptor text = cell.Text(c.Text).FontSize(st.FontSize);
            if (strong)
            {
                text.Bold();
            }

            if (c.Right)
            {
                text.AlignRight();
            }
        }
    }

    private static void FillList(ListDescriptor list, ListBlock l)
    {
        if (l.Ordered)
        {
            list.Numbered();
        }
        else
        {
            list.Bulleted();
        }

        foreach (Entry e in l.Entries)
        {
            if (e.Nested is null)
            {
                list.Item().Text(e.Text).FontSize(10);
            }
            else
            {
                list.Item().Column(c =>
                {
                    c.Item().Text(e.Text).FontSize(10);
                    c.Item().List(inner => FillList(inner, e.Nested));
                });
            }
        }
    }

    private static void FillSizedList(ListDescriptor list, ListBlock l, SizedListBlock style, int depth)
    {
        list.Bullet(style.Bullet);
        double size = depth == 0 ? style.HeadSize : style.SubSize;
        bool bold = depth == 0 && style.BoldHeads;
        foreach (Entry e in l.Entries)
        {
            if (e.Nested is null)
            {
                SizedText(list.Item(), e.Text, size, bold);
            }
            else
            {
                list.Item().Column(c =>
                {
                    SizedText(c.Item(), e.Text, size, bold);
                    c.Item().List(inner => FillSizedList(inner, e.Nested, style, depth + 1));
                });
            }
        }
    }

    private static void SizedText(Slot slot, string text, double size, bool bold)
    {
        if (bold)
        {
            slot.Text(text).FontSize(size).Bold();
        }
        else
        {
            slot.Text(text).FontSize(size);
        }
    }

    /// <summary>The tree a perfect converter would produce for the document.</summary>
    internal static Node Truth(GenDoc d)
    {
        var root = new Node("Div");
        foreach (Block b in d.Blocks)
        {
            TruthBlock(b, root);
        }

        return root;
    }

    private static void TruthBlock(Block b, Node into)
    {
        switch (b)
        {
            case HeadingBlock h:
                into.Add(new Node("H" + h.Level)).Add(Node.TextLeaf(h.Text));
                break;
            case ParagraphBlock p:
                Node pn = into.Add(new Node("P"));
                foreach (Run r in p.Runs)
                {
                    if (r.Href is null)
                    {
                        pn.Add(Node.TextLeaf(r.Text));
                    }
                    else
                    {
                        Node link = pn.Add(new Node("Link"));
                        link.Attrs["href"] = r.Href;
                        link.Add(Node.TextLeaf(r.Text));
                    }
                }

                break;
            case ListBlock l:
                TruthList(l, into);
                break;
            case SizedListBlock sl:
                TruthList(sl.List, into);
                break;
            case CaptionBlock cap:
                into.Add(new Node("Caption")).Add(Node.TextLeaf(cap.Text));
                break;
            case TableBlock t:
                Node table = into.Add(new Node("Table"));
                foreach (Cell[] row in t.HeaderRows.Concat(t.Rows))
                {
                    Node tr = table.Add(new Node("TR"));
                    foreach (Cell c in row)
                    {
                        Node td = tr.Add(new Node(c.Header ? "TH" : "TD"));
                        if (c.ColSpan > 1)
                        {
                            td.Attrs["colSpan"] = c.ColSpan.ToString(CultureInfo.InvariantCulture);
                        }

                        if (c.RowSpan > 1)
                        {
                            td.Attrs["rowSpan"] = c.RowSpan.ToString(CultureInfo.InvariantCulture);
                        }

                        td.Add(Node.TextLeaf(c.Text));
                    }
                }

                break;
            case BesideBlock bs:
                foreach (Block inner in bs.Left.Concat(bs.Right))
                {
                    TruthBlock(inner, into);
                }

                break;
            case KeyValueBlock kv:
                foreach (string[] pair in kv.Pairs)
                {
                    into.Add(new Node("P")).Add(Node.TextLeaf(pair[0] + " " + pair[1]));
                }

                break;
            case TocBlock toc:
                foreach (string[] entry in toc.Entries)
                {
                    into.Add(new Node("P")).Add(Node.TextLeaf(entry[0] + " " + entry[1]));
                }

                break;
            case FigureBlock f:
                into.Add(new Node("Figure")).Attrs["alt"] = f.Alt;
                break;
            case NoteBlock n:
                into.Add(new Node("Note")).Add(Node.TextLeaf(n.Text));
                break;
            case ColumnsBlock c:
                foreach (Block[] column in c.Columns)
                {
                    foreach (Block inner in column)
                    {
                        TruthBlock(inner, into);
                    }
                }

                break;
        }
    }

    private static void TruthList(ListBlock l, Node into)
    {
        Node list = into.Add(new Node("L"));
        list.Attrs["ordered"] = l.Ordered ? "true" : "false";
        foreach (Entry e in l.Entries)
        {
            Node li = list.Add(new Node("LI"));
            li.Add(Node.TextLeaf(e.Text));
            if (e.Nested is not null)
            {
                TruthList(e.Nested, li);
            }
        }
    }

    internal static void WriteTruth(string path, GenDoc d, Node root)
    {
        var j = new System.Text.Json.Nodes.JsonObject
        {
            ["version"] = 1,
            ["name"] = d.Name,
            ["category"] = "generated",
            ["source"] = "built in code; the same blocks make the PDF and this tree",
            ["root"] = root.ToJson(),
        };
        File.WriteAllText(path, j.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }) + "\n");
    }

    /// <summary>Reads the tags back out of a written PDF and scores them against the construction; a perfect result means writer, reader and scorer agree.</summary>
    internal static (double F1, string Detail) Check(GenDoc d, string pdf)
    {
        Node? tags = TagTruth.FromPdf(pdf);
        if (tags is null)
        {
            return (0, "no structure tree");
        }

        // A tag tree does not carry link targets (they live in the annotations), so the check compares links by text.
        List<Item> truth = [.. Structure.Items(Truth(d)).Select(i => i.Kind == "Link" ? i with { Attrs = "" } : i)];
        List<Item> found = Structure.Items(tags);
        if (Environment.GetEnvironmentVariable("EVAL_VERBOSE") == "1")
        {
            foreach (Item i in truth.Where(x => !found.Contains(x))) { Console.WriteLine("  truth only: " + i); }
            foreach (Item i in found.Where(x => !truth.Contains(x))) { Console.WriteLine("  found only: " + i); }
        }

        Dictionary<string, Tally> s = StructureScore.Score(truth, found);
        Tally all = s.Values.Aggregate(default(Tally), (a, b) => a + b);
        string detail = string.Join(", ", s.Where(kv => kv.Value.Truth + kv.Value.Found > 0).Select(kv => $"{kv.Key} {kv.Value.Matched}/{kv.Value.Truth}/{kv.Value.Found}"));
        return (all.F1, detail);
    }
}
