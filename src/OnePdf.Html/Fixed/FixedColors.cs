using System.Globalization;
using System.Text;

namespace OnePdf.Html;

/// <summary>Colour conversion to sRGB for the vector and image output.</summary>
internal static class FixedColors
{
    /// <summary>The colour as sRGB bytes. Pattern colours have no solid colour; they give black.</summary>
    internal static (byte R, byte G, byte B) ToRgb(in PdfColor c) => ToRgb(c.Space, c.C0, c.C1, c.C2, c.C3);

    internal static (byte R, byte G, byte B) ToRgb(PdfColorSpace space, double c0, double c1, double c2, double c3)
    {
        PdfColorSpace s = space.FinalSpace;
        switch (s.Kind)
        {
            case PdfColorSpaceKind.DeviceGray:
            case PdfColorSpaceKind.CalGray:
                byte g = Byte(c0);
                return (g, g, g);
            case PdfColorSpaceKind.DeviceRgb:
            case PdfColorSpaceKind.CalRgb:
                return (Byte(c0), Byte(c1), Byte(c2));
            case PdfColorSpaceKind.DeviceCmyk:
                return Cmyk(c0, c1, c2, c3);
            case PdfColorSpaceKind.Lab:
                return Lab(s, c0, c1, c2);
            case PdfColorSpaceKind.IccBased:
                return s.ComponentCount switch
                {
                    1 => ToRgb(PdfColorSpace.Gray, c0, 0, 0, 0),
                    4 => Cmyk(c0, c1, c2, c3),
                    _ => (Byte(c0), Byte(c1), Byte(c2)),
                };
            default:
                return (0, 0, 0);
        }
    }

    internal static (byte R, byte G, byte B) Cmyk(double c, double m, double y, double k)
    {
        c = Clamp01(c);
        m = Clamp01(m);
        y = Clamp01(y);
        k = Clamp01(k);
        return (Byte((1 - c) * (1 - k)), Byte((1 - m) * (1 - k)), Byte((1 - y) * (1 - k)));
    }

    // CIE L*a*b* (ISO 32000-2 8.6.5.4) with a D50 white, converted by the Bradford-adapted sRGB matrix.
    private static (byte, byte, byte) Lab(PdfColorSpace s, double l, double a, double b)
    {
        double wx = 0.9642, wy = 1.0, wz = 0.8249;
        if (s.WhitePoint is { Count: >= 3 } wp)
        {
            wx = wp[0];
            wy = wp[1];
            wz = wp[2];
        }

        double m = (l + 16) / 116;
        double lx = m + (a / 500);
        double lz = m - (b / 200);
        double x = wx * Inv(lx);
        double y = wy * Inv(m);
        double z = wz * Inv(lz);
        // XYZ (D50) to linear sRGB.
        double r = (3.1338561 * x) - (1.6168667 * y) - (0.4906146 * z);
        double g = (-0.9787684 * x) + (1.9161415 * y) + (0.0334540 * z);
        double bl = (0.0719453 * x) - (0.2289914 * y) + (1.4052427 * z);
        return (Byte(Gamma(r)), Byte(Gamma(g)), Byte(Gamma(bl)));
    }

    private static double Inv(double t) => t >= 6.0 / 29 ? t * t * t : 108.0 / 841 * (t - (4.0 / 29));

    private static double Gamma(double v)
    {
        v = Clamp01(v);
        return v <= 0.0031308 ? 12.92 * v : (1.055 * Math.Pow(v, 1 / 2.4)) - 0.055;
    }

    private static double Clamp01(double v) => double.IsNaN(v) ? 0 : v < 0 ? 0 : v > 1 ? 1 : v;

    internal static byte Byte(double v) => (byte)Math.Round(Clamp01(v) * 255, MidpointRounding.AwayFromZero);

    private const string Hex = "0123456789abcdef";

    /// <summary>"#rrggbb", or the three-digit form when it is exact.</summary>
    internal static string HexColor((byte R, byte G, byte B) c)
    {
        if ((c.R >> 4) == (c.R & 15) && (c.G >> 4) == (c.G & 15) && (c.B >> 4) == (c.B & 15))
        {
            return string.Create(4, c, static (span, v) =>
            {
                span[0] = '#';
                span[1] = Hex[v.R & 15];
                span[2] = Hex[v.G & 15];
                span[3] = Hex[v.B & 15];
            });
        }

        return string.Create(7, c, static (span, v) =>
        {
            span[0] = '#';
            span[1] = Hex[v.R >> 4];
            span[2] = Hex[v.R & 15];
            span[3] = Hex[v.G >> 4];
            span[4] = Hex[v.G & 15];
            span[5] = Hex[v.B >> 4];
            span[6] = Hex[v.B & 15];
        });
    }

    /// <summary>A CSS colour for a solid colour with the alpha folded in; null for pattern colours.</summary>
    internal static string? Css(in PdfColor c, double alpha)
    {
        if (c.Pattern is not null)
        {
            return null;
        }

        (byte r, byte g, byte b) = ToRgb(c);
        alpha = Clamp01(alpha);
        if (alpha >= 0.9995)
        {
            return HexColor((r, g, b));
        }

        return "rgba(" + r.ToString(CultureInfo.InvariantCulture) + "," + g.ToString(CultureInfo.InvariantCulture) + "," + b.ToString(CultureInfo.InvariantCulture) + "," + CssFormat.Num(Math.Round(alpha, 3)) + ")";
    }

    /// <summary>Appends a number with at most <paramref name="decimals"/> decimals, no exponent, no trailing zeros, no negative zero.</summary>
    internal static void AppendNum(StringBuilder sb, double v, int decimals = 2)
    {
        if (!double.IsFinite(v))
        {
            sb.Append('0');
            return;
        }

        double scale = decimals switch { 0 => 1, 1 => 10, 2 => 100, 3 => 1000, 4 => 10000, _ => 1000000 };
        double scaled = Math.Round(v * scale, MidpointRounding.AwayFromZero);
        if (Math.Abs(scaled) > 9e15)
        {
            scaled = Math.Sign(scaled) * 9e15;
        }

        long n = (long)scaled;
        if (n == 0)
        {
            sb.Append('0');
            return;
        }

        if (n < 0)
        {
            sb.Append('-');
            n = -n;
        }

        long ip = n / (long)scale;
        long fp = n % (long)scale;
        if (ip != 0 || fp == 0)
        {
            sb.Append(ip.ToString(CultureInfo.InvariantCulture));
        }

        if (fp != 0)
        {
            sb.Append('.');
            string f = fp.ToString(CultureInfo.InvariantCulture).PadLeft(decimals, '0').TrimEnd('0');
            sb.Append(f);
        }
    }

    internal static string Num(double v, int decimals = 2)
    {
        var sb = new StringBuilder(12);
        AppendNum(sb, v, decimals);
        return sb.ToString();
    }
}
