namespace OnePdf.Html;

/// <summary>
/// Decides, before a page is drawn, whether drawing it is affordable. The drawing engine turns every stroked path into the union of the outlines of its
/// segments. Where a stroke lies over itself many times (a plot drawn as a staircase on a fine grid, a hatching made of one long zigzag, a path of
/// thousands of tiny segments much shorter than the line is wide) that union takes minutes and gigabytes, and the cost does not follow the number of
/// segments alone: a smooth path of 16,000 segments draws in a second, a staircase of 6,000 in sixteen.
/// <para>
/// The decision is made from the page's own content and counted in whole numbers, never from a clock, so the same file gives the same output on every run
/// and machine. A stroked path is laid over a grid whose cells are as wide as the line (at least half a point); the path's <i>work</i> is the sum over
/// cells of the square of the number of its segments that touch the cell, which estimates how many pairs of outlines have to be resolved against each
/// other. Filled paths and clips are not part of it: they are scan converted and stay cheap whatever their size.
/// </para>
/// </summary>
internal static class RasterBudget
{
    /// <summary>The most flattened segments all stroked paths of a page may have together (a curve counts as eight).</summary>
    internal const long MaxStrokeSegments = 400_000;

    /// <summary>
    /// The most work one stroked path may have (see the type description). A staircase of 1,500 points has 65,000 and draws in a fraction of a second,
    /// one of 3,000 has 130,000 and takes about two seconds, one of 6,000 has 260,000 and takes sixteen; the heaviest pages of a corpus of ten thousand
    /// files, which took a minute and two gigabytes, had a million or more.
    /// </summary>
    internal const long MaxPathWork = 100_000;

    /// <summary>The most grid cells one page's strokes may visit before the page counts as too complex to measure further.</summary>
    internal const long MaxCellVisits = 4_000_000;

    /// <summary>The narrowest grid cell, in points: a hairline whose tiny segments lie close together still counts as overlapping.</summary>
    private const double MinCell = 0.5;

    /// <summary>Straight pieces a curve is measured as.</summary>
    private const int CurveSteps = 8;

    /// <summary>The most places along one segment that are put on the grid; a long straight line crosses many cells but overlaps little.</summary>
    private const int MaxSamplesPerSegment = 32;

    /// <summary>Counts what drawing the page would cost and returns the reason it should not be drawn, or null when it should.</summary>
    internal static string? Check(PdfPage page, CancellationToken cancellationToken) => Verdict(Measure(page, cancellationToken));

    /// <summary>The reason a page with this load should not be drawn, or null.</summary>
    internal static string? Verdict(in RasterLoad load)
    {
        if (load.TooComplex)
        {
            return $"the strokes of the page cover more than {MaxCellVisits} places on the page's grid, more than a page is drawn with";
        }

        if (load.Segments > MaxStrokeSegments)
        {
            return $"the stroked paths of the page have {load.Segments} segments together, over the limit of {MaxStrokeSegments} for drawing a page";
        }

        if (load.MaxPathWork > MaxPathWork)
        {
            return $"a stroked path of {load.WorstPathSegments} segments lies over itself so often (work {load.MaxPathWork}, limit {MaxPathWork}) that drawing the page is too costly";
        }

        return null;
    }

    /// <summary>Interprets the page into a device that only measures its stroked paths.</summary>
    internal static RasterLoad Measure(PdfPage page, CancellationToken cancellationToken)
    {
        var device = new MeasuringDevice();
        try
        {
            page.Interpret(device, new PdfInterpretOptions(), cancellationToken);
        }
        catch (PdfException)
        {
            // A page that cannot be interpreted is reported by the analysis; what was measured so far still says whether drawing it is safe.
        }

        return device.Load;
    }

    /// <summary>What the stroked paths of a page add up to.</summary>
    internal readonly record struct RasterLoad(long Segments, long MaxPathWork, int WorstPathSegments, bool TooComplex);

    private sealed class MeasuringDevice : PdfDevice
    {
        private readonly Dictionary<long, int> _cells = [];
        private long _segments;
        private long _visits;
        private long _maxWork;
        private int _worstSegments;
        private bool _tooComplex;

        internal RasterLoad Load => new(_segments, _maxWork, _worstSegments, _tooComplex);

        public override void StrokePath(in PdfPath path, in PdfGraphicsState state) => Measure(path, state);

        public override void FillStrokePath(in PdfPath path, bool evenOdd, in PdfGraphicsState state) => Measure(path, state);

        private void Measure(in PdfPath path, in PdfGraphicsState state)
        {
            // Past a bound the verdict is already "too costly"; the rest of the page need not be counted.
            if (_tooComplex || _segments > MaxStrokeSegments)
            {
                return;
            }

            PdfMatrix m = state.Ctm;
            double scale = Math.Sqrt(Math.Abs((m.A * m.D) - (m.B * m.C)));
            double cell = Math.Max(state.LineWidth * scale, MinCell);
            if (!(cell > 0) || double.IsInfinity(cell))
            {
                cell = MinCell;
            }

            _cells.Clear();
            long before = _segments;
            ReadOnlySpan<byte> verbs = path.VerbBytes.Span;
            ReadOnlySpan<double> pts = path.Points.Span;
            int p = 0;
            double startX = 0, startY = 0, curX = 0, curY = 0;
            foreach (byte v in verbs)
            {
                switch ((PdfPathVerb)v)
                {
                    case PdfPathVerb.Move:
                        if (p + 2 > pts.Length)
                        {
                            goto done;
                        }

                        (curX, curY) = Map(m, pts[p], pts[p + 1]);
                        startX = curX;
                        startY = curY;
                        p += 2;
                        break;
                    case PdfPathVerb.Line:
                        {
                            if (p + 2 > pts.Length)
                            {
                                goto done;
                            }

                            (double x, double y) = Map(m, pts[p], pts[p + 1]);
                            p += 2;
                            Segment(curX, curY, x, y, cell);
                            curX = x;
                            curY = y;
                            break;
                        }

                    case PdfPathVerb.Curve:
                        {
                            if (p + 6 > pts.Length)
                            {
                                goto done;
                            }

                            (double x1, double y1) = Map(m, pts[p], pts[p + 1]);
                            (double x2, double y2) = Map(m, pts[p + 2], pts[p + 3]);
                            (double x3, double y3) = Map(m, pts[p + 4], pts[p + 5]);
                            p += 6;
                            double px = curX, py = curY;
                            for (int i = 1; i <= CurveSteps; i++)
                            {
                                double t = (double)i / CurveSteps;
                                double u = 1 - t;
                                double x = (u * u * u * curX) + (3 * u * u * t * x1) + (3 * u * t * t * x2) + (t * t * t * x3);
                                double y = (u * u * u * curY) + (3 * u * u * t * y1) + (3 * u * t * t * y2) + (t * t * t * y3);
                                Segment(px, py, x, y, cell);
                                px = x;
                                py = y;
                            }

                            curX = x3;
                            curY = y3;
                            break;
                        }

                    default:
                        Segment(curX, curY, startX, startY, cell);
                        curX = startX;
                        curY = startY;
                        break;
                }

                if (_tooComplex)
                {
                    return;
                }
            }

        done:
            long work = 0;
            foreach (int c in _cells.Values)
            {
                work += (long)c * c;
            }

            if (work > _maxWork)
            {
                _maxWork = work;
                _worstSegments = (int)Math.Min(_segments - before, int.MaxValue);
            }
        }

        private static (double X, double Y) Map(PdfMatrix m, double x, double y) => ((m.A * x) + (m.C * y) + m.E, (m.B * x) + (m.D * y) + m.F);

        private void Segment(double x0, double y0, double x1, double y1, double cell)
        {
            _segments++;
            if (!double.IsFinite(x0) || !double.IsFinite(y0) || !double.IsFinite(x1) || !double.IsFinite(y1))
            {
                return;
            }

            double len = Math.Sqrt(((x1 - x0) * (x1 - x0)) + ((y1 - y0) * (y1 - y0)));
            int n = (int)Math.Min(len / (cell * 0.5), MaxSamplesPerSegment);
            long last = long.MinValue;
            for (int i = 0; i <= n; i++)
            {
                double t = n == 0 ? 0 : (double)i / n;
                long ix = Cell(x0 + ((x1 - x0) * t), cell);
                long iy = Cell(y0 + ((y1 - y0) * t), cell);
                long key = (ix << 32) ^ (iy & 0xFFFFFFFFL);
                if (key == last)
                {
                    continue;
                }

                last = key;
                if (++_visits > MaxCellVisits)
                {
                    _tooComplex = true;
                    return;
                }

                _cells.TryGetValue(key, out int c);
                _cells[key] = c + 1;
            }
        }

        // Coordinates far outside any page are held to a range whose cell numbers fit the key.
        private static long Cell(double v, double cell) => (long)Math.Floor(Math.Clamp(v, -1e9, 1e9) / cell);
    }
}
