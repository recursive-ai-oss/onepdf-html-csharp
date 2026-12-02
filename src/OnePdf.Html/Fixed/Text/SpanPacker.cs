using System.Text;

namespace OnePdf.Html;

/// <summary>One character group going into a line: where the glyph it stands for starts (when it has a place), how far it advances and what style it takes.</summary>
internal struct PackEntry
{
    internal double Pos;
    internal bool HasPos;
    internal double Adv;
    internal double Size;
    internal int Key;
    internal string Text;

    /// <summary>Not zero for a group of glyphs written in the opposite direction to the line (a number inside right-to-left text): the group's number, counted from 1.</summary>
    internal int UnitId;
}

/// <summary>A stretch of a line written as one span: the text, the gap before it and the letter spacing inside it.</summary>
internal sealed class PackedSpan
{
    internal int Key;
    internal double Margin;
    internal double Letter;
    internal int Entries;
    internal int UnitId;
    internal StringBuilder Text = new();
}

/// <summary>
/// Turns a line's glyphs into as few spans as exact positions allow. A browser lays the spans out by the font's advances; every place where the
/// glyph's real position differs from where the browser's pen is gets a margin, and a constant difference between neighbours (character spacing) becomes
/// a letter spacing, so text does not drift however a producer spaced it.
/// </summary>
internal static class SpanPacker
{
    internal static List<PackedSpan> Pack(IReadOnlyList<PackEntry> entries)
    {
        var spans = new List<PackedSpan>();
        PackedSpan? cur = null;
        double pen = 0;
        for (int i = 0; i < entries.Count; i++)
        {
            PackEntry e = entries[i];
            double gap = e.HasPos ? e.Pos - pen : 0;
            double tol = (0.015 * e.Size) + 0.05;
            bool same = cur is not null && cur.Key == e.Key;
            if (same && Math.Abs(gap) <= tol)
            {
                Append(cur!, e);
                pen += e.Adv + (cur!.Letter * Chars(e.Text));
                continue;
            }

            if (same && cur!.Entries == 1 && cur.Letter == 0 && e.HasPos && i + 1 < entries.Count && Math.Abs(gap) < 3 * e.Size)
            {
                PackEntry n = entries[i + 1];
                if (n.HasPos && n.Key == e.Key && Math.Abs(n.Pos - (e.Pos + e.Adv + gap)) <= tol)
                {
                    cur.Letter = gap;
                    Append(cur, e);
                    pen += gap + e.Adv + (gap * Chars(e.Text));
                    continue;
                }
            }

            // A gap inside the tolerance is rounding, not spacing: a new span (another font) just continues from where the pen is.
            double margin = e.HasPos && Math.Abs(gap) <= tol ? 0 : gap;
            cur = new PackedSpan { Key = e.Key, Margin = margin, UnitId = e.UnitId };
            spans.Add(cur);
            Append(cur, e);
            pen += margin + e.Adv;
        }

        return spans;
    }

    private static int Chars(string s)
    {
        int n = 0;
        foreach (System.Text.Rune unused in s.EnumerateRunes())
        {
            n++;
        }

        return n;
    }

    private static void Append(PackedSpan s, PackEntry e)
    {
        s.Entries++;
        s.Text.Append(e.Text);
    }
}
