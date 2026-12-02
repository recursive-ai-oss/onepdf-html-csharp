namespace OnePdf.Html.Ocr;

/// <summary>When <see cref="OcrTextSource"/> recognises a page's text instead of using the PDF's own.</summary>
public enum OcrMode
{
    /// <summary>Never: every page uses the PDF's own text, whatever its quality.</summary>
    Never = 0,

    /// <summary>
    /// Only where the page's own text is missing or cannot be trusted: a scanned page (no text over a picture), garbled characters, or invisible text
    /// that does not lie on the page's ink. A page with usable text is never recognised.
    /// </summary>
    Auto = 1,

    /// <summary>Every page is recognised from its picture; the PDF's own text is used only where recognition fails.</summary>
    Always = 2,
}
