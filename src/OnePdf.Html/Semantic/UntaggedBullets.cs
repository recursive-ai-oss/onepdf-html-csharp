using OnePdf.Text;

namespace OnePdf.Html;

// Bullets drawn as paths. A browser prints a list disc, circle or square as a small filled shape, not as a character, so the text layer has nothing
// at the start of the item. The shape is found among the page's paths: small, about as wide as it is high, level with the first line and a little
// to the left of its first word.
internal sealed partial class UntaggedBuilder
{
    // A bullet is between these sizes (points) and a fraction of the line's text size.
    private const double MinBulletSide = 1.2;
    private const double MaxBulletSide = 14;
    private const double MaxBulletOfSize = 0.9;

    // The shape ends at least this far before the word and at most this far (in text sizes).
    private const double BulletGapMin = 0.15;
    private const double BulletGapMax = 3.5;

    // At most this many candidate shapes are indexed: a page of small marks is a drawing or a map, not a list.
    private const int MaxBulletCandidates = 2000;

    private VectorMark[]? _bulletShapes;

    private VectorMark[] BulletShapes()
    {
        if (_bulletShapes is not null)
        {
            return _bulletShapes;
        }

        var list = new List<VectorMark>();
        foreach (VectorMark m in _objects.Marks)
        {
            if (m.Kind == MarkKind.Rule)
            {
                continue;
            }

            double w = m.Bounds.Right - m.Bounds.Left;
            double h = m.Bounds.Top - m.Bounds.Bottom;
            if (w < MinBulletSide || h < MinBulletSide || w > MaxBulletSide || h > MaxBulletSide || w > h * 1.7 || h > w * 1.7)
            {
                continue;
            }

            list.Add(m);
            if (list.Count > MaxBulletCandidates)
            {
                list.Clear();
                break;
            }
        }

        list.Sort(static (a, b) => a.Bounds.Right.CompareTo(b.Bounds.Right));
        _bulletShapes = [.. list];
        return _bulletShapes;
    }

    private bool TryVectorBullet(PdfHtmlTextLine line, out double left)
    {
        left = 0;
        VectorMark[] shapes = BulletShapes();
        if (shapes.Length == 0 || line.Words.Count < 1)
        {
            return false;
        }

        double size = LineProfile.Of(line).Size;
        double start = line.Words[0].Bounds.Left;
        double lo = start - BulletGapMax * size;
        double hi = start - BulletGapMin * size;
        int a = 0;
        int b = shapes.Length;
        while (a < b)
        {
            int mid = (a + b) >> 1;
            if (shapes[mid].Bounds.Right < lo)
            {
                a = mid + 1;
            }
            else
            {
                b = mid;
            }
        }

        for (int i = a; i < shapes.Length && shapes[i].Bounds.Right <= hi; i++)
        {
            PdfRectangle r = shapes[i].Bounds;
            double side = Math.Max(r.Right - r.Left, r.Top - r.Bottom);
            double centre = (r.Top + r.Bottom) / 2;
            if (side <= size * MaxBulletOfSize && centre >= line.Bounds.Bottom && centre <= line.Bounds.Top)
            {
                left = r.Left;
                return true;
            }
        }

        return false;
    }
}
