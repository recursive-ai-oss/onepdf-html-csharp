using System.Globalization;
using System.Text;

namespace OnePdf.Html;

/// <summary>The style a word is added with.</summary>
internal readonly record struct RunStyle(bool Bold, bool Italic, RunKind Kind, string? Href, string? Lang, string? Family, string? Face = null);

/// <summary>
/// Joins the words of a paragraph into styled runs: one space between words on a line, none between CJK characters, and across a line break the
/// rules of a typeset text — a soft hyphen goes, a hyphen that ended the line goes when the next line goes on in lower case, and CJK lines join without a space.
/// </summary>
internal sealed class RunBuilder
{
    private readonly List<SRun> _runs;
    private string _last = string.Empty;
    private int _lastLine = int.MinValue;
    private bool _any;

    private readonly TextVocabulary? _vocabulary;

    internal RunBuilder(List<SRun> runs, TextVocabulary? vocabulary = null)
    {
        _runs = runs;
        _vocabulary = vocabulary;
        if (runs.Count > 0)
        {
            _any = true;
            _last = runs[^1].Text;
        }
    }

    internal List<SRun> Runs => _runs;

    /// <summary>Adds a word. <paramref name="line"/> identifies its line: a different value means a line break came before it.</summary>
    internal void Add(PdfHtmlTextWord w, int line, in RunStyle style)
    {
        string text = StripSoftHyphens(w.Text);
        if (text.Length == 0)
        {
            return;
        }

        AddText(text, line, w.NoSpaceBefore, in style);
    }

    internal void AddText(string text, int line, bool noSpace, in RunStyle style)
    {
        bool space = false;
        if (_any && !noSpace)
        {
            if (line != _lastLine)
            {
                switch (LineJoin(_last, text, _vocabulary))
                {
                    case Join.Space:
                        space = true;
                        break;
                    case Join.None:
                        break;
                    case Join.DropHyphen:
                        DropLastChar();
                        break;
                }
            }
            else
            {
                // Two words the extraction set apart on one line stay apart unless both sides are CJK: "神戸 2" keeps its space.
                space = !IsCjkBoth(_last, text);
            }
        }

        SRun? prev = _runs.Count > 0 ? _runs[^1] : null;
        if (prev is not null && SameStyle(prev, in style) && prev.NoteTarget is null)
        {
            prev.Text = space ? prev.Text + " " + text : prev.Text + text;
        }
        else
        {
            _runs.Add(new SRun
            {
                Text = text,
                SpaceBefore = space,
                Bold = style.Bold,
                Italic = style.Italic,
                Kind = style.Kind,
                Href = style.Href,
                Lang = style.Lang,
                Family = style.Family,
                Face = style.Face,
            });
        }

        _any = true;
        _last = text;
        _lastLine = line;
    }

    private static bool SameStyle(SRun r, in RunStyle s) =>
        r.Inline is null && r.Bold == s.Bold && r.Italic == s.Italic && r.Kind == s.Kind && r.Href == s.Href && r.Lang == s.Lang && r.Family == s.Family && r.Face == s.Face;

    private void DropLastChar()
    {
        for (int i = _runs.Count - 1; i >= 0; i--)
        {
            SRun r = _runs[i];
            if (r.Text.Length > 0)
            {
                r.Text = r.Text[..^1];
                if (r.Text.Length == 0 && r.NoteTarget is null)
                {
                    // The hyphen was a run of its own; its space (if any) goes with it.
                    _runs.RemoveAt(i);
                }

                return;
            }
        }
    }

    private enum Join
    {
        Space,
        None,
        DropHyphen,
    }

    private static Join LineJoin(string prev, string next, TextVocabulary? vocabulary)
    {
        char last = prev[^1];
        if (last == '\u00AD')
        {
            return Join.DropHyphen;
        }

        int first = char.ConvertToUtf32(next, 0);
        if (last is '-' or '\u2010' && prev.Length >= 2 && char.IsLetter(prev[^2]) && Rune.IsLower(new Rune(first)))
        {
            // A hyphen that belongs to the word ("column-" "averaged") stays; one that only broke it goes.
            return vocabulary is not null && KeepsHyphen(prev, next, vocabulary) ? Join.None : Join.DropHyphen;
        }

        return IsCjkEdge(prev, next) ? Join.None : Join.Space;
    }

    private static bool KeepsHyphen(string prev, string next, TextVocabulary vocabulary)
    {
        int start = prev.Length - 1;
        while (start > 0 && (char.IsLetter(prev[start - 1]) || prev[start - 1] == '-'))
        {
            start--;
        }

        string before = prev[start..^1];
        int end = 0;
        while (end < next.Length && char.IsLetter(next[end]))
        {
            end++;
        }

        return before.Length > 0 && !IsCjkEdge(prev, next) && vocabulary.KeepsHyphen(before, next[..end]);
    }

    /// <summary>True when a CJK character (or the punctuation set with CJK text) stands on either side of the gap: browsers break such text anywhere, so no space is written.</summary>
    internal static bool IsCjkEdge(string prev, string next)
    {
        if (prev.Length == 0 || next.Length == 0)
        {
            return false;
        }

        int a = char.IsLowSurrogate(prev[^1]) && prev.Length >= 2 ? char.ConvertToUtf32(prev[^2], prev[^1]) : prev[^1];
        int b = char.IsHighSurrogate(next[0]) && next.Length >= 2 ? char.ConvertToUtf32(next[0], next[1]) : next[0];
        return IsCjk(a) || IsCjk(b);
    }

    /// <summary>True when CJK characters stand on both sides of the gap.</summary>
    internal static bool IsCjkBoth(string prev, string next)
    {
        if (prev.Length == 0 || next.Length == 0)
        {
            return false;
        }

        int a = char.IsLowSurrogate(prev[^1]) && prev.Length >= 2 ? char.ConvertToUtf32(prev[^2], prev[^1]) : prev[^1];
        int b = char.IsHighSurrogate(next[0]) && next.Length >= 2 ? char.ConvertToUtf32(next[0], next[1]) : next[0];
        return IsCjk(a) && IsCjk(b);
    }

    internal static bool IsCjk(int cp) =>
        cp is >= 0x3040 and <= 0x30FF or >= 0x3400 and <= 0x4DBF or >= 0x4E00 and <= 0x9FFF or >= 0xF900 and <= 0xFAFF or >= 0xFF00 and <= 0xFFEF
            or >= 0x3000 and <= 0x303F or >= 0x20000 and <= 0x2FFFF;

    internal static string StripSoftHyphens(string s) => s.Contains('\u00AD', StringComparison.Ordinal) ? s.Replace("\u00AD", string.Empty, StringComparison.Ordinal) : s;

    /// <summary>Joins the runs of the next piece of a paragraph onto the end of this one (a paragraph a page break cut in two).</summary>
    internal static void Append(List<SRun> head, List<SRun> tail)
    {
        if (tail.Count == 0)
        {
            return;
        }

        if (head.Count == 0)
        {
            head.AddRange(tail);
            return;
        }

        string last = head[^1].Text;
        string first = tail[0].Text;
        bool space = true;
        if (last.Length > 0 && first.Length > 0)
        {
            switch (LineJoin(last, first, null))
            {
                case Join.None:
                    space = false;
                    break;
                case Join.DropHyphen:
                    head[^1].Text = last[..^1];
                    space = false;
                    break;
            }
        }

        SRun h = head[^1];
        SRun t = tail[0];
        if (h.SameStyle(t))
        {
            h.Text = space ? h.Text + " " + t.Text : h.Text + t.Text;
            for (int i = 1; i < tail.Count; i++)
            {
                head.Add(tail[i]);
            }

            return;
        }

        t.SpaceBefore = space;
        head.AddRange(tail);
    }

    /// <summary>The runs' text as one string (spaces included), for tests and matching.</summary>
    internal static string PlainText(List<SRun> runs)
    {
        var sb = new StringBuilder();
        foreach (SRun r in runs)
        {
            if (r.SpaceBefore && sb.Length > 0)
            {
                sb.Append(' ');
            }

            sb.Append(r.Text);
        }

        return sb.ToString();
    }

    internal static string Num(int n) => n.ToString(CultureInfo.InvariantCulture);
}
