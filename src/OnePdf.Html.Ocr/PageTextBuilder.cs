using OneOcr;
using OnePdf.Text;

namespace OnePdf.Html.Ocr;

/// <summary>Turns OneOcr's page model (pixels, y down) into the converter's text model (points, y up).</summary>
internal static class PageTextBuilder
{
    // The ink of a line, from the top of its tallest letter to the bottom of its lowest, is about this share of the font size (measured on 760 words of known size: the estimate was 0.90 of the real size with 0.95).
    private const double InkHeightPerEm = 0.855;

    internal static PdfHtmlPageText Build(OcrPage page, double pageWidth, double pageHeight, int imageWidth, int imageHeight, double minConfidence)
    {
        double sx = pageWidth / imageWidth;
        double sy = pageHeight / imageHeight;

        // Facts from the regions and tables, by block index.
        int blockCount = page.Blocks.Count;
        var kinds = new PdfHtmlTextBlockKind[blockCount];
        var roles = new PdfTextRole[blockCount];
        var isTable = new bool[blockCount];
        for (int i = 0; i < blockCount; i++)
        {
            roles[i] = page.Blocks[i].Role switch
            {
                OcrBlockRole.Header => PdfTextRole.Header,
                OcrBlockRole.Footer => PdfTextRole.Footer,
                _ => PdfTextRole.Body,
            };
            isTable[i] = page.Blocks[i].IsTable;
        }

        foreach (OcrRegion region in page.Regions)
        {
            foreach (int bi in region.BlockIndices)
            {
                if ((uint)bi >= (uint)blockCount)
                {
                    continue;
                }

                switch (region.Role)
                {
                    case OcrRegionRole.Title:
                        kinds[bi] = PdfHtmlTextBlockKind.Title;
                        break;
                    case OcrRegionRole.List:
                        kinds[bi] = PdfHtmlTextBlockKind.List;
                        break;
                    case OcrRegionRole.Text:
                        kinds[bi] = PdfHtmlTextBlockKind.Text;
                        break;
                    case OcrRegionRole.FormField:
                    case OcrRegionRole.Checkbox:
                        kinds[bi] = PdfHtmlTextBlockKind.FormField;
                        break;
                    case OcrRegionRole.Table:
                        isTable[bi] = true;
                        break;
                    case OcrRegionRole.Header:
                        roles[bi] = PdfTextRole.Header;
                        break;
                    case OcrRegionRole.Footer:
                        roles[bi] = PdfTextRole.Footer;
                        break;
                }
            }
        }

        foreach (OcrTable t in page.Tables)
        {
            if ((uint)t.BlockIndex < (uint)blockCount)
            {
                isTable[t.BlockIndex] = true;
            }
        }

        // One pass over the words in the page's own order, which is what table cells index into.
        var byIndex = new List<PdfHtmlTextWord?>(page.Words.Count);
        var blocks = new List<PdfHtmlTextBlock>(blockCount);
        var newIndex = new int[blockCount];
        int flat = 0;
        for (int bi = 0; bi < blockCount; bi++)
        {
            OcrBlock block = page.Blocks[bi];
            newIndex[bi] = -1;
            var lineHeights = new List<double>(block.Lines.Count);
            foreach (OcrLine line in block.Lines)
            {
                if (line.Words.Count > 0)
                {
                    lineHeights.Add((line.IsVertical ? line.Box.Width * sx : line.Box.Height * sy));
                }
            }

            double size = lineHeights.Count == 0 ? 0 : Median(lineHeights) / InkHeightPerEm;
            var lines = new List<PdfHtmlTextLine>(block.Lines.Count);
            foreach (OcrLine line in block.Lines)
            {
                var words = new List<PdfHtmlTextWord>(line.Words.Count);
                foreach (OcrWord w in line.Words)
                {
                    PdfHtmlTextWord? made = null;
                    if (w.Text.Length > 0 && w.Confidence >= minConfidence)
                    {
                        made = new PdfHtmlTextWord(w.Text, ToPage(w.Box, sx, sy, pageWidth, pageHeight), size, isVisible: true);
                        words.Add(made);
                    }

                    byIndex.Add(made);
                    flat++;
                }

                if (words.Count > 0)
                {
                    lines.Add(new PdfHtmlTextLine(words, ToPage(line.Box, sx, sy, pageWidth, pageHeight),
                        line.IsRightToLeft ? PdfTextDirection.RightToLeft : PdfTextDirection.LeftToRight, line.IsVertical));
                }
            }

            if (lines.Count > 0)
            {
                newIndex[bi] = blocks.Count;
                blocks.Add(new PdfHtmlTextBlock(lines, ToPage(block.Box, sx, sy, pageWidth, pageHeight), roles[bi], isTable[bi]) { Kind = kinds[bi] });
            }
        }

        var tables = new List<PdfHtmlTextTable>(page.Tables.Count);
        foreach (OcrTable t in page.Tables)
        {
            if (t.Rows < 1 || t.Columns < 1)
            {
                continue;
            }

            var cells = new List<PdfHtmlTextTableCell>(t.Cells.Count);
            foreach (OcrTableCell c in t.Cells)
            {
                var words = new List<PdfHtmlTextWord>(c.WordIndices.Count);
                foreach (int wi in c.WordIndices)
                {
                    if ((uint)wi < (uint)byIndex.Count && byIndex[wi] is { } w)
                    {
                        words.Add(w);
                    }
                }

                cells.Add(new PdfHtmlTextTableCell(Math.Max(0, c.Row), Math.Max(0, c.Column), Math.Max(1, c.RowSpan), Math.Max(1, c.ColumnSpan),
                    ToPage(c.Box, sx, sy, pageWidth, pageHeight), words));
            }

            int block = (uint)t.BlockIndex < (uint)blockCount ? newIndex[t.BlockIndex] : -1;
            tables.Add(new PdfHtmlTextTable(ToPage(t.Box, sx, sy, pageWidth, pageHeight), t.Rows, t.Columns, cells, block));
        }

        return new PdfHtmlPageText(PdfHtmlTextOrigin.Recognized, blocks) { Tables = tables };
    }

    private static PdfRectangle ToPage(OcrBox b, double sx, double sy, double width, double height)
    {
        double left = Math.Clamp(b.Left * sx, 0, width);
        double right = Math.Clamp(b.Right * sx, 0, width);
        double top = Math.Clamp(height - b.Top * sy, 0, height);
        double bottom = Math.Clamp(height - b.Bottom * sy, 0, height);
        return new PdfRectangle(Math.Min(left, right), Math.Min(bottom, top), Math.Max(left, right), Math.Max(bottom, top));
    }

    private static double Median(List<double> values)
    {
        values.Sort();
        int n = values.Count;
        return n % 2 == 1 ? values[n / 2] : (values[(n / 2) - 1] + values[n / 2]) / 2;
    }
}
