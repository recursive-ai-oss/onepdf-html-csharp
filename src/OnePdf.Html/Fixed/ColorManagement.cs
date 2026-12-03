using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using OneImage;

namespace OnePdf.Html;

/// <summary>
/// Colour management for the colours and pictures of a page: DeviceCMYK through a generic CMYK profile, ICCBased spaces through their own
/// profile, CalGray, CalRGB and Lab through CIE XYZ with a Bradford adaptation to D65. DeviceGray and DeviceRGB are taken as sRGB, as viewers
/// do. A browser cannot convert from these spaces itself, so the conversion happens here and the page carries sRGB.
/// </summary>
internal static class ColorManagement
{
    // Pictures are converted in strips so a large image does not need a second full-size working copy.
    private const int Strip = 16384;

    // Distinct single colours converted so far, per profile: a page repeats a handful of inks many times.
    private const int ColorCacheLimit = 1 << 16;

    // Distinct profiles kept by content: documents repeat the same few profiles in many colour spaces.
    private const int ProfileCacheLimit = 64;

    private sealed class Entry(ColorProfile? profile, bool identity, int components)
    {
        /// <summary>The source profile, or null for the default profile of the colour model (generic CMYK).</summary>
        public ColorProfile? Profile { get; } = profile;

        /// <summary>No conversion beyond the device space: no usable profile, or an sRGB profile.</summary>
        public bool Identity { get; } = identity;

        public int Components { get; } = components;

        public ConcurrentDictionary<uint, uint> Colors { get; } = new();
    }

    private static readonly ConditionalWeakTable<PdfColorSpace, Entry> BySpace = new();
    private static readonly ConcurrentDictionary<string, Entry> ByContent = new(StringComparer.Ordinal);
    private static readonly Entry GenericCmyk = new(null, false, 4);

    /// <summary>
    /// True when samples of this (final) space are already sRGB or gray values that need no conversion: DeviceGray, DeviceRGB and
    /// ICC profiles that are missing, unusable or sRGB.
    /// </summary>
    internal static bool IsDevice(PdfColorSpace space)
    {
        PdfColorSpace s = space.FinalSpace;
        return s.Kind switch
        {
            PdfColorSpaceKind.DeviceGray or PdfColorSpaceKind.DeviceRgb => true,
            PdfColorSpaceKind.IccBased => s.ComponentCount is 1 or 3 && IccEntry(s).Identity,
            _ => false,
        };
    }

    /// <summary>One colour of an ICCBased space.</summary>
    internal static (byte R, byte G, byte B) Icc(PdfColorSpace space, double c0, double c1, double c2, double c3)
    {
        Entry e = IccEntry(space);
        if (e.Identity)
        {
            return e.Components switch
            {
                1 => Gray(c0),
                3 => (FixedColors.Byte(c0), FixedColors.Byte(c1), FixedColors.Byte(c2)),
                _ => Cmyk(c0, c1, c2, c3),
            };
        }

        return Single(e, c0, c1, c2, c3);
    }

    /// <summary>One DeviceCMYK colour through the generic CMYK profile.</summary>
    internal static (byte R, byte G, byte B) Cmyk(double c, double m, double y, double k) => Single(GenericCmyk, c, m, y, k);

    private static (byte, byte, byte) Gray(double v)
    {
        byte g = FixedColors.Byte(v);
        return (g, g, g);
    }

    private static (byte, byte, byte) Single(Entry e, double c0, double c1, double c2, double c3)
    {
        int n = e.Components;
        Span<byte> q = stackalloc byte[4];
        q[0] = FixedColors.Byte(c0);
        if (n > 1)
        {
            q[1] = FixedColors.Byte(c1);
            q[2] = FixedColors.Byte(c2);
        }

        if (n > 3)
        {
            q[3] = FixedColors.Byte(c3);
        }

        uint key = (uint)q[0] | ((uint)q[1] << 8) | ((uint)q[2] << 16) | ((uint)q[3] << 24);
        if (e.Colors.TryGetValue(key, out uint hit))
        {
            return ((byte)hit, (byte)(hit >> 8), (byte)(hit >> 16));
        }

        Span<byte> rgb = stackalloc byte[3];
        if (!TryConvert(e, q[..n], 1, rgb))
        {
            return (0, 0, 0);
        }

        if (e.Colors.Count < ColorCacheLimit)
        {
            e.Colors[key] = (uint)rgb[0] | ((uint)rgb[1] << 8) | ((uint)rgb[2] << 16);
        }

        return (rgb[0], rgb[1], rgb[2]);
    }

    /// <summary>
    /// Converts <paramref name="count"/> pixels of 8-bit samples of a final space (its component count per pixel, 0 to 255 over each
    /// component's range) to sRGB, three bytes per pixel.
    /// </summary>
    internal static void ConvertSamples(PdfColorSpace space, ReadOnlySpan<byte> samples, int count, Span<byte> rgb)
    {
        PdfColorSpace s = space.FinalSpace;
        int n = s.ComponentCount;
        switch (s.Kind)
        {
            case PdfColorSpaceKind.DeviceGray:
                for (int i = 0; i < count; i++)
                {
                    rgb[i * 3] = rgb[(i * 3) + 1] = rgb[(i * 3) + 2] = samples[i];
                }

                return;
            case PdfColorSpaceKind.DeviceRgb:
                samples[..(count * 3)].CopyTo(rgb);
                return;
            case PdfColorSpaceKind.DeviceCmyk:
                ConvertStrips(GenericCmyk, samples, count, rgb);
                return;
            case PdfColorSpaceKind.IccBased:
                {
                    Entry e = IccEntry(s);
                    if (e.Identity)
                    {
                        PdfColorSpace device = e.Components switch { 1 => PdfColorSpace.Gray, 3 => PdfColorSpace.Rgb, _ => PdfColorSpace.Cmyk };
                        ConvertSamples(device, samples, count, rgb);
                        return;
                    }

                    ConvertStrips(e, samples, count, rgb);
                    return;
                }

            default:
                {
                    // CalGray, CalRGB and Lab: through CIE XYZ, a pixel at a time; runs of one colour are converted once.
                    Span<double> comps = stackalloc double[4];
                    uint last = 0;
                    (byte, byte, byte) lastRgb = default;
                    for (int i = 0; i < count; i++)
                    {
                        uint key = 0;
                        for (int k = 0; k < n; k++)
                        {
                            byte v = samples[(i * n) + k];
                            key = (key << 8) | v;
                            (double lo, double hi) = s.GetComponentRange(k);
                            comps[k] = lo + (v * (hi - lo) / 255.0);
                        }

                        if (i == 0 || key != last)
                        {
                            lastRgb = FixedColors.ToRgb(s, comps[0], n > 1 ? comps[1] : 0, n > 2 ? comps[2] : 0, 0);
                            last = key;
                        }

                        rgb[i * 3] = lastRgb.Item1;
                        rgb[(i * 3) + 1] = lastRgb.Item2;
                        rgb[(i * 3) + 2] = lastRgb.Item3;
                    }

                    return;
                }
        }
    }

    private static void ConvertStrips(Entry e, ReadOnlySpan<byte> samples, int count, Span<byte> rgb)
    {
        int n = e.Components;
        for (int start = 0; start < count; start += Strip)
        {
            int m = Math.Min(Strip, count - start);
            if (!TryConvert(e, samples.Slice(start * n, m * n), m, rgb.Slice(start * 3, m * 3)))
            {
                // Profiles are probed when they are first read, so this is not expected; black is the safe result.
                for (int i = 0; i < m * 3; i++)
                {
                    rgb[(start * 3) + i] = 0;
                }
            }
        }
    }

    private static bool TryConvert(Entry e, ReadOnlySpan<byte> samples, int count, Span<byte> rgb)
    {
        int n = e.Components;
        try
        {
            Image img;
            switch (n)
            {
                case 1:
                    {
                        var px = new Gray8[count];
                        for (int i = 0; i < count; i++)
                        {
                            px[i] = new Gray8(samples[i]);
                        }

                        img = Image.FromPixels<Gray8>(px, count, 1);
                        break;
                    }

                case 3:
                    {
                        var px = new Rgb24[count];
                        for (int i = 0; i < count; i++)
                        {
                            px[i] = new Rgb24(samples[i * 3], samples[(i * 3) + 1], samples[(i * 3) + 2]);
                        }

                        img = Image.FromPixels<Rgb24>(px, count, 1);
                        break;
                    }

                default:
                    {
                        var px = new Cmyk32[count];
                        for (int i = 0; i < count; i++)
                        {
                            px[i] = new Cmyk32(samples[i * 4], samples[(i * 4) + 1], samples[(i * 4) + 2], samples[(i * 4) + 3]);
                        }

                        img = Image.FromPixels<Cmyk32>(px, count, 1);
                        break;
                    }
            }

            if (e.Profile is { } p)
            {
                img = img.AssignProfile(p);
            }

            Rgb24[] outPx = img.ConvertColor(ColorProfile.Srgb, RenderingIntent.RelativeColorimetric, true).ToArray<Rgb24>();
            for (int i = 0; i < count; i++)
            {
                rgb[i * 3] = outPx[i].R;
                rgb[(i * 3) + 1] = outPx[i].G;
                rgb[(i * 3) + 2] = outPx[i].B;
            }

            return true;
        }
        catch (ImageException)
        {
            // A profile the colour engine cannot build a transform from.
            return false;
        }
    }

    private static Entry IccEntry(PdfColorSpace space) =>
        BySpace.GetValue(space, static s =>
        {
            int n = s.ComponentCount;
            int comps = n is 1 or 3 or 4 ? n : 3;
            if (n is not (1 or 3 or 4) || s.IccProfile.IsEmpty)
            {
                return new Entry(null, true, comps);
            }

            // Many colour spaces in a file share one profile: parse and build each distinct profile once.
            string key = Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(s.IccProfile.Span));
            if (ByContent.TryGetValue(key, out Entry? known) && known.Components == n)
            {
                return known;
            }

            Entry made = Build(s.IccProfile.Span, n);
            if (ByContent.Count < ProfileCacheLimit)
            {
                ByContent[key] = made;
            }

            return made;
        });

    private static Entry Build(ReadOnlySpan<byte> icc, int n)
    {
        if (!ColorProfile.TryFromIcc(icc, out ColorProfile? profile) || profile is null)
        {
            return new Entry(null, true, n);
        }

        int channels = profile.Model switch { ColorModel.Gray => 1, ColorModel.Cmyk => 4, _ => 3 };
        if (channels != n || profile.Model == ColorModel.Lab)
        {
            return new Entry(null, true, n);
        }

        // sRGB profiles (there are many byte-different ones) change nothing.
        if (n == 3 && profile.Description.Contains("sRGB", StringComparison.OrdinalIgnoreCase))
        {
            return new Entry(null, true, n);
        }

        try
        {
            // Probe once so an unusable profile is found here and replaced by the device space, as ISO 32000 8.6.5.5 allows.
            var probe = new Entry(profile, false, n);
            Span<byte> zero = stackalloc byte[4];
            Span<byte> rgb = stackalloc byte[3];
            return TryConvert(probe, zero[..n], 1, rgb) ? probe : new Entry(null, true, n);
        }
        catch (ImageException)
        {
            return new Entry(null, true, n);
        }
    }

    /// <summary>CalGray (ISO 32000-2 8.6.5.2): A raised to gamma is the Y of the white point.</summary>
    internal static (byte R, byte G, byte B) CalGray(PdfColorSpace space, double a)
    {
        double y = Math.Pow(Math.Clamp(a, 0, 1), space.Gamma is { Count: > 0 } g ? g[0] : 1);
        double[] wp = White(space, 0.9505, 1, 1.089);
        return FromXyz(wp[0] * y, wp[1] * y, wp[2] * y, wp);
    }

    /// <summary>CalRGB (ISO 32000-2 8.6.5.3): gamma per component, then the matrix to XYZ.</summary>
    internal static (byte R, byte G, byte B) CalRgb(PdfColorSpace space, double a, double b, double c)
    {
        IReadOnlyList<double> gamma = space.Gamma is { Count: >= 3 } g ? g : [1, 1, 1];
        IReadOnlyList<double> m = space.Matrix is { Count: >= 9 } mm ? mm : [1, 0, 0, 0, 1, 0, 0, 0, 1];
        double[] wp = White(space, 0.9505, 1, 1.089);
        double ag = Math.Pow(Math.Clamp(a, 0, 1), gamma[0]);
        double bg = Math.Pow(Math.Clamp(b, 0, 1), gamma[1]);
        double cg = Math.Pow(Math.Clamp(c, 0, 1), gamma[2]);
        return FromXyz(
            (m[0] * ag) + (m[3] * bg) + (m[6] * cg),
            (m[1] * ag) + (m[4] * bg) + (m[7] * cg),
            (m[2] * ag) + (m[5] * bg) + (m[8] * cg),
            wp);
    }

    /// <summary>CIE L*a*b* (ISO 32000-2 8.6.5.4); a* and b* are held to the space's Range.</summary>
    internal static (byte R, byte G, byte B) Lab(PdfColorSpace space, double l, double a, double b)
    {
        double[] wp = White(space, 0.9642, 1, 0.8249);
        (double aMin, double aMax) = space.GetComponentRange(1);
        (double bMin, double bMax) = space.GetComponentRange(2);
        a = Math.Clamp(double.IsNaN(a) ? 0 : a, aMin, aMax);
        b = Math.Clamp(double.IsNaN(b) ? 0 : b, bMin, bMax);
        double fy = (Math.Clamp(double.IsNaN(l) ? 0 : l, 0, 100) + 16) / 116;
        double fx = fy + (a / 500);
        double fz = fy - (b / 200);
        static double G(double t) => t > 6.0 / 29 ? t * t * t : 3 * (6.0 / 29) * (6.0 / 29) * (t - (4.0 / 29));
        return FromXyz(wp[0] * G(fx), wp[1] * G(fy), wp[2] * G(fz), wp);
    }

    private static double[] White(PdfColorSpace space, double x, double y, double z) =>
        space.WhitePoint is { Count: >= 3 } w ? [w[0], w[1], w[2]] : [x, y, z];

    // Bradford cone-response adaptation from the space's white point to D65, then the sRGB matrix and transfer curve.
    private static (byte, byte, byte) FromXyz(double x, double y, double z, double[] wp)
    {
        const double Xd = 0.95047, Yd = 1.0, Zd = 1.08883;
        double ws = (0.8951 * wp[0]) + (0.2664 * wp[1]) - (0.1614 * wp[2]);
        double wy = (-0.7502 * wp[0]) + (1.7135 * wp[1]) + (0.0367 * wp[2]);
        double wz = (0.0389 * wp[0]) - (0.0685 * wp[1]) + (1.0296 * wp[2]);
        double ds = (0.8951 * Xd) + (0.2664 * Yd) - (0.1614 * Zd);
        double dy = (-0.7502 * Xd) + (1.7135 * Yd) + (0.0367 * Zd);
        double dz = (0.0389 * Xd) - (0.0685 * Yd) + (1.0296 * Zd);
        double s = (0.8951 * x) + (0.2664 * y) - (0.1614 * z);
        double t = (-0.7502 * x) + (1.7135 * y) + (0.0367 * z);
        double u = (0.0389 * x) - (0.0685 * y) + (1.0296 * z);
        s *= ws > 1e-9 ? ds / ws : 1;
        t *= Math.Abs(wy) > 1e-9 ? dy / wy : 1;
        u *= Math.Abs(wz) > 1e-9 ? dz / wz : 1;
        double xa = (0.9869929 * s) - (0.1470543 * t) + (0.1599627 * u);
        double ya = (0.4323053 * s) + (0.5183603 * t) + (0.0492912 * u);
        double za = (-0.0085287 * s) + (0.0400428 * t) + (0.9684867 * u);
        double r = (3.2404542 * xa) - (1.5371385 * ya) - (0.4985314 * za);
        double g = (-0.9692660 * xa) + (1.8760108 * ya) + (0.0415560 * za);
        double bl = (0.0556434 * xa) - (0.2040259 * ya) + (1.0572252 * za);
        return (Encode(r), Encode(g), Encode(bl));
    }

    private static byte Encode(double v)
    {
        v = Math.Clamp(double.IsNaN(v) ? 0 : v, 0, 1);
        return FixedColors.Byte(v <= 0.0031308 ? 12.92 * v : (1.055 * Math.Pow(v, 1 / 2.4)) - 0.055);
    }
}
