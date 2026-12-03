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
                byte g = Byte(c0);
                return (g, g, g);
            case PdfColorSpaceKind.DeviceRgb:
                return (Byte(c0), Byte(c1), Byte(c2));
            case PdfColorSpaceKind.DeviceCmyk:
                return ColorManagement.Cmyk(c0, c1, c2, c3);
            case PdfColorSpaceKind.CalGray:
                return ColorManagement.CalGray(s, c0);
            case PdfColorSpaceKind.CalRgb:
                return ColorManagement.CalRgb(s, c0, c1, c2);
            case PdfColorSpaceKind.Lab:
                return ColorManagement.Lab(s, c0, c1, c2);
            case PdfColorSpaceKind.IccBased:
                return ColorManagement.Icc(s, c0, c1, c2, c3);
            default:
                return (0, 0, 0);
        }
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
