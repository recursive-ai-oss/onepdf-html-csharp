using System.IO.Compression;
using OneImage;
using OneImage.Pdf;

namespace OnePdf.Html.Eval;

/// <summary>An 8-bit RGBA picture.</summary>
internal sealed record Pixels(int Width, int Height, byte[] Rgba)
{
    internal static Pixels FromPng(byte[] png)
    {
        using var ms = new MemoryStream(png);
        return From(Image.Load(ms));
    }

    internal static Pixels From(Image image)
    {
        Rgba32[] px = image.ToArray<Rgba32>();
        var rgba = new byte[px.Length * 4];
        for (int i = 0; i < px.Length; i++)
        {
            // Pages are composited on white, so a transparent reference pixel counts as paper.
            int a = px[i].A;
            rgba[i * 4] = (byte)((px[i].R * a + 255 * (255 - a) + 127) / 255);
            rgba[i * 4 + 1] = (byte)((px[i].G * a + 255 * (255 - a) + 127) / 255);
            rgba[i * 4 + 2] = (byte)((px[i].B * a + 255 * (255 - a) + 127) / 255);
            rgba[i * 4 + 3] = 255;
        }

        return new Pixels(image.Width, image.Height, rgba);
    }

    /// <summary>The picture on a white canvas of the given size (cropped or padded at the bottom and right).</summary>
    internal Pixels Fit(int width, int height)
    {
        if (width == Width && height == Height)
        {
            return this;
        }

        var o = new byte[width * height * 4];
        Array.Fill(o, (byte)255);
        for (int y = 0; y < Math.Min(height, Height); y++)
        {
            Buffer.BlockCopy(Rgba, y * Width * 4, o, y * width * 4, Math.Min(width, Width) * 4);
        }

        return new Pixels(width, height, o);
    }
}

/// <summary>The visual comparison of one page: structural similarity plus the share of ink that differs.</summary>
internal readonly record struct VisualScore(double Ssim, double InkMismatch, double DiffShare)
{
    internal static VisualScore Worst => new(0, 1, 1);
}

internal static class Imaging
{
    // A block of 3x3 pixels counts as different when some channel of its average differs by more than this (of 255).
    private const int DiffThreshold = 48;

    // A block holds ink when some channel of its average is below this.
    private const int InkLevel = 215;

    private const int Block = 3;

    /// <summary>Renders every page of a PDF with the published renderer at the given resolution.</summary>
    internal static List<Pixels> RenderPdf(string path, int dpi)
    {
        var load = new LoadOptions { Configuration = new ImageConfiguration().Add(new PdfFormat(new PdfRenderOptions { Dpi = dpi })) };
        Image pdf = Image.Load(path, load);
        var frames = new List<Pixels>(pdf.Frames.Count);
        for (int i = 0; i < pdf.Frames.Count; i++)
        {
            frames.Add(Pixels.From(pdf.Frames[i].ToImage()));
        }

        return frames;
    }

    /// <summary>
    /// Compares a picture with the reference. Both are put on the reference's canvas. The metrics:
    /// <list type="bullet">
    /// <item><b>SSIM</b>: mean structural similarity of the luminance over 8x8 windows every 4 pixels (constants C1 = 6.5025, C2 = 58.5225); 1 is identical.</item>
    /// <item><b>Ink mismatch</b>: both pictures are averaged over 3x3 pixel blocks, so the exact anti-aliasing and a sub-pixel shift do not count; a block
    /// differs when some channel of its average differs by more than 48 (of 255). The count of differing blocks is divided by the blocks that hold ink
    /// (average darker than 215 in some channel) in either picture; 0 is identical, 1 means every inked block differs.</item>
    /// <item><b>Diff share</b>: the differing blocks divided by all blocks.</item>
    /// </list>
    /// </summary>
    internal static VisualScore Compare(Pixels reference, Pixels other, bool[]? mask = null)
    {
        Pixels o = other.Fit(reference.Width, reference.Height);
        int w = reference.Width, h = reference.Height;
        byte[] a = reference.Rgba, b = o.Rgba;
        var la = new float[w * h];
        var lb = new float[w * h];
        for (int p = 0; p < w * h; p++)
        {
            int i = p * 4;
            la[p] = 0.299f * a[i] + 0.587f * a[i + 1] + 0.114f * a[i + 2];
            lb[p] = 0.299f * b[i] + 0.587f * b[i + 1] + 0.114f * b[i + 2];
        }

        long differing = 0, ink = 0, blocks = 0;
        for (int by = 0; by + Block <= h; by += Block)
        {
            for (int bx = 0; bx + Block <= w; bx += Block)
            {
                int r0 = 0, g0 = 0, b0 = 0, r1 = 0, g1 = 0, b1 = 0;
                for (int y = by; y < by + Block; y++)
                {
                    for (int x = bx; x < bx + Block; x++)
                    {
                        int i = (y * w + x) * 4;
                        r0 += a[i];
                        g0 += a[i + 1];
                        b0 += a[i + 2];
                        r1 += b[i];
                        g1 += b[i + 1];
                        b1 += b[i + 2];
                    }
                }

                const int N = Block * Block;
                int d = Math.Max(Math.Abs(r0 - r1), Math.Max(Math.Abs(g0 - g1), Math.Abs(b0 - b1))) / N;
                int dark = Math.Min(Math.Min(r0, g0), Math.Min(b0, Math.Min(Math.Min(r1, g1), b1))) / N;
                blocks++;
                if (dark < InkLevel)
                {
                    ink++;
                }

                if (d > DiffThreshold)
                {
                    differing++;
                    if (mask is not null)
                    {
                        mask[(by / Block) * (w / Block) + (bx / Block)] = true;
                    }
                }
            }
        }

        double ssim = Ssim(la, lb, w, h);
        double mismatch = ink == 0 ? (differing == 0 ? 0 : 1) : Math.Min(1.0, (double)differing / ink);
        return new VisualScore(ssim, mismatch, blocks == 0 ? 0 : (double)differing / blocks);
    }

    private static double Ssim(float[] x, float[] y, int w, int h)
    {
        const int Win = 8, Step = 4;
        const double C1 = 6.5025, C2 = 58.5225;
        if (w < Win || h < Win)
        {
            return 1;
        }

        double total = 0;
        long count = 0;
        for (int wy = 0; wy + Win <= h; wy += Step)
        {
            for (int wx = 0; wx + Win <= w; wx += Step)
            {
                double sx = 0, sy = 0, sxx = 0, syy = 0, sxy = 0;
                for (int j = 0; j < Win; j++)
                {
                    int row = (wy + j) * w + wx;
                    for (int i = 0; i < Win; i++)
                    {
                        double u = x[row + i], v = y[row + i];
                        sx += u;
                        sy += v;
                        sxx += u * u;
                        syy += v * v;
                        sxy += u * v;
                    }
                }

                const double N = Win * Win;
                double mx = sx / N, my = sy / N;
                double vx = sxx / N - mx * mx, vy = syy / N - my * my, cv = sxy / N - mx * my;
                total += ((2 * mx * my + C1) * (2 * cv + C2)) / ((mx * mx + my * my + C1) * (vx + vy + C2));
                count++;
            }
        }

        return count == 0 ? 1 : total / count;
    }

    /// <summary>Writes reference | converted | difference side by side (differences in red over a faded reference).</summary>
    internal static void WriteSideBySide(string path, Pixels reference, Pixels other)
    {
        Pixels o = other.Fit(reference.Width, reference.Height);
        int w = reference.Width, h = reference.Height, gap = 6;
        int total = w * 3 + gap * 2;
        var mask = new bool[(w / Block + 1) * (h / Block + 1)];
        Compare(reference, o, mask);
        var raw = new byte[h * (total * 3 + 1)];
        Array.Fill(raw, (byte)128);
        for (int y = 0; y < h; y++)
        {
            int row = y * (total * 3 + 1);
            raw[row] = 0;
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                Put(raw, row, x, reference.Rgba[i], reference.Rgba[i + 1], reference.Rgba[i + 2]);
                Put(raw, row, w + gap + x, o.Rgba[i], o.Rgba[i + 1], o.Rgba[i + 2]);
                if (x / Block < w / Block && y / Block < h / Block && mask[(y / Block) * (w / Block) + x / Block])
                {
                    Put(raw, row, 2 * (w + gap) + x, 255, 0, 0);
                }
                else
                {
                    byte f = (byte)(255 - (255 - reference.Rgba[i]) / 3);
                    Put(raw, row, 2 * (w + gap) + x, f, f, f);
                }
            }
        }

        WritePng(path, total, h, raw);
    }

    private static void Put(byte[] raw, int row, int x, byte r, byte g, byte b)
    {
        int o = row + 1 + x * 3;
        raw[o] = r;
        raw[o + 1] = g;
        raw[o + 2] = b;
    }

    /// <summary>Writes an RGB PNG from filter-0 scanlines.</summary>
    internal static void WritePng(string path, int w, int h, byte[] scanlines)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var file = File.Create(path);
        file.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ihdr = new byte[13];
        WriteBe(ihdr, 0, w);
        WriteBe(ihdr, 4, h);
        ihdr[8] = 8;
        ihdr[9] = 2;
        Chunk(file, "IHDR", ihdr);
        using var z = new MemoryStream();
        using (var zs = new ZLibStream(z, CompressionLevel.Fastest, leaveOpen: true))
        {
            zs.Write(scanlines);
        }

        Chunk(file, "IDAT", z.ToArray());
        Chunk(file, "IEND", []);
    }

    /// <summary>A PNG of a solid-colour grid, used as the picture in generated test documents.</summary>
    internal static byte[] TestPng(int w, int h, int seed)
    {
        var raw = new byte[h * (w * 3 + 1)];
        for (int y = 0; y < h; y++)
        {
            int row = y * (w * 3 + 1);
            for (int x = 0; x < w; x++)
            {
                bool cell = ((x / 10) + (y / 10) + seed) % 2 == 0;
                raw[row + 1 + x * 3] = (byte)(cell ? 40 + seed * 30 : 220);
                raw[row + 2 + x * 3] = (byte)(cell ? 90 : 200);
                raw[row + 3 + x * 3] = (byte)(cell ? 160 : 230);
            }
        }

        string tmp = Path.GetTempFileName();
        try
        {
            WritePng(tmp, w, h, raw);
            return File.ReadAllBytes(tmp);
        }
        finally
        {
            File.Delete(tmp);
        }
    }

    private static void WriteBe(byte[] buffer, int at, int value)
    {
        buffer[at] = (byte)(value >> 24);
        buffer[at + 1] = (byte)(value >> 16);
        buffer[at + 2] = (byte)(value >> 8);
        buffer[at + 3] = (byte)value;
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        var head = new byte[4];
        WriteBe(head, 0, data.Length);
        s.Write(head);
        byte[] t = Encoding.ASCII.GetBytes(type);
        s.Write(t);
        s.Write(data);
        uint crc = 0xFFFFFFFF;
        foreach (byte v in t)
        {
            crc = Crc(crc, v);
        }

        foreach (byte v in data)
        {
            crc = Crc(crc, v);
        }

        WriteBe(head, 0, unchecked((int)~crc));
        s.Write(head);
    }

    private static uint Crc(uint crc, byte v)
    {
        crc ^= v;
        for (int k = 0; k < 8; k++)
        {
            crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
        }

        return crc;
    }
}
