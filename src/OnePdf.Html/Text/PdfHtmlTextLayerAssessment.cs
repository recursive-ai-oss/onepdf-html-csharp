using OnePdf.Text;

namespace OnePdf.Html;

/// <summary>What the converter concluded about a page's own text.</summary>
public enum PdfHtmlTextLayerVerdict
{
    /// <summary>The page's text can be used as it is.</summary>
    Usable = 0,

    /// <summary>There is no text and nothing to read: no picture on the page, or a picture with next to no ink on it.</summary>
    Empty = 1,

    /// <summary>The page has no text, but a picture with ink on it: a scan, which needs its text recognised.</summary>
    NoText = 2,

    /// <summary>There is text, but its characters cannot be trusted (replacement or private-use characters, mojibake, words that are not words).</summary>
    Garbled = 3,

    /// <summary>There is invisible text over a picture, but the picture has no ink where the text claims to be.</summary>
    Misplaced = 4,
}

/// <summary>The outcome of <see cref="PdfHtmlTextSources.Assess"/>: a verdict and the stable code of the rule that decided it.</summary>
public sealed class PdfHtmlTextLayerAssessment
{
    internal PdfHtmlTextLayerAssessment(PdfHtmlTextLayerVerdict verdict, string code, string message)
    {
        Verdict = verdict;
        Code = code;
        Message = message;
    }

    /// <summary>The verdict.</summary>
    public PdfHtmlTextLayerVerdict Verdict { get; }

    /// <summary>
    /// A stable code naming the rule: <c>text-layer-ok</c>, <c>empty-page</c>, <c>scanned-page</c>, <c>replacement-characters</c>, <c>private-use-characters</c>,
    /// <c>mojibake</c>, <c>unreadable-words</c>, <c>implausible-letters</c> or <c>text-off-ink</c>.
    /// </summary>
    public string Code { get; }

    /// <summary>A sentence for a diagnostic.</summary>
    public string Message { get; }

    /// <summary>True when the page's own text is good enough to use (verdict <see cref="PdfHtmlTextLayerVerdict.Usable"/>).</summary>
    public bool IsUsable => Verdict == PdfHtmlTextLayerVerdict.Usable;

    /// <summary>True when text recognised from the page's picture would add something: a scanned page, garbled text or misplaced text.</summary>
    public bool NeedsRecognition => Verdict is PdfHtmlTextLayerVerdict.NoText or PdfHtmlTextLayerVerdict.Garbled or PdfHtmlTextLayerVerdict.Misplaced;
}

/// <summary>
/// The rules that decide whether a page's own text is used. They are deterministic, need no model and look at the page's text first; a picture is drawn
/// (at most 2 million pixels) only for a page with no text, or whose text is all invisible.
/// </summary>
public static partial class PdfHtmlTextSources
{
    // Share of the letters that may be replacement characters, private-use code points or control characters before the text is called garbled.
    private const int BadCharacterPercent = 20;

    // Share of words that mix digits into letters or change case inside the word. Text shown through a font whose character codes are offset
    // glyph numbers reads like "7KLV" for "This": about every word looks like that.
    private const int OddWordPercent = 50;

    private const int MaxDistinctWords = 50_000;

    // The vowel share of Latin, Greek and Cyrillic letters in running text lies between about 0.3 and 0.55 in the languages those scripts write.
    // A page of at least this many such letters outside 0.24..0.68 is not text in any of them.
    private const int MinLettersForVowelTest = 120;

    // Share of invisible text that must stand on ink, and the pixel budget of the check.
    private const double InkWordShare = 0.5;
    private const int MaxWordsChecked = 200;
    private const double CheckPixels = 2_000_000;

    // Pictures with fewer samples than this (64 by 64) cannot be a scanned page.
    private const long MinPictureSamples = 4096;

    // A textless page counts as a scan when at least this share of its pixels differs from the paper.
    private const double MinPageInk = 0.002;

    /// <summary>
    /// Decides whether a page's own text can be used. Cheap rules first: no text; replacement, private-use and control characters; mojibake; words that mix
    /// digits and case; letter statistics that no language has. Invisible text (a previous recognition pass under a scan) must also stand on ink in a
    /// picture of the page.
    /// </summary>
    /// <param name="request">The page, as given to a text source.</param>
    /// <param name="cancellationToken">Cancels the picture check.</param>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is null.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public static PdfHtmlTextLayerAssessment Assess(PdfHtmlTextRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        TextStats s = TextStats.Of(request.TextLayer);
        if (s.Letters == 0)
        {
            return AssessTextless(request, cancellationToken);
        }

        PdfHtmlTextLayerAssessment? text = JudgeText(s);
        if (text is not null)
        {
            return text;
        }

        // A layer made only of invisible text is somebody's earlier recognition of the picture under it. It stands only if the picture agrees.
        // Without a picture there is nothing to disagree with.
        if (s.Words > 0 && s.InvisibleWords * 5 >= s.Words * 4 && HasPicture(request.Page))
        {
            PageInk? ink = PageInk.Draw(request, cancellationToken);
            if (ink is not null && !ink.Agrees(request.TextLayer, cancellationToken))
            {
                return new PdfHtmlTextLayerAssessment(PdfHtmlTextLayerVerdict.Misplaced, "text-off-ink",
                    "the invisible text on the page does not lie on the ink of the page's picture");
            }
        }

        return Ok;
    }

    private static PdfHtmlTextLayerAssessment Ok { get; } = new(PdfHtmlTextLayerVerdict.Usable, "text-layer-ok", "the page's own text is usable");

    private static PdfHtmlTextLayerAssessment AssessTextless(PdfHtmlTextRequest request, CancellationToken cancellationToken)
    {
        if (!HasPicture(request.Page))
        {
            return new PdfHtmlTextLayerAssessment(PdfHtmlTextLayerVerdict.Empty, "empty-page", "the page has no text and no picture");
        }

        PageInk? ink = PageInk.Draw(request, cancellationToken);
        if (ink is null || ink.InkShare < MinPageInk)
        {
            return new PdfHtmlTextLayerAssessment(PdfHtmlTextLayerVerdict.Empty, "empty-page", "the page has no text and its picture has next to no ink");
        }

        return new PdfHtmlTextLayerAssessment(PdfHtmlTextLayerVerdict.NoText, "scanned-page", "the page has no text layer over a picture with ink on it");
    }

    private static PdfHtmlTextLayerAssessment? JudgeText(in TextStats s)
    {
        if (s.Bad * 100 > s.Letters * BadCharacterPercent)
        {
            return s.Replacement >= s.PrivateUse
                ? new PdfHtmlTextLayerAssessment(PdfHtmlTextLayerVerdict.Garbled, "replacement-characters", "the page's text has many replacement or control characters, so its characters are unknown")
                : new PdfHtmlTextLayerAssessment(PdfHtmlTextLayerVerdict.Garbled, "private-use-characters", "the page's text is mostly private-use code points, so its characters are unknown");
        }

        if (s.GlyphsWithoutText * 100 > s.Glyphs * BadCharacterPercent && s.Glyphs > 0)
        {
            return new PdfHtmlTextLayerAssessment(PdfHtmlTextLayerVerdict.Garbled, "replacement-characters", "many glyphs on the page have no Unicode value");
        }

        if (s.MojibakePairs * 10 > s.Letters)
        {
            return new PdfHtmlTextLayerAssessment(PdfHtmlTextLayerVerdict.Garbled, "mojibake", "the page's text looks like UTF-8 read as a single-byte encoding");
        }

        // Digits among capitals are also what a table of identifiers looks like, so this needs the page to have almost no lowercase letters
        // (offset glyph numbers turn lowercase text into capitals, digits and signs).
        if (s.Words >= 8 && s.OddWords * 100 > s.Words * OddWordPercent && s.LowerLetters * 10 < s.LatinishLetters)
        {
            return new PdfHtmlTextLayerAssessment(PdfHtmlTextLayerVerdict.Garbled, "unreadable-words", "most words on the page mix digits and capitals into letters, as text from a wrong character map does");
        }

        // Words run together: the letters sit in words of 25 letters or more, which no running text has in bulk.
        if (s.LatinishLetters >= MinLettersForVowelTest && s.LongWordLetters * 100 > s.LatinishLetters * 40)
        {
            return new PdfHtmlTextLayerAssessment(PdfHtmlTextLayerVerdict.Garbled, "unreadable-words", "the page's words are far longer than any language's, as text from a wrong character map is");
        }

        // Words with no vowel at all are rare in every language written in these scripts; a wrong map makes about a third of the words like that.
        if (s.WordsOfFour >= 20 && s.VowellessWords * 100 > s.WordsOfFour * 15)
        {
            return new PdfHtmlTextLayerAssessment(PdfHtmlTextLayerVerdict.Garbled, "implausible-letters", "many words on the page have no vowel, as text from a wrong character map does");
        }

        // A page with no lowercase letter at all: its capitals-only words are the text (a heading font, or lowercase text shown through offset glyph numbers).
        long vowelCount = s.VowelLetters;
        long consonantCount = s.ConsonantLetters;
        if (s.LowerLetters == 0)
        {
            vowelCount += s.CapsVowels;
            consonantCount += s.CapsConsonants;
        }

        if (vowelCount + consonantCount >= MinLettersForVowelTest)
        {
            long all = vowelCount + consonantCount;
            if (vowelCount * 100 < all * 24 || vowelCount * 100 > all * 68)
            {
                return new PdfHtmlTextLayerAssessment(PdfHtmlTextLayerVerdict.Garbled, "implausible-letters", "the letters on the page occur in proportions no language has, as text from a wrong character map does");
            }
        }

        return null;
    }

    /// <summary>True when the page's resources hold an image, directly or through one level of form XObjects.</summary>
    private static bool HasPicture(PdfPage page)
    {
        try
        {
            PdfDictionary? xo = page.Resources.GetDictionary("XObject");
            if (xo is null)
            {
                return false;
            }

            int seen = 0;
            foreach (string key in xo.Keys)
            {
                if (++seen > 4096)
                {
                    break;
                }

                if (xo.Get(key) is not PdfStream s)
                {
                    continue;
                }

                string? subtype = s.Dictionary.GetName("Subtype");
                if (subtype == "Image" && CanHoldText(s))
                {
                    return true;
                }

                if (subtype == "Form" && s.Dictionary.GetDictionary("Resources")?.GetDictionary("XObject") is { } inner)
                {
                    int innerSeen = 0;
                    foreach (string k2 in inner.Keys)
                    {
                        if (++innerSeen > 4096)
                        {
                            break;
                        }

                        if (inner.Get(k2) is PdfStream s2 && s2.Dictionary.GetName("Subtype") == "Image" && CanHoldText(s2))
                        {
                            return true;
                        }
                    }
                }
            }
        }
        catch (PdfFormatException)
        {
            // A damaged resource dictionary: nothing to say about pictures, so the page is treated as having none.
        }

        return false;
    }

    /// <summary>
    /// False for an image too small to carry a page of text: a colour swatch, a bullet or a rule drawn as a picture. A page whose only pictures are of
    /// that size is not a scan, so it is neither drawn for the ink check nor read by a recogniser.
    /// </summary>
    private static bool CanHoldText(PdfStream image)
    {
        long w = image.Dictionary.GetInt("Width", 0);
        long h = image.Dictionary.GetInt("Height", 0);
        return w * h >= MinPictureSamples;
    }

    /// <summary>Counts over the text of one page.</summary>
    private readonly record struct TextStats(long Letters, long Bad, long Replacement, long PrivateUse, long MojibakePairs, long Words, long OddWords, long InvisibleWords,
        long VowelLetters, long ConsonantLetters, long Glyphs, long GlyphsWithoutText, long LatinishLetters, long LongWordLetters, long WordsOfFour, long VowellessWords, long LowerLetters, long CapsVowels, long CapsConsonants)
    {
        internal static TextStats Of(PdfPageText layer)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            long letters = 0, bad = 0, repl = 0, pua = 0, moji = 0, words = 0, odd = 0, invisible = 0, vowels = 0, consonants = 0, latinish = 0, longLetters = 0, wordsOfFour = 0, vowelless = 0, lower = 0, capsVowels = 0, capsConsonants = 0;
            foreach (PdfTextBlock block in layer.Blocks)
            {
                foreach (PdfTextLine line in block.Lines)
                {
                    foreach (PdfTextWord word in line.Words)
                    {
                        string t = word.Text;
                        if (t.Length == 0)
                        {
                            continue;
                        }

                        words++;
                        if (!word.IsVisible)
                        {
                            invisible++;
                        }

                        bool hasLetter = false, hasDigit = false, caseFlip = false, lowerBefore = false, otherScript = false, anyLower = false;
                        long wordVowels = 0, wordConsonants = 0;
                        for (int i = 0; i < t.Length; i++)
                        {
                            char c = t[i];
                            if (char.IsWhiteSpace(c))
                            {
                                continue;
                            }

                            letters++;
                            if (c == '\uFFFD' || char.IsControl(c))
                            {
                                bad++;
                                repl++;
                            }
                            else if (c is >= '\uE000' and <= '\uF8FF')
                            {
                                bad++;
                                pua++;
                            }
                            else if (i + 1 < t.Length && IsMojibakeLead(c) && IsMojibakeTail(t[i + 1]))
                            {
                                moji++;
                            }

                            if (char.IsLetter(c))
                            {
                                hasLetter = true;
                                if (char.IsUpper(c) && lowerBefore)
                                {
                                    caseFlip = true;
                                }

                                lowerBefore = char.IsLower(c);
                                if (lowerBefore)
                                {
                                    anyLower = true;
                                    lower++;
                                }

                                if (!IsCasedAlphabetic(c))
                                {
                                    otherScript = true;
                                }
                                else
                                {
                                    if (IsVowel(c))
                                    {
                                        wordVowels++;
                                    }
                                    else
                                    {
                                        wordConsonants++;
                                    }
                                }
                            }
                            else
                            {
                                lowerBefore = false;
                                if (char.IsDigit(c))
                                {
                                    hasDigit = true;
                                }
                            }
                        }

                        long cased = wordVowels + wordConsonants;
                        latinish += cased;
                        if (cased >= 25)
                        {
                            longLetters += cased;
                        }

                        // Statistics over letters count each distinct word once, so a table that repeats a code on every row does not dominate them,
                        // and leave out words in capitals only: codes and acronyms (KDFW, BNPL) are not made of syllables.
                        if (cased >= 3 && !anyLower && seen.Count < MaxDistinctWords && seen.Add(t.ToLowerInvariant()))
                        {
                            capsVowels += wordVowels;
                            capsConsonants += wordConsonants;
                        }

                        if (cased >= 3 && anyLower && seen.Count < MaxDistinctWords && seen.Add(t.ToLowerInvariant()))
                        {
                            vowels += wordVowels;
                            consonants += wordConsonants;
                            if (cased >= 4)
                            {
                                wordsOfFour++;
                                if (wordVowels == 0)
                                {
                                    vowelless++;
                                }
                            }
                        }

                        if (hasLetter && !otherScript && (hasDigit || caseFlip) && t.Length >= 3)
                        {
                            odd++;
                        }
                    }
                }
            }

            long glyphs = 0, noText = 0;
            foreach (PdfTextGlyph g in layer.Glyphs)
            {
                glyphs++;
                if (g.Text.Length == 0 || g.Text == "\uFFFD")
                {
                    noText++;
                }
            }

            return new TextStats(letters, bad, repl, pua, moji, words, odd, invisible, vowels, consonants, glyphs, noText, latinish, longLetters, wordsOfFour, vowelless, lower, capsVowels, capsConsonants);
        }

        private static bool IsCasedAlphabetic(char c) => char.IsLetter(c) && (char.IsUpper(c) || char.IsLower(c)) && IsLatinGreekCyrillic(c);

        private static bool IsLatinGreekCyrillic(char c) => c <= '\u024F' || c is >= '\u0370' and <= '\u03FF' || c is >= '\u0400' and <= '\u04FF' || c is >= '\u1E00' and <= '\u1EFF';

        private static bool IsVowel(char c)
        {
            char l = char.ToLowerInvariant(c);
            if (l is 'a' or 'e' or 'i' or 'o' or 'u' or 'y')
            {
                return true;
            }

            // Accented Latin vowels and the vowels of Greek and Cyrillic.
            return l is >= '\u00E0' and <= '\u00E5' or >= '\u00E8' and <= '\u00EF' or >= '\u00F2' and <= '\u00F6' or >= '\u00F9' and <= '\u00FD' or '\u00FF'
                or >= '\u0101' and <= '\u0105' or >= '\u0113' and <= '\u011B' or >= '\u0129' and <= '\u0131' or >= '\u014D' and <= '\u0151' or >= '\u0169' and <= '\u0173'
                or >= '\u1EA1' and <= '\u1EF9'
                or '\u03B1' or '\u03AC' or '\u03B5' or '\u03AD' or '\u03B7' or '\u03AE' or '\u03B9' or '\u03AF' or '\u03CA' or '\u03BF' or '\u03CC' or '\u03C5' or '\u03CD' or '\u03CB' or '\u03C9' or '\u03CE'
                or '\u0430' or '\u0435' or '\u0451' or '\u0438' or '\u043E' or '\u0443' or '\u044B' or '\u044D' or '\u044E' or '\u044F' or '\u0454' or '\u0456' or '\u0457';
        }

        // UTF-8 bytes read as Latin-1 or Windows-1252 give a lead letter (A-tilde, A-circumflex, a-circumflex, i-diaeresis, E-with-stroke pairs for Cyrillic)
        // followed by a character from the continuation range 0x80..0xBF as that encoding shows it.
        private static bool IsMojibakeLead(char c) => c is '\u00C2' or '\u00C3' or '\u00E2' or '\u00EF' or '\u00D0' or '\u00D1';

        private static bool IsMojibakeTail(char c) =>
            c is >= '\u0080' and <= '\u00BF' or '\u20AC' or '\u201A' or '\u0192' or '\u201E' or '\u2026' or '\u2020' or '\u2021' or '\u02C6' or '\u2030' or '\u0160' or '\u2039' or '\u0152'
                or '\u017D' or '\u2018' or '\u2019' or '\u201C' or '\u201D' or '\u2022' or '\u2013' or '\u2014' or '\u02DC' or '\u2122' or '\u0161' or '\u203A' or '\u0153' or '\u017E' or '\u0178';
    }

    /// <summary>A small grey picture of the page, to see where the ink is.</summary>
    private sealed class PageInk
    {
        private readonly byte[] _gray;
        private readonly int _width;
        private readonly int _height;
        private readonly double _pxPerPtX;
        private readonly double _pxPerPtY;
        private readonly double _pageHeight;
        private readonly int _paper;

        private PageInk(byte[] gray, int width, int height, double pageWidth, double pageHeight)
        {
            _gray = gray;
            _width = width;
            _height = height;
            _pxPerPtX = width / pageWidth;
            _pxPerPtY = height / pageHeight;
            _pageHeight = pageHeight;
            _paper = Paper(gray);
            long ink = 0;
            foreach (byte v in gray)
            {
                if (IsInk(v))
                {
                    ink++;
                }
            }

            InkShare = gray.Length == 0 ? 0 : (double)ink / gray.Length;
        }

        /// <summary>The share of pixels that differ from the paper.</summary>
        internal double InkShare { get; }

        internal static PageInk? Draw(PdfHtmlTextRequest request, CancellationToken cancellationToken)
        {
            double area = request.Width * request.Height / (72.0 * 72.0);
            if (!(area > 0) || !double.IsFinite(area))
            {
                return null;
            }

            double dpi = Math.Min(72.0, 72.0 * Math.Sqrt(CheckPixels / (area * 72.0 * 72.0)));
            if (dpi < 4)
            {
                return null;
            }

            try
            {
                OneImage.Image image = request.RenderPage(dpi, cancellationToken);
                OneImage.Image grey = image.ConvertTo(OneImage.PixelFormat.Gray8);
                OneImage.Gray8[] px = grey.ToArray<OneImage.Gray8>(cancellationToken: cancellationToken);
                var bytes = new byte[px.Length];
                for (int i = 0; i < px.Length; i++)
                {
                    bytes[i] = px[i].V;
                }

                return new PageInk(bytes, grey.Width, grey.Height, request.Width, request.Height);
            }
            catch (OneImage.ImageException)
            {
                return null;
            }
        }

        /// <summary>True when enough of the sampled words lie on ink.</summary>
        internal bool Agrees(PdfPageText layer, CancellationToken cancellationToken)
        {
            var boxes = new List<PdfRectangle>();
            foreach (PdfTextBlock block in layer.Blocks)
            {
                foreach (PdfTextLine line in block.Lines)
                {
                    foreach (PdfTextWord w in line.Words)
                    {
                        if (w.Text.Length > 0 && !w.Bounds.IsEmpty)
                        {
                            boxes.Add(w.Bounds);
                        }
                    }
                }
            }

            if (boxes.Count == 0)
            {
                return true;
            }

            int step = Math.Max(1, boxes.Count / MaxWordsChecked);
            int checkedWords = 0;
            int onInk = 0;
            for (int i = 0; i < boxes.Count; i += step)
            {
                cancellationToken.ThrowIfCancellationRequested();
                checkedWords++;
                if (HasInk(boxes[i]))
                {
                    onInk++;
                }
            }

            return onInk >= checkedWords * InkWordShare;
        }

        private bool HasInk(PdfRectangle box)
        {
            int x0 = Math.Max(0, (int)Math.Floor(box.Left * _pxPerPtX));
            int x1 = Math.Min(_width, (int)Math.Ceiling(box.Right * _pxPerPtX));
            int y0 = Math.Max(0, (int)Math.Floor((_pageHeight - box.Top) * _pxPerPtY));
            int y1 = Math.Min(_height, (int)Math.Ceiling((_pageHeight - box.Bottom) * _pxPerPtY));
            if (x1 <= x0)
            {
                if (x0 >= _width)
                {
                    return false;
                }

                x1 = x0 + 1;
            }

            if (y1 <= y0)
            {
                if (y0 >= _height)
                {
                    return false;
                }

                y1 = y0 + 1;
            }

            long total = (long)(x1 - x0) * (y1 - y0);
            long ink = 0;
            for (int y = y0; y < y1; y++)
            {
                int row = y * _width;
                for (int x = x0; x < x1; x++)
                {
                    if (IsInk(_gray[row + x]))
                    {
                        ink++;
                    }
                }
            }

            return ink * 100 >= total * 3;
        }

        private bool IsInk(byte v) => Math.Abs(v - _paper) >= 64;

        // The paper is the most common grey level, so a dark page with light text works the same as a light one.
        private static int Paper(byte[] gray)
        {
            var hist = new int[32];
            foreach (byte v in gray)
            {
                hist[v >> 3]++;
            }

            int best = 0;
            for (int i = 1; i < hist.Length; i++)
            {
                if (hist[i] > hist[best])
                {
                    best = i;
                }
            }

            return (best << 3) + 4;
        }
    }
}
