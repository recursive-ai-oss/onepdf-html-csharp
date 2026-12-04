namespace OnePdf.Html;

/// <summary>How a run of text sits on its line.</summary>
internal enum RunKind : byte
{
    Normal = 0,
    Superscript = 1,
    Subscript = 2,
    Code = 3,
}

/// <summary>
/// A stretch of text with one style inside a paragraph. The text never starts with white space: the single space that separates it from the
/// previous run is <see cref="SpaceBefore"/>, so a link or an emphasis never swallows the gap around it.
/// </summary>
internal sealed class SRun
{
    internal string Text = string.Empty;

    internal bool SpaceBefore;

    internal bool Bold;

    internal bool Italic;

    internal RunKind Kind;

    /// <summary>The kept link target, or null.</summary>
    internal string? Href;

    /// <summary>A language tag different from the surrounding text, or null.</summary>
    internal string? Lang;

    /// <summary>"serif", "mono" or "sans" when the font family differs from the document's main one, else null.</summary>
    internal string? Family;

    /// <summary>The class of the web font face the run is set in, or null.</summary>
    internal string? Face;

    /// <summary>When set, the run is a note marker that links to the note with this id.</summary>
    internal string? NoteTarget;

    /// <summary>The id the note marker itself carries, so the note can link back.</summary>
    internal string? NoteSourceId;

    /// <summary>A small picture that sits in the text (a formula part, a symbol); the run holds an <c>img</c> node and no text.</summary>
    internal SNode? Inline;

    internal bool SameStyle(SRun o) =>
        Inline is null && o.Inline is null && Bold == o.Bold && Italic == o.Italic && Kind == o.Kind && Href == o.Href && Lang == o.Lang && Family == o.Family && Face == o.Face
        && NoteTarget is null && o.NoteTarget is null;
}

/// <summary>
/// One node of the page model the semantic emitter builds before it writes HTML. A node with a <see cref="Tag"/> becomes an element; an empty tag means
/// the node's runs are written straight into its parent (the text of a list item that also holds a nested list). Keeping the model apart from the DOM lets
/// two pages be joined before anything is serialised, so a paragraph that a page break cut in two is written once.
/// </summary>
internal sealed class SNode
{
    internal SNode(string tag) => Tag = tag;

    internal string Tag { get; set; }

    internal List<(string Name, string Value)>? Attrs { get; set; }

    internal List<SRun>? Runs { get; set; }

    internal List<SNode> Kids { get; } = [];

    /// <summary>For a table found on an untagged page: what the detector knew about it, so a table cut by a page break can be joined.</summary>
    internal PdfHtmlTable? Table { get; set; }

    /// <summary>The structure element a tagged node comes from; two nodes with the same key on neighbouring pages are one element.</summary>
    internal object? Key { get; set; }

    // Hints for joining untagged paragraphs and lists across a page break.
    internal bool OpenStart { get; set; }

    internal bool OpenEnd { get; set; }

    /// <summary>The last line runs to the right edge of its paragraph, so the text likely goes on.</summary>
    internal bool FullEnd { get; set; }

    /// <summary>The first character is a lower-case letter, so the text continues something.</summary>
    internal bool LowerStart { get; set; }

    /// <summary>The first character is an upper-case letter or a digit, so the text likely starts something new.</summary>
    internal bool StartsUpper { get; set; }

    /// <summary>Where the text this node holds first appears in the page's reading order (its first text block's index), or -1 when unknown. Used to put inferred content among tagged content.</summary>
    internal int Order { get; set; } = -1;

    /// <summary>The node is one entry of a column of short entries; it is never joined to its neighbours as cut text.</summary>
    internal bool Entry { get; set; }

    internal double Left { get; set; }

    internal double Right { get; set; }

    internal double Size { get; set; }

    /// <summary>For an ordered list: the number the next item would carry.</summary>
    internal int NextNumber { get; set; }

    internal SNode Set(string name, string value)
    {
        Attrs ??= [];
        for (int i = 0; i < Attrs.Count; i++)
        {
            if (Attrs[i].Name == name)
            {
                Attrs[i] = (name, value);
                return this;
            }
        }

        Attrs.Add((name, value));
        return this;
    }

    internal string? Get(string name)
    {
        if (Attrs is null)
        {
            return null;
        }

        foreach ((string n, string v) in Attrs)
        {
            if (n == name)
            {
                return v;
            }
        }

        return null;
    }

    internal bool IsHeading => Tag.Length == 2 && Tag[0] == 'h' && Tag[1] is >= '1' and <= '6';
}

/// <summary>What the model of one page holds, before page joining and rendering.</summary>
internal sealed class SPage
{
    internal List<SNode> Blocks { get; } = [];

    /// <summary>Header and footer text kept apart from the flow, so a paragraph can run past them.</summary>
    internal List<SNode> Header { get; } = [];

    internal List<SNode> Footer { get; } = [];

    /// <summary>The page's own aside blocks (annotations, notes that sit apart from the text).</summary>
    internal List<SNode> Asides { get; } = [];

    /// <summary>Style rules (web font faces) that the page's text refers to; written at the start of the page.</summary>
    internal string FontCss { get; set; } = string.Empty;

    /// <summary>The first line of the page's text when it stands alone in a paragraph at the top of the page, so the join can read it as a row of the table above.</summary>
    internal TopLine? TopLine { get; set; }
}

/// <summary>
/// The first line of a page, kept for the page join: a table that goes on with a single row has no table of its own on the later page, so the row is read
/// there as a paragraph. <see cref="Build"/> writes the row the way the page's tables are written.
/// </summary>
internal sealed class TopLine(SNode node, IReadOnlyList<PdfHtmlTextWord> words, bool alone, Func<PdfHtmlTable, SNode> build)
{
    /// <summary>The paragraph the line was written as.</summary>
    internal SNode Node { get; } = node;

    internal IReadOnlyList<PdfHtmlTextWord> Words { get; } = words;

    /// <summary>Nothing but running heads and feet stands on the page besides the line, so a table the row belongs to may go on after it.</summary>
    internal bool Alone { get; } = alone;

    internal Func<PdfHtmlTable, SNode> Build { get; } = build;
}
