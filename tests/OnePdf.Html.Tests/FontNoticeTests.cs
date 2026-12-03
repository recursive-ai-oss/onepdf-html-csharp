using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace OnePdf.Html.Tests;

/// <summary>The web fonts built from open-licence outlines carry the source's copyright and the licence in their name table; other fonts carry no such notice.</summary>
public partial class FontNoticeTests
{
    private const string Url = "https://openfontlicense.org";

    [GeneratedRegex("data:font/woff2;base64,([A-Za-z0-9+/=]+)")]
    private static partial Regex InlineFont();

    /// <summary>The name table strings (name ID to text) of a WOFF2 file whose tables are stored untransformed, as OneFont writes them.</summary>
    private static Dictionary<int, string> Names(byte[] woff2)
    {
        Assert.Equal("wOF2", Encoding.ASCII.GetString(woff2, 0, 4));
        int tables = BinaryPrimitives.ReadUInt16BigEndian(woff2.AsSpan(12));
        uint compressed = BinaryPrimitives.ReadUInt32BigEndian(woff2.AsSpan(20));
        int p = 48;
        var lengths = new List<(string Tag, int Length)>();
        string[] known = ["cmap", "head", "hhea", "hmtx", "maxp", "name"];
        for (int i = 0; i < tables; i++)
        {
            byte flags = woff2[p++];
            int index = flags & 0x3F;
            string tag;
            if (index == 63)
            {
                tag = Encoding.ASCII.GetString(woff2, p, 4);
                p += 4;
            }
            else
            {
                tag = index < known.Length ? known[index] : "#" + index;
            }

            Assert.True(tag is not ("glyf" or "loca"), "glyf and loca are transformed in WOFF2");
            lengths.Add((tag, (int)ReadBase128(woff2, ref p)));
        }

        byte[] sfnt = new byte[lengths.Sum(static l => l.Length)];
        using var brotli = new BrotliStream(new MemoryStream(woff2, p, (int)compressed), CompressionMode.Decompress);
        brotli.ReadExactly(sfnt);
        int at = 0;
        foreach ((string tag, int length) in lengths)
        {
            if (tag == "name")
            {
                return ParseName(sfnt.AsSpan(at, length));
            }

            at += length;
        }

        throw new InvalidOperationException("no name table");
    }

    private static uint ReadBase128(byte[] d, ref int p)
    {
        uint v = 0;
        for (int i = 0; i < 5; i++)
        {
            byte b = d[p++];
            v = (v << 7) | (uint)(b & 0x7F);
            if ((b & 0x80) == 0)
            {
                return v;
            }
        }

        throw new InvalidOperationException("bad UIntBase128");
    }

    private static Dictionary<int, string> ParseName(ReadOnlySpan<byte> t)
    {
        var result = new Dictionary<int, string>();
        int count = BinaryPrimitives.ReadUInt16BigEndian(t[2..]);
        int storage = BinaryPrimitives.ReadUInt16BigEndian(t[4..]);
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> r = t.Slice(6 + (i * 12), 12);
            if (BinaryPrimitives.ReadUInt16BigEndian(r) != 3)
            {
                continue;
            }

            int id = BinaryPrimitives.ReadUInt16BigEndian(r[6..]);
            int len = BinaryPrimitives.ReadUInt16BigEndian(r[8..]);
            int off = BinaryPrimitives.ReadUInt16BigEndian(r[10..]);
            result[id] = Encoding.BigEndianUnicode.GetString(t.Slice(storage + off, len));
        }

        return result;
    }

    private static List<byte[]> InlineFonts(string html) =>
        InlineFont().Matches(html).Select(static m => Convert.FromBase64String(m.Groups[1].Value)).ToList();

    private static void AssertLiberationNotice(Dictionary<int, string> names)
    {
        // The copyright line is the source font's own, word for word (Liberation Sans 2.x).
        Assert.Contains("copyright (c) 2010 Google Corporation", names[0], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("SIL Open Font License, Version 1.1", names[13], StringComparison.Ordinal);
        Assert.Equal(Url, names[14]);
        // The face is named by the converter, never by the source.
        Assert.DoesNotContain("Liberation", names[1], StringComparison.Ordinal);
        Assert.Equal("Page", names[1]);
    }

    public static TheoryData<PdfHtmlMode> Modes() => new() { PdfHtmlMode.FixedLayout, PdfHtmlMode.Semantic };

    [Theory]
    [MemberData(nameof(Modes))]
    public void InlineFontsOfNonEmbeddedHelveticaCarryTheLiberationNotice(PdfHtmlMode mode)
    {
        byte[] pdf = MiniPdf.Build([new MiniPage(["Hello, licensed world"])]);
        string html = PdfHtml.Convert(pdf, new PdfHtmlOptions { Mode = mode });
        List<byte[]> fonts = InlineFonts(html);
        Assert.NotEmpty(fonts);
        foreach (byte[] f in fonts)
        {
            Dictionary<int, string> names = Names(f);
            if (names[1] == "Page")
            {
                AssertLiberationNotice(names);
            }
        }

        Assert.Contains(fonts, static f => Names(f).ContainsKey(13));
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public void FontFilesOfNonEmbeddedHelveticaCarryTheLiberationNotice(PdfHtmlMode mode)
    {
        string dir = ConverterTests.NewTempDir();
        try
        {
            byte[] pdf = MiniPdf.Build([new MiniPage(["Hello, licensed world"])]);
            PdfHtml.Convert(pdf, Path.Combine(dir, "doc.html"), new PdfHtmlOptions { Mode = mode, Assets = PdfHtmlAssetMode.Files });
            string[] files = Directory.GetFiles(Path.Combine(dir, "doc_files"), "*.woff2");
            Assert.NotEmpty(files);
            int withNotice = 0;
            foreach (string file in files)
            {
                Dictionary<int, string> names = Names(File.ReadAllBytes(file));
                if (names.ContainsKey(13))
                {
                    AssertLiberationNotice(names);
                    withNotice++;
                }
            }

            Assert.True(withNotice > 0, "no font file carries the notice");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public void FontsFromEmbeddedProgramsCarryNoNotice(PdfHtmlMode mode)
    {
        string html = PdfHtml.Convert(TestData.Of("generated", "chrome-single-column-en.pdf"), new PdfHtmlOptions { Mode = mode });
        List<byte[]> fonts = InlineFonts(html);
        Assert.NotEmpty(fonts);
        foreach (byte[] f in fonts)
        {
            Dictionary<int, string> names = Names(f);
            Assert.False(names.ContainsKey(0) || names.ContainsKey(13) || names.ContainsKey(14), "a font of an embedded program carries a licence notice");
        }
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public void OutputWithNoticesIsDeterministic(PdfHtmlMode mode)
    {
        byte[] pdf = MiniPdf.Build([new MiniPage(["Hello, licensed world", "Second line"])]);
        var options = new PdfHtmlOptions { Mode = mode };
        Assert.Equal(PdfHtml.Convert(pdf, options), PdfHtml.Convert(pdf, options));
    }

    [Fact]
    public void RewrittenFontKeepsValidChecksums()
    {
        var fb = new OneFont.FontBuilder(1000) { FamilyName = "Page" };
        fb.Map('A', fb.AddGlyph(null, 600));
        byte[] sfnt = fb.Build();
        byte[] with = SfntNames.WithNotice(sfnt, new FontNotice("Copyright 2020 Someone"));
        Assert.NotSame(sfnt, with);

        // OpenType, "head": the sum of the whole file, with the adjustment, is 0xB1B0AFBA.
        Assert.Equal(0xB1B0AFBAu, Sum(with));
        int tables = BinaryPrimitives.ReadUInt16BigEndian(with.AsSpan(4));
        for (int i = 0; i < tables; i++)
        {
            ReadOnlySpan<byte> e = with.AsSpan(12 + (i * 16), 16);
            uint expected = BinaryPrimitives.ReadUInt32BigEndian(e[4..]);
            int off = (int)BinaryPrimitives.ReadUInt32BigEndian(e[8..]);
            int len = (int)BinaryPrimitives.ReadUInt32BigEndian(e[12..]);
            byte[] t = with.AsSpan(off, len).ToArray();
            if (Encoding.ASCII.GetString(e[..4]) == "head")
            {
                t.AsSpan(8, 4).Clear();
            }

            Array.Resize(ref t, (len + 3) & ~3);
            Assert.Equal(expected, Sum(t));
        }

        Dictionary<int, string> names = ParseName(NameTable(with));
        Assert.Equal("Copyright 2020 Someone", names[0]);
        Assert.Equal("Page", names[1]);
    }

    private static ReadOnlySpan<byte> NameTable(byte[] sfnt)
    {
        int tables = BinaryPrimitives.ReadUInt16BigEndian(sfnt.AsSpan(4));
        for (int i = 0; i < tables; i++)
        {
            ReadOnlySpan<byte> e = sfnt.AsSpan(12 + (i * 16), 16);
            if (Encoding.ASCII.GetString(e[..4]) == "name")
            {
                return sfnt.AsSpan((int)BinaryPrimitives.ReadUInt32BigEndian(e[8..]), (int)BinaryPrimitives.ReadUInt32BigEndian(e[12..]));
            }
        }

        throw new InvalidOperationException("no name table");
    }

    private static uint Sum(byte[] d)
    {
        uint s = 0;
        for (int i = 0; i + 4 <= d.Length; i += 4)
        {
            s = unchecked(s + BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(i)));
        }

        return s;
    }
}
