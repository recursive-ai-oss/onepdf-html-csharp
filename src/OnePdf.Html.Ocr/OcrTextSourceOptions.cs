namespace OnePdf.Html.Ocr;

/// <summary>Options of <see cref="OcrTextSource"/>.</summary>
public sealed class OcrTextSourceOptions
{
    /// <summary>When pages are recognised. Default <see cref="OcrMode.Auto"/>.</summary>
    public OcrMode Mode { get; init; } = OcrMode.Auto;

    /// <summary>
    /// The resolution, in dots per inch, a page is drawn at before it is read. Between 100 and 600; default 300, which is what the recognizer was
    /// trained for. A page whose picture would exceed <see cref="MaxPixels"/> is drawn at a lower resolution, and a diagnostic says so.
    /// </summary>
    public double RenderDpi { get; init; } = 300;

    /// <summary>The most pixels a page picture may have before the resolution is lowered. Default 40 million (a 300 dpi A3 page is 17 million).</summary>
    public long MaxPixels { get; init; } = 40_000_000;

    /// <summary>
    /// The languages the document is expected to be in, as BCP 47 tags (<c>en</c>, <c>de-CH</c>, <c>ru</c>). The recognizer reads Latin, Greek and Cyrillic
    /// script in one model, so the tags do not select a model: they let the source say so, instead of returning guesses, for a language written in a script the
    /// recognizer cannot read (Chinese, Japanese, Korean, Arabic, Hebrew, Indic scripts, Thai). When every tag names such a language, no page is recognised and
    /// each page that needs it gets a <c>ocr-language-unsupported</c> warning. Empty (the default) means no expectation.
    /// </summary>
    public IReadOnlyList<string> Languages { get; init; } = [];

    /// <summary>The most pages recognised at the same time, whatever the converter's own degree of parallelism. Default 2: a page picture and the recognizer's buffers take a few hundred megabytes.</summary>
    public int MaxConcurrentPages { get; init; } = 2;

    /// <summary>The threads one page's recognition may use. 0 (the default) lets the recognizer choose; the text does not depend on it.</summary>
    public int MaxDegreeOfParallelismPerPage { get; init; }

    /// <summary>Words the recognizer is less sure of than this (0 to 1, its calibrated confidence) are left out. Default 0: keep every word.</summary>
    public double MinWordConfidence { get; init; }

    /// <summary>
    /// The recognizer to use. Null (the default) loads the models bundled with <c>RecursiveAI.OneOcr.Models</c> the first time a page needs them and shares
    /// them between all pages of the source.
    /// </summary>
    public OneOcr.OcrEngine? Engine { get; init; }

    internal void Validate()
    {
        if (!Enum.IsDefined(Mode))
        {
            throw new ArgumentOutOfRangeException(nameof(Mode), Mode, "Not a defined mode.");
        }

        if (!(RenderDpi >= 100 && RenderDpi <= 600))
        {
            throw new ArgumentOutOfRangeException(nameof(RenderDpi), RenderDpi, "RenderDpi must be between 100 and 600.");
        }

        if (MaxPixels < 1_000_000 || MaxPixels > (1L << 27))
        {
            throw new ArgumentOutOfRangeException(nameof(MaxPixels), MaxPixels, "MaxPixels must be between 1 million and 134217728.");
        }

        if (MaxConcurrentPages is < 1 or > 64)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxConcurrentPages), MaxConcurrentPages, "MaxConcurrentPages must be between 1 and 64.");
        }

        if (MaxDegreeOfParallelismPerPage < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxDegreeOfParallelismPerPage), MaxDegreeOfParallelismPerPage, "Must not be negative.");
        }

        if (!(MinWordConfidence >= 0 && MinWordConfidence <= 1))
        {
            throw new ArgumentOutOfRangeException(nameof(MinWordConfidence), MinWordConfidence, "MinWordConfidence must be between 0 and 1.");
        }

        ArgumentNullException.ThrowIfNull(Languages);
        foreach (string tag in Languages)
        {
            if (!LanguageTags.IsWellFormed(tag))
            {
                throw new ArgumentException($"'{tag}' is not a language tag (expected something like 'en', 'de-CH' or 'zh-Hans').", nameof(Languages));
            }
        }
    }
}
