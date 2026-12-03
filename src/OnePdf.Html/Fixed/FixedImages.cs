using System.Buffers.Binary;
using OneImage;
using OneImage.Pdf;

namespace OnePdf.Html;

/// <summary>Turns PDF images into files a browser draws: JPEG passed through, everything else PNG.</summary>
internal static class FixedImages
{
    private static readonly PdfImageDecoderRegistry Decoders = CreateRegistry();

    private static PdfImageDecoderRegistry CreateRegistry()
    {
        PdfImageDecoderRegistry r = PdfImageDecoderRegistry.Default.Clone();
        PdfImageCodecs.Register(r);
        return r;
    }

    /// <summary>The outcome for one image: the URL of its file, or why it can't be shown as an element.</summary>
    internal readonly record struct Result(string? Url, int Width, int Height, string? Fail, string? Key);

    /// <summary>The file for an image, made once per page for the same image object and colour.</summary>
    internal static Result Get(FixedPageState s, in PdfImage image, string? stencilColor, double zoomPxPerPt, CancellationToken ct)
    {
        (object, string)? key = image.Stream is { } st ? (st, stencilColor ?? string.Empty) : null;
        if (key is { } k && s.Images.TryGetValue(k, out (string? Url, int Width, int Height, string? Key) hit))
        {
            return new Result(hit.Url, hit.Width, hit.Height, hit.Url is null ? "image could not be written" : null, hit.Key);
        }

        Result r = Build(s, image, stencilColor, zoomPxPerPt, ct);
        if (key is { } k2)
        {
            s.Images[k2] = (r.Url, r.Width, r.Height, r.Key);
        }

        return r;
    }

    private static Result Build(FixedPageState s, in PdfImage image, string? stencilColor, double pxPerPt, CancellationToken ct)
    {
        PdfImageData? d;
        try
        {
            d = image.GetData(new PdfImageOptions { Decoders = Decoders, PreferEncoded = true }, ct);
        }
        catch (PdfLimitException ex)
        {
            s.Emit.Report(PdfSeverity.Warning, "image-limit", "an image was left out: " + ex.Message);
            return new Result(null, 0, 0, "image over a limit", null);
        }

        if (d is null || d.Width <= 0 || d.Height <= 0)
        {
            s.Emit.Report(PdfSeverity.Warning, "image-unusable", "an image has no usable data and was left out");
            return new Result(null, 0, 0, "unusable image", null);
        }

        if (d.IsStencil)
        {
            return Stencil(s, d, image, stencilColor ?? "#000", pxPerPt);
        }

        if (!d.IsDecoded && d.EncodedFilter == "DCTDecode" && CanPassThrough(d))
        {
            return Store(s, "image/jpeg", "jpg", d.EncodedData.ToArray(), d.Width, d.Height);
        }

        // Decoding and converting a large picture takes many times its size in memory; pages converting at the same time take turns.
        using ImageBudget.Lease lease = s.Emit.Document.Images.Enter((long)d.Width * d.Height, ct);
        if (!d.IsDecoded)
        {
            try
            {
                d = image.GetData(new PdfImageOptions { Decoders = Decoders }, ct);
            }
            catch (PdfLimitException ex)
            {
                s.Emit.Report(PdfSeverity.Warning, "image-limit", "an image was left out: " + ex.Message);
                return new Result(null, 0, 0, "image over a limit", null);
            }

            if (d is null || !d.IsDecoded)
            {
                return new Result(null, 0, 0, "image codec not available", null);
            }
        }

        return Pixels(s, d, image, pxPerPt);
    }

    private static Result AssetLimit(FixedPageState s)
    {
        s.Emit.Report(PdfSeverity.Warning, "asset-limit", "an image was left out: the page has reached the asset limit");
        return new Result(null, 0, 0, "asset limit", null);
    }

    private static bool CanPassThrough(PdfImageData d)
    {
        if (d.Alpha is not null || d.Semantics.ColorKeyMask is not null || d.Semantics.Matte is not null)
        {
            return false;
        }

        if (d.Semantics.Decode is { } dec)
        {
            for (int i = 0; i + 1 < dec.Count; i += 2)
            {
                if (dec[i] != 0 || dec[i + 1] != 1)
                {
                    return false;
                }
            }
        }

        if (!JpegInfo(d.EncodedData.Span, out int comps, out int precision))
        {
            return false;
        }

        if (precision != 8 || comps is not (1 or 3))
        {
            return false;
        }

        PdfColorSpace? cs = d.Semantics.ColorSpace;
        if (cs is null)
        {
            return false;
        }

        // A browser draws the JPEG's samples as sRGB: only spaces that are sRGB already can be passed through untouched.
        // CalGray, CalRGB and ICC profiles that are not sRGB need their conversion and go the decoded way.
        return cs.Kind switch
        {
            PdfColorSpaceKind.DeviceGray => comps == 1,
            PdfColorSpaceKind.DeviceRgb => comps == 3,
            PdfColorSpaceKind.IccBased => cs.ComponentCount == comps && ColorManagement.IsDevice(cs),
            _ => false,
        };
    }

    /// <summary>The component count and sample precision from the first frame header of a JPEG.</summary>
    private static bool JpegInfo(ReadOnlySpan<byte> b, out int components, out int precision)
    {
        components = 0;
        precision = 0;
        if (b.Length < 4 || b[0] != 0xFF || b[1] != 0xD8)
        {
            return false;
        }

        int i = 2;
        while (i + 4 <= b.Length)
        {
            if (b[i] != 0xFF)
            {
                i++;
                continue;
            }

            byte m = b[i + 1];
            if (m == 0xFF)
            {
                i++;
                continue;
            }

            if (m is 0x00 or 0x01 or (>= 0xD0 and <= 0xD8))
            {
                i += 2;
                continue;
            }

            int len = BinaryPrimitives.ReadUInt16BigEndian(b[(i + 2)..]);
            if (m is (>= 0xC0 and <= 0xCF) and not (0xC4 or 0xC8 or 0xCC))
            {
                if (i + 10 > b.Length)
                {
                    return false;
                }

                precision = b[i + 4];
                components = b[i + 9];
                // Lossless, hierarchical and arithmetic-coded frames are not drawn by browsers.
                return m is 0xC0 or 0xC1 or 0xC2;
            }

            if (m == 0xDA || len < 2)
            {
                return false;
            }

            i += 2 + len;
        }

        return false;
    }

    private static Result Stencil(FixedPageState s, PdfImageData d, in PdfImage image, string color, double pxPerPt)
    {
        if (!d.IsDecoded || d.Alpha is null)
        {
            return new Result(null, 0, 0, "image mask without data", null);
        }

        PdfImageAlpha a = d.Alpha;
        if (a.Width <= 0 || a.Height <= 0 || a.Values.Length < (long)a.Width * a.Height)
        {
            return new Result(null, 0, 0, "image mask without data", null);
        }

        (byte r, byte g, byte b) = ParseHex(color);
        return Render(s, image, pxPerPt, a.Width, a.Height, null, 0, 0, 0, PdfColorSpace.Gray, a, (r, g, b), d.Interpolate);
    }

    private static Result Pixels(FixedPageState s, PdfImageData d, in PdfImage image, double pxPerPt)
    {
        PdfColorSpace? cs = d.ColorSpace;
        if (cs is null || d.Samples.IsEmpty)
        {
            return new Result(null, 0, 0, "image without samples", null);
        }

        int n = cs.ComponentCount;
        if (n is < 1 or > 4 || d.Samples.Length < (long)d.Width * d.Height * n)
        {
            return new Result(null, 0, 0, "image with unexpected samples", null);
        }

        PdfImageAlpha? a = d.Alpha;
        if (a is not null && (a.Width <= 0 || a.Height <= 0 || a.Values.Length < (long)a.Width * a.Height))
        {
            a = null;
        }

        return Render(s, image, pxPerPt, d.Width, d.Height, d.Samples, n, d.Width, d.Height, cs, a, null, d.Interpolate);
    }

    /// <summary>The output size: the image's own, or less when it is drawn much smaller (a block average by a whole factor).</summary>
    private static (int W, int H, int K) Target(int w, int h, in PdfImage image, double pxPerPt, long maxPixels)
    {
        int k = 1;
        if (image.TargetWidth > 0 && image.TargetHeight > 0)
        {
            double wantW = Math.Max(1, image.TargetWidth * pxPerPt * 1.5);
            double wantH = Math.Max(1, image.TargetHeight * pxPerPt * 1.5);
            k = (int)Math.Max(1, Math.Min(Math.Floor(w / wantW), Math.Floor(h / wantH)));
        }

        while ((long)((w + k - 1) / k) * ((h + k - 1) / k) > maxPixels)
        {
            k++;
        }

        return ((w + k - 1) / k, (h + k - 1) / k, k);
    }

    /// <summary>Most pixels of a picture converted to sRGB in one piece (three bytes each); a larger one converts a pixel at a time.</summary>
    private const long MaxManagedPixels = 1L << 26;

    private static Result Render(FixedPageState s, in PdfImage image, double pxPerPt, int bw, int bh, ReadOnlyMemory<byte>? samples, int n, int sw, int sh,
        PdfColorSpace cs, PdfImageAlpha? alpha, (byte R, byte G, byte B)? solid, bool interpolate)
    {
        // The base grid is the larger of the colour and opacity grids, so neither loses detail.
        if (alpha is not null)
        {
            bw = Math.Max(bw, alpha.Width);
            bh = Math.Max(bh, alpha.Height);
        }

        (int ow, int oh, int k) = Target(bw, bh, image, pxPerPt, s.Emit.Options.MaxRasterPixels);
        ReadOnlySpan<byte> src = samples is { } sm ? sm.Span : default;
        ReadOnlySpan<byte> al = alpha is null ? default : alpha.Values.Span;
        int aw = alpha?.Width ?? 0, ah = alpha?.Height ?? 0;
        bool device = solid is null && ColorManagement.IsDevice(cs);
        bool gray = device && n == 1;
        byte[]? managed = null;
        if (solid is null && !device && n > 0 && (long)sw * sh <= MaxManagedPixels && src.Length >= (long)sw * sh * n)
        {
            // Samples of CMYK, ICC, Cal and Lab pictures are converted to sRGB once, in the colour engine's own way.
            managed = new byte[sw * sh * 3];
            ColorManagement.ConvertSamples(cs, src, sw * sh, managed);
        }

        bool hasAlpha = alpha is not null;
        var rgba = hasAlpha || solid is not null ? new Rgba32[ow * oh] : null;
        var rgb = !hasAlpha && solid is null && !gray ? new Rgb24[ow * oh] : null;
        var g8 = gray && !hasAlpha ? new Gray8[ow * oh] : null;
        Span<double> comp = stackalloc double[4];
        for (int oy = 0; oy < oh; oy++)
        {
            for (int ox = 0; ox < ow; ox++)
            {
                int x0 = ox * k, x1 = Math.Min(bw, x0 + k), y0 = oy * k, y1 = Math.Min(bh, y0 + k);
                long sr = 0, sg = 0, sb = 0, sa = 0;
                int cnt = 0;
                for (int y = y0; y < y1; y++)
                {
                    for (int x = x0; x < x1; x++)
                    {
                        cnt++;
                        if (solid is { } c)
                        {
                            sr = c.R;
                            sg = c.G;
                            sb = c.B;
                        }
                        else
                        {
                            int cx = (int)((long)x * sw / bw), cy = (int)((long)y * sh / bh);
                            int p = ((cy * sw) + cx) * n;
                            switch (managed is not null ? 3 : device ? n : 0)
                            {
                                case 3 when managed is not null:
                                    {
                                        int q = ((cy * sw) + cx) * 3;
                                        sr += managed[q];
                                        sg += managed[q + 1];
                                        sb += managed[q + 2];
                                        break;
                                    }

                                case 1:
                                    sr += src[p];
                                    sg += src[p];
                                    sb += src[p];
                                    break;
                                case 3:
                                    sr += src[p];
                                    sg += src[p + 1];
                                    sb += src[p + 2];
                                    break;
                                default:
                                    {
                                        for (int i = 0; i < n; i++)
                                        {
                                            (double lo, double hi) = cs.FinalSpace.GetComponentRange(i);
                                            comp[i] = lo + (src[p + i] / 255.0 * (hi - lo));
                                        }

                                        (byte r, byte g, byte b) = FixedColors.ToRgb(cs, comp[0], n > 1 ? comp[1] : 0, n > 2 ? comp[2] : 0, n > 3 ? comp[3] : 0);
                                        sr += r;
                                        sg += g;
                                        sb += b;
                                        break;
                                    }
                            }
                        }

                        if (hasAlpha)
                        {
                            int ax = (int)((long)x * aw / bw), ay = (int)((long)y * ah / bh);
                            sa += al[(ay * aw) + ax];
                        }
                    }
                }

                int idx = (oy * ow) + ox;
                byte R = (byte)((sr + (cnt / 2)) / cnt), G = (byte)((sg + (cnt / 2)) / cnt), B = (byte)((sb + (cnt / 2)) / cnt);
                if (rgba is not null)
                {
                    rgba[idx] = new Rgba32(R, G, B, hasAlpha ? (byte)((sa + (cnt / 2)) / cnt) : (byte)255);
                }
                else if (rgb is not null)
                {
                    rgb[idx] = new Rgb24(R, G, B);
                }
                else
                {
                    g8![idx] = new Gray8(R);
                }
            }
        }

        byte[] png;
        using (var ms = new MemoryStream())
        {
            Image img = rgba is not null ? Image.FromPixels<Rgba32>(rgba, ow, oh) : rgb is not null ? Image.FromPixels<Rgb24>(rgb, ow, oh) : Image.FromPixels<Gray8>(g8!, ow, oh);
            img.Save(ms, PngFormat.Instance);
            png = ms.ToArray();
        }

        return Store(s, "image/png", "png", png, ow, oh);
    }

    /// <summary>Adds the file to the page's assets under a name made from its content, so the same picture on other pages is the same file.</summary>
    private static Result Store(FixedPageState s, string mediaType, string extension, byte[] data, int width, int height)
    {
        string key = Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(data).AsSpan(0, 9)).Replace('+', '-').Replace('/', '_');
        string? url = s.Emit.Assets.Add(mediaType, extension, data, key);
        return url is null ? AssetLimit(s) : new Result(url, width, height, null, key);
    }

    private static (byte, byte, byte) ParseHex(string c)
    {
        if (c.Length == 4)
        {
            return ((byte)(Convert.ToInt32(c.Substring(1, 1), 16) * 17), (byte)(Convert.ToInt32(c.Substring(2, 1), 16) * 17), (byte)(Convert.ToInt32(c.Substring(3, 1), 16) * 17));
        }

        return (Convert.ToByte(c.Substring(1, 2), 16), Convert.ToByte(c.Substring(3, 2), 16), Convert.ToByte(c.Substring(5, 2), 16));
    }
}
