using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Text;
using OnePdf.Fonts;

namespace OnePdf.Html;

/// <summary>
/// What a web font built from the outlines of an open-licence font has to carry: the source font's copyright lines and the licence, written into the
/// font's <c>name</c> table (OpenType <c>name</c> IDs 0, 13 and 14). The family name stays the converter's own.
/// </summary>
internal sealed class FontNotice
{
    /// <summary>The SIL Open Font License 1.1 notice that goes in name ID 13.</summary>
    internal const string LicenseText = "This Font Software is licensed under the SIL Open Font License, Version 1.1. This license is available with a FAQ at: https://openfontlicense.org";

    /// <summary>Name ID 14: where the licence text is.</summary>
    internal const string LicenseUrl = "https://openfontlicense.org";

    internal FontNotice(string copyright) => Copyright = copyright;

    /// <summary>Name ID 0: the copyright lines of the source fonts, one per line, each once.</summary>
    internal string Copyright { get; }
}

/// <summary>
/// The font provider of a conversion: it answers like the providers a document would use by itself (the substitute fonts of <c>RecursiveAI.OnePdf.Fonts</c> for
/// the standard fonts, then the default chain) and remembers which substitute it gave for each font name, so the web font built from the substitute's
/// outlines can carry the substitute's licence notice. Putting the package's fonts first keeps the output from depending on the fonts installed on the machine.
/// </summary>
internal sealed class FontNotices : IPdfFontProvider
{
    // Name table strings above this size are not read: they are never a notice.
    private const int MaxNameBytes = 16 * 1024;

    private readonly IPdfFontProvider _inner;
    private readonly ConcurrentDictionary<string, PdfSubstituteFont> _given = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, FontNotice?> _notices = new(StringComparer.Ordinal);

    internal FontNotices(IPdfFontProvider? inner) => _inner = inner ?? PdfFontProviders.Default;

    public PdfSubstituteFont? FindFont(PdfFontRequest request)
    {
        PdfSubstituteFont? font = FontsPackage.Provider.FindFont(request) ?? _inner.FindFont(request);
        if (font is not null)
        {
            _given.TryAdd(request.FontName, font);
        }

        return font;
    }

    /// <summary>The notice for a web font built from the outlines the PDF font <paramref name="fontName"/> (as <c>/BaseFont</c>, subset tag removed) draws, or null when they are not from an open-licence font.</summary>
    internal FontNotice? NoticeFor(string? fontName)
    {
        if (string.IsNullOrEmpty(fontName))
        {
            return null;
        }

        string name = fontName.Length > 7 && fontName[6] == '+' ? fontName[7..] : fontName;
        return _notices.GetOrAdd(name, Compute);
    }

    private FontNotice? Compute(string name)
    {
        if (!_given.TryGetValue(name, out PdfSubstituteFont? font))
        {
            return null;
        }

        var lines = new List<string>();
        Collect(font, lines, 0);
        return lines.Count == 0 ? null : new FontNotice(string.Join('\n', lines));
    }

    private static void Collect(PdfSubstituteFont font, List<string> lines, int depth)
    {
        if (depth > 4)
        {
            return;
        }

        try
        {
            if (SfntNames.TryReadOpenLicence(font.Data.Span, out string? copyright) && !lines.Contains(copyright!))
            {
                lines.Add(copyright!);
            }
        }
        catch (IOException)
        {
            // A font file that cannot be read now has no notice to give.
        }

        foreach (PdfSubstituteFont fallback in font.Fallbacks)
        {
            Collect(fallback, lines, depth + 1);
        }
    }

    internal static int Limit => MaxNameBytes;
}

/// <summary>Reads and writes the <c>name</c> table of an sfnt font (OpenType specification, "name — Naming Table"); only what notices need.</summary>
internal static class SfntNames
{
    private readonly record struct Record(ushort Platform, ushort Encoding, ushort Language, ushort NameId, byte[] Data);

    private readonly record struct Entry(uint Tag, uint Checksum, int Offset, int Length);

    /// <summary>
    /// True when the font's name table says it is under the SIL Open Font License (a licence description or URL that names it), with the font's copyright
    /// (name ID 0) as <paramref name="copyright"/>.
    /// </summary>
    internal static bool TryReadOpenLicence(ReadOnlySpan<byte> sfnt, out string? copyright)
    {
        copyright = null;
        if (!TryFindTable(sfnt, "name"u8, out int off, out int len) || !TryRecords(sfnt.Slice(off, len), out List<Record>? records))
        {
            return false;
        }

        string? licence = Best(records!, 13);
        string? url = Best(records!, 14);
        string? text = Best(records!, 0);
        bool open = Mentions(licence) || Mentions(url);
        if (!open || string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        copyright = text.Trim();
        return true;
    }

    private static bool Mentions(string? s) =>
        s is not null && (s.Contains("Open Font License", StringComparison.OrdinalIgnoreCase) || s.Contains("scripts.sil.org/OFL", StringComparison.OrdinalIgnoreCase)
            || s.Contains("openfontlicense.org", StringComparison.OrdinalIgnoreCase));

    /// <summary>The string for a name ID, preferring the Windows (UTF-16) record in US English, then any Windows record, then a Macintosh one.</summary>
    private static string? Best(List<Record> records, ushort id)
    {
        Record? pick = null;
        int rank = int.MaxValue;
        foreach (Record r in records)
        {
            if (r.NameId != id)
            {
                continue;
            }

            int k = r.Platform == 3 ? (r.Language == 0x409 ? 0 : 1) : r.Platform == 0 ? 2 : r.Platform == 1 ? 3 : 9;
            if (k < rank)
            {
                rank = k;
                pick = r;
            }
        }

        if (pick is not { } p)
        {
            return null;
        }

        return p.Platform is 3 or 0 ? Encoding.BigEndianUnicode.GetString(p.Data) : Encoding.Latin1.GetString(p.Data);
    }

    private static bool TryFindTable(ReadOnlySpan<byte> sfnt, ReadOnlySpan<byte> tag, out int offset, out int length)
    {
        offset = length = 0;
        if (!TryDirectory(sfnt, out List<Entry>? dir))
        {
            return false;
        }

        uint t = BinaryPrimitives.ReadUInt32BigEndian(tag);
        foreach (Entry e in dir!)
        {
            if (e.Tag == t)
            {
                offset = e.Offset;
                length = e.Length;
                return true;
            }
        }

        return false;
    }

    private static bool TryDirectory(ReadOnlySpan<byte> sfnt, out List<Entry>? dir)
    {
        dir = null;
        if (sfnt.Length < 12)
        {
            return false;
        }

        uint version = BinaryPrimitives.ReadUInt32BigEndian(sfnt);
        if (version != 0x00010000 && version != 0x4F54544F && version != 0x74727565)
        {
            return false;
        }

        int count = BinaryPrimitives.ReadUInt16BigEndian(sfnt[4..]);
        if (12 + (count * 16L) > sfnt.Length)
        {
            return false;
        }

        var list = new List<Entry>(count);
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> e = sfnt.Slice(12 + (i * 16), 16);
            uint offset = BinaryPrimitives.ReadUInt32BigEndian(e[8..]);
            uint length = BinaryPrimitives.ReadUInt32BigEndian(e[12..]);
            if ((long)offset + length > sfnt.Length)
            {
                return false;
            }

            list.Add(new Entry(BinaryPrimitives.ReadUInt32BigEndian(e), BinaryPrimitives.ReadUInt32BigEndian(e[4..]), (int)offset, (int)length));
        }

        dir = list;
        return true;
    }

    private static bool TryRecords(ReadOnlySpan<byte> table, out List<Record>? records)
    {
        records = null;
        if (table.Length < 6)
        {
            return false;
        }

        int count = BinaryPrimitives.ReadUInt16BigEndian(table[2..]);
        int storage = BinaryPrimitives.ReadUInt16BigEndian(table[4..]);
        if (6 + (count * 12L) > table.Length || storage > table.Length)
        {
            return false;
        }

        var list = new List<Record>(count);
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> r = table.Slice(6 + (i * 12), 12);
            int length = BinaryPrimitives.ReadUInt16BigEndian(r[8..]);
            int offset = BinaryPrimitives.ReadUInt16BigEndian(r[10..]);
            if (length > FontNotices.Limit || (long)storage + offset + length > table.Length)
            {
                continue;
            }

            list.Add(new Record(BinaryPrimitives.ReadUInt16BigEndian(r), BinaryPrimitives.ReadUInt16BigEndian(r[2..]), BinaryPrimitives.ReadUInt16BigEndian(r[4..]),
                BinaryPrimitives.ReadUInt16BigEndian(r[6..]), table.Slice(storage + offset, length).ToArray()));
        }

        records = list;
        return true;
    }

    /// <summary>
    /// The font with name IDs 0, 13 and 14 set from <paramref name="notice"/> (a Windows record and, where the font has Macintosh records, a Macintosh one),
    /// every other name and table kept, checksums and the head table's adjustment recomputed. The input is returned when it is not a well-formed sfnt.
    /// </summary>
    internal static byte[] WithNotice(byte[] sfnt, FontNotice notice)
    {
        if (!TryDirectory(sfnt, out List<Entry>? dir) || !TryFindTable(sfnt, "name"u8, out int nameOff, out int nameLen) || !TryRecords(sfnt.AsSpan(nameOff, nameLen), out List<Record>? old))
        {
            return sfnt;
        }

        var records = old!.Where(static r => r.NameId is not (0 or 13 or 14)).ToList();
        bool mac = records.Exists(static r => r.Platform == 1);
        void Add(ushort id, string value)
        {
            records.Add(new Record(3, 1, 0x409, id, Encoding.BigEndianUnicode.GetBytes(value)));
            if (mac)
            {
                // Macintosh Roman agrees with ASCII and has the copyright sign where Latin-1 has it; anything else is not representable there.
                var b = new byte[value.Length];
                for (int i = 0; i < b.Length; i++)
                {
                    char c = value[i];
                    b[i] = c < 0x80 || c == '\u00A9' ? (byte)c : (byte)'?';
                }

                records.Add(new Record(1, 0, 0, id, b));
            }
        }

        Add(0, notice.Copyright);
        Add(13, FontNotice.LicenseText);
        Add(14, FontNotice.LicenseUrl);
        records.Sort(static (a, b) =>
        {
            int c = a.Platform.CompareTo(b.Platform);
            c = c != 0 ? c : a.Encoding.CompareTo(b.Encoding);
            c = c != 0 ? c : a.Language.CompareTo(b.Language);
            return c != 0 ? c : a.NameId.CompareTo(b.NameId);
        });

        int stringsAt = 6 + (records.Count * 12);
        int total = stringsAt + records.Sum(static r => r.Data.Length);
        if (records.Count > 0xFFFF || total > 0xFFFF * 8)
        {
            return sfnt;
        }

        var name = new byte[total];
        BinaryPrimitives.WriteUInt16BigEndian(name.AsSpan(2), (ushort)records.Count);
        BinaryPrimitives.WriteUInt16BigEndian(name.AsSpan(4), (ushort)stringsAt);
        int at = stringsAt;
        for (int i = 0; i < records.Count; i++)
        {
            Record r = records[i];
            if (at - stringsAt > 0xFFFF || r.Data.Length > 0xFFFF)
            {
                return sfnt;
            }

            Span<byte> h = name.AsSpan(6 + (i * 12), 12);
            BinaryPrimitives.WriteUInt16BigEndian(h, r.Platform);
            BinaryPrimitives.WriteUInt16BigEndian(h[2..], r.Encoding);
            BinaryPrimitives.WriteUInt16BigEndian(h[4..], r.Language);
            BinaryPrimitives.WriteUInt16BigEndian(h[6..], r.NameId);
            BinaryPrimitives.WriteUInt16BigEndian(h[8..], (ushort)r.Data.Length);
            BinaryPrimitives.WriteUInt16BigEndian(h[10..], (ushort)(at - stringsAt));
            r.Data.CopyTo(name, at);
            at += r.Data.Length;
        }

        return Assemble(sfnt, dir!, name);
    }

    private static byte[] Assemble(byte[] sfnt, List<Entry> dir, byte[] name)
    {
        uint nameTag = BinaryPrimitives.ReadUInt32BigEndian("name"u8);
        uint headTag = BinaryPrimitives.ReadUInt32BigEndian("head"u8);
        int headerLen = 12 + (dir.Count * 16);
        long size = headerLen;
        foreach (Entry e in dir)
        {
            size += Pad(e.Tag == nameTag ? name.Length : e.Length);
        }

        if (size > int.MaxValue / 2)
        {
            return sfnt;
        }

        var o = new byte[size];
        sfnt.AsSpan(0, 12).CopyTo(o);
        int pos = headerLen;
        int headAt = -1;
        for (int i = 0; i < dir.Count; i++)
        {
            Entry e = dir[i];
            ReadOnlySpan<byte> data = e.Tag == nameTag ? name : sfnt.AsSpan(e.Offset, e.Length);
            data.CopyTo(o.AsSpan(pos));
            if (e.Tag == headTag && data.Length >= 12)
            {
                headAt = pos;
                // The table's checksum is taken with the adjustment field zero (OpenType, "head").
                o.AsSpan(pos + 8, 4).Clear();
            }

            uint sum = e.Tag == nameTag || e.Tag == headTag ? Checksum(o.AsSpan(pos, Pad(data.Length))) : e.Checksum;
            Span<byte> d = o.AsSpan(12 + (i * 16), 16);
            BinaryPrimitives.WriteUInt32BigEndian(d, e.Tag);
            BinaryPrimitives.WriteUInt32BigEndian(d[4..], sum);
            BinaryPrimitives.WriteUInt32BigEndian(d[8..], (uint)pos);
            BinaryPrimitives.WriteUInt32BigEndian(d[12..], (uint)data.Length);
            pos += Pad(data.Length);
        }

        if (headAt >= 0)
        {
            BinaryPrimitives.WriteUInt32BigEndian(o.AsSpan(headAt + 8), unchecked(0xB1B0AFBAu - Checksum(o)));
        }

        return o;
    }

    private static int Pad(int n) => (n + 3) & ~3;

    private static uint Checksum(ReadOnlySpan<byte> data)
    {
        uint sum = 0;
        int i = 0;
        for (; i + 4 <= data.Length; i += 4)
        {
            sum = unchecked(sum + BinaryPrimitives.ReadUInt32BigEndian(data[i..]));
        }

        if (i < data.Length)
        {
            byte[] last = new byte[4];
            data[i..].CopyTo(last);
            sum = unchecked(sum + BinaryPrimitives.ReadUInt32BigEndian(last));
        }

        return sum;
    }
}
