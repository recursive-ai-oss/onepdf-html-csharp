namespace OnePdf.Html;

/// <summary>
/// Decides, before a page is drawn, whether drawing it is affordable. The drawing engine turns every stroked path into the outline of its segments, so the
/// time and memory of a page grow with the number of flattened stroke segments, and one very long path costs more memory than the same segments spread over
/// many paths. Paths that lie over themselves (a plot drawn as a staircase on a fine grid) are handled by the drawing engine without extra cost, so the
/// count of segments is all that is measured.
/// <para>
/// The decision is made from the page's own content and counted in whole numbers, never from a clock, so the same file gives the same output on every run
/// and machine. Filled paths and clips are not part of it: they are scan converted and stay cheap whatever their size.
/// </para>
/// </summary>
internal static class RasterBudget
{
    /// <summary>The most flattened segments all stroked paths of a page may have together (a curve counts as eight). Drawing a million takes about two seconds and 0.8 GB.</summary>
    internal const long MaxStrokeSegments = 1_000_000;

    /// <summary>
    /// The most flattened segments one stroked path may have. A single path of 100,000 segments draws in half a second with a third of a gigabyte; the memory
    /// of one path grows faster than its length, so a path of 250,000 already needs a gigabyte.
    /// </summary>
    internal const long MaxPathSegments = 100_000;

    /// <summary>Straight pieces a curve is measured as.</summary>
    private const int CurveSteps = 8;

    /// <summary>Counts what drawing the page would cost and returns the reason it should not be drawn, or null when it should.</summary>
    internal static string? Check(PdfPage page, CancellationToken cancellationToken) => Verdict(Measure(page, cancellationToken));

    /// <summary>The reason a page with this load should not be drawn, or null.</summary>
    internal static string? Verdict(in RasterLoad load)
    {
        if (load.WorstPathSegments > MaxPathSegments)
        {
            return $"a stroked path of the page has {load.WorstPathSegments} segments, over the limit of {MaxPathSegments} for drawing a page";
        }

        if (load.Segments > MaxStrokeSegments)
        {
            return $"the stroked paths of the page have {load.Segments} segments together, over the limit of {MaxStrokeSegments} for drawing a page";
        }

        return null;
    }

    /// <summary>Interprets the page into a device that only counts its stroked segments.</summary>
    internal static RasterLoad Measure(PdfPage page, CancellationToken cancellationToken)
    {
        var device = new MeasuringDevice();
        try
        {
            page.Interpret(device, new PdfInterpretOptions(), cancellationToken);
        }
        catch (PdfException)
        {
            // A page that cannot be interpreted is reported by the analysis; what was counted so far still says whether drawing it is safe.
        }

        return device.Load;
    }

    /// <summary>What the stroked paths of a page add up to.</summary>
    internal readonly record struct RasterLoad(long Segments, long WorstPathSegments);

    private sealed class MeasuringDevice : PdfDevice
    {
        private long _segments;
        private long _worst;

        internal RasterLoad Load => new(_segments, _worst);

        public override void StrokePath(in PdfPath path, in PdfGraphicsState state) => Count(path);

        public override void FillStrokePath(in PdfPath path, bool evenOdd, in PdfGraphicsState state) => Count(path);

        private void Count(in PdfPath path)
        {
            // Past a bound the verdict is already "too costly"; the rest of the page need not be counted.
            if (_segments > MaxStrokeSegments || _worst > MaxPathSegments)
            {
                return;
            }

            long n = 0;
            foreach (byte v in path.VerbBytes.Span)
            {
                switch ((PdfPathVerb)v)
                {
                    case PdfPathVerb.Line:
                    case PdfPathVerb.Close:
                        n++;
                        break;
                    case PdfPathVerb.Curve:
                        n += CurveSteps;
                        break;
                    default:
                        break;
                }
            }

            _segments += n;
            if (n > _worst)
            {
                _worst = n;
            }
        }
    }
}
