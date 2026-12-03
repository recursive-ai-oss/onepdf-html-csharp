namespace OnePdf.Html;

/// <summary>
/// The words a document spells out inside its lines, collected from the sampled pages, so a hyphen at the end of a line can be told apart: one that
/// breaks a word ("re-" and "trieval") goes, one that belongs to the word ("column-" and "averaged") stays. A typeset text carries the evidence itself, because
/// the same words come up elsewhere unbroken.
/// </summary>
internal sealed class TextVocabulary
{
    private const int MaxEntries = 200_000;
    private const int MinPart = 3;

    private readonly HashSet<string> _plain = new(StringComparer.Ordinal);
    private readonly HashSet<string> _hyphenated = new(StringComparer.Ordinal);

    /// <summary>Records a word of a line. Words that begin or end with a hyphen are pieces of a broken word and say nothing.</summary>
    internal void Add(string text)
    {
        if (text.Length < 2 || _plain.Count + _hyphenated.Count >= MaxEntries)
        {
            return;
        }

        int start = 0;
        int end = text.Length;
        while (start < end && !char.IsLetter(text[start]))
        {
            start++;
        }

        while (end > start && !char.IsLetter(text[end - 1]) && text[end - 1] != '-')
        {
            end--;
        }

        if (end - start < 2 || text[end - 1] == '-')
        {
            return;
        }

        string core = text[start..end].ToLowerInvariant();
        bool hyphen = false;
        foreach (char c in core)
        {
            if (c == '-')
            {
                hyphen = true;
            }
            else if (!char.IsLetter(c))
            {
                return;
            }
        }

        (hyphen ? _hyphenated : _plain).Add(core);
    }

    /// <summary>
    /// True when the hyphen between <paramref name="before"/> (the letters ahead of it) and <paramref name="after"/> (the letters after the line break) is part of
    /// the word. The spelling without a hyphen found elsewhere wins; then the spelling with one; then both halves being words of their own.
    /// </summary>
    internal bool KeepsHyphen(string before, string after)
    {
        string b = before.ToLowerInvariant();
        string a = after.ToLowerInvariant();
        if (b.Length == 0 || a.Length == 0)
        {
            return false;
        }

        if (b.Contains('-', StringComparison.Ordinal))
        {
            // A word that already has a hyphen in it is a chain of words ("end-to-end").
            return true;
        }

        if (_plain.Contains(b + a))
        {
            return false;
        }

        if (_hyphenated.Contains(b + "-" + a))
        {
            return true;
        }

        return b.Length >= MinPart && a.Length >= MinPart && _plain.Contains(b) && _plain.Contains(a);
    }
}
