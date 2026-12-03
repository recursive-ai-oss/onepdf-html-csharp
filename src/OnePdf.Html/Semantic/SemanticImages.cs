using OneImage;
using OneImage.Pdf;
using OnePdf.Text;

namespace OnePdf.Html;

/// <summary>Writes the images of a page as assets (a JPEG passed through when a browser can show it as stored, otherwise PNG) and wraps them in <c>figure</c> nodes.</summary>
internal static class SemanticImages
{
    private static int s_registered;

    internal static SNode? Figure(EmitContext c, PageImage im, string? alt)
    {
        SNode? img = Image(c, im, alt);
        if (img is null)
        {
            return null;
        }

        var fig = new SNode("figure");
        fig.Kids.Add(img);
        return fig;
    }

    /// <summary>
    /// A figure drawn with paths has no image object to pass through, so the area it covers is cut from the page picture (drawn once per page at the
    /// raster resolution) and written as a PNG. Text inside the area is part of the picture; the text layer carries it too.
    /// </summary>
    internal static SNode? RegionImage(EmitContext c, OneImage.Image raster, double dpi, PdfRectangle area, double pageHeight, string? alt)
    {
        double k = dpi / 72.0;
        int x0 = Math.Clamp((int)Math.Floor((area.Left - 1) * k), 0, raster.Width - 1);
        // The area is in text space (y up); picture rows count from the top.
        int y0 = Math.Clamp((int)Math.Floor((pageHeight - area.Top - 1) * k), 0, raster.Height - 1);
        int x1 = Math.Clamp((int)Math.Ceiling((area.Right + 1) * k), x0 + 1, raster.Width);
        int y1 = Math.Clamp((int)Math.Ceiling((pageHeight - area.Bottom + 1) * k), y0 + 1, raster.Height);
        using var ms = new MemoryStream();
        try
        {
            // The page picture is drawn lazily, so a drawing failure (a page whose transforms leave the finite range, say) surfaces while the piece is
            // encoded. The figure is then left out and reported; the text layer still carries the page's text.
            OneImage.Image piece = raster.Crop(x0, y0, x1 - x0, y1 - y0);
            piece.Save(ms, PngFormat.Instance, cancellationToken: c.CancellationToken);
        }
        catch (OneImage.ImageException ex)
        {
            c.Report(PdfSeverity.Error, "raster-failed", "a figure picture was left out because the page picture could not be drawn: " + ex.Message);
            return null;
        }

        string? url = c.Assets.Add("image/png", "png", ms.ToArray());
        if (url is null)
        {
            c.Report(PdfSeverity.Warning, "assets-limit", "a figure picture was left out because the page reached its asset limit");
            return null;
        }

        var img = new SNode("img");
        img.Set("src", url).Set("alt", alt ?? string.Empty).Set("width", RunBuilder.Num(x1 - x0)).Set("height", RunBuilder.Num(y1 - y0)).Set("loading", "lazy").Set("decoding", "async");
        return img;
    }

    internal static SNode? Image(EmitContext c, PageImage im, string? alt)
    {
        if (Interlocked.Exchange(ref s_registered, 1) == 0)
        {
            PdfImageCodecs.Register(PdfImageDecoderRegistry.Default);
        }

        c.CancellationToken.ThrowIfCancellationRequested();
        PdfImageData data;
        try
        {
            PdfImageData? first = im.Image.GetData(new PdfImageOptions { PreferEncoded = true }, c.CancellationToken);
            if (first is null || first.IsStencil)
            {
                return null;
            }

            data = first;
            string? url;
            int w = data.Width;
            int h = data.Height;
            if (CanPassThrough(data))
            {
                url = c.Assets.Add("image/jpeg", "jpg", data.EncodedData.ToArray());
            }
            else
            {
                // Decoding and converting a large picture takes many times its size in memory; pages converting at the same time take turns.
                using ImageBudget.Lease lease = c.Document.Images.Enter((long)data.Width * data.Height, c.CancellationToken);
                if (!data.IsDecoded)
                {
                    data = im.Image.GetData(PdfImageOptions.Default, c.CancellationToken) ?? data;
                }

                byte[]? png = EncodePng(c, data);
                if (png is null)
                {
                    c.Report(PdfSeverity.Info, "image-skipped", "an image that cannot be shown as a picture (no decoder or an unsupported colour space) was left out");
                    return null;
                }

                url = c.Assets.Add("image/png", "png", png);
                w = data.Width;
                h = data.Height;
            }

            if (url is null)
            {
                c.Report(PdfSeverity.Warning, "assets-limit", "an image was left out because the page reached its asset limit");
                return null;
            }

            var img = new SNode("img");
            img.Set("src", url).Set("alt", alt ?? string.Empty).Set("width", RunBuilder.Num(w)).Set("height", RunBuilder.Num(h)).Set("loading", "lazy").Set("decoding", "async");
            if (alt is null)
            {
                c.Report(PdfSeverity.Info, "image-no-alt", "an image has no description in the PDF; it is written with empty alternative text");
            }

            return img;
        }
        catch (PdfException ex)
        {
            c.Report(PdfSeverity.Warning, "image-failed", "an image could not be read and was left out: " + ex.Message);
            return null;
        }
    }

    private static bool CanPassThrough(PdfImageData d)
    {
        if (d.EncodedFilter != "DCTDecode" || d.EncodedData.Length == 0 || d.Alpha is not null)
        {
            return false;
        }

        PdfImageSemantics s = d.Semantics;
        int comps = s.ColorSpace?.ComponentCount ?? 0;
        // A browser reads the samples as sRGB, so a space that needs a conversion (ICC, Cal, Lab) is decoded and converted instead.
        return s.Decode is null && s.ColorKeyMask is null && comps is 1 or 3 && ColorManagement.IsDevice(s.ColorSpace!) && IsJpeg(d.EncodedData.Span);
    }

    /// <summary>Pixels converted to sRGB at a time; a strip stays under the size that the runtime places on its large-object heap.</summary>
    private const int Strip = 2048;

    private static bool IsJpeg(ReadOnlySpan<byte> b) => b.Length > 4 && b[0] == 0xFF && b[1] == 0xD8;

    private static byte[]? EncodePng(EmitContext c, PdfImageData d)
    {
        if (!d.IsDecoded || d.ColorSpace is null || d.Width <= 0 || d.Height <= 0)
        {
            return null;
        }

        long pixels = (long)d.Width * d.Height;
        if (pixels > c.Options.MaxRasterPixels)
        {
            c.Report(PdfSeverity.Warning, "image-too-large", "an image with more pixels than the raster limit was left out");
            return null;
        }

        int comps = d.ColorSpace.ComponentCount;
        ReadOnlySpan<byte> s = d.Samples.Span;
        if (comps is not (1 or 3 or 4) || s.Length < pixels * comps)
        {
            return null;
        }

        var px = new Rgba32[pixels];
        PdfImageAlpha? alpha = d.Alpha;
        bool device = ColorManagement.IsDevice(d.ColorSpace);
        // Pictures in CMYK, ICC, Cal or Lab spaces are converted once, the way the reference renderer converts them, a strip at a time so the
        // converted copy of a large picture is never held whole.
        byte[]? strip = device ? null : new byte[Strip * 3];
        for (int first = 0; first < pixels; first += Strip)
        {
            int count = (int)Math.Min(Strip, pixels - first);
            if (strip is not null)
            {
                ColorManagement.ConvertSamples(d.ColorSpace, s.Slice(first * comps, count * comps), count, strip);
            }

            for (int k = 0; k < count; k++)
            {
                int i = first + k;
                int o = i * comps;
                byte r;
                byte g;
                byte b;
                switch (strip is not null ? 0 : comps)
                {
                    case 0:
                        r = strip![k * 3];
                        g = strip[(k * 3) + 1];
                        b = strip[(k * 3) + 2];
                        break;
                    case 1:
                        r = g = b = s[o];
                        break;
                    case 3:
                        r = s[o];
                        g = s[o + 1];
                        b = s[o + 2];
                        break;
                    default:
                        r = g = b = 0;
                        break;
                }

                byte a = 255;
                if (alpha is not null && alpha.Width > 0 && alpha.Height > 0)
                {
                    int ax = (int)((long)(i % d.Width) * alpha.Width / d.Width);
                    int ay = (int)((long)(i / d.Width) * alpha.Height / d.Height);
                    a = alpha.Values.Span[(ay * alpha.Width) + ax];
                }

                px[i] = new Rgba32(r, g, b, a);
            }
        }

        OneImage.Image image = OneImage.Image.FromPixels<Rgba32>(px, d.Width, d.Height);
        using var ms = new MemoryStream();
        image.Save(ms, PngFormat.Instance, cancellationToken: c.CancellationToken);
        return ms.ToArray();
    }
}
