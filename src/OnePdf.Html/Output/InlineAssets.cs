using System.Globalization;

namespace OnePdf.Html;

/// <summary>
/// The pictures of one page that are written into its HTML as <c>data:</c> URIs. While the page is built, each stands in the markup as a placeholder (the
/// converter's random nonce and the picture's number); they are turned into base64 text only as the page is written, in small pieces, so a page with
/// large pictures never holds their text.
/// </summary>
internal sealed class InlineAssets
{
    /// <summary>Characters of a picture's number in a placeholder.</summary>
    internal const int IndexDigits = 8;

    // A multiple of three, so each piece of base64 text stands on its own and the pieces add up to the text of the whole picture.
    private const int PieceBytes = 3072;

    internal InlineAssets(string nonce, IReadOnlyList<byte[]> data)
    {
        Nonce = nonce;
        Data = data;
    }

    internal string Nonce { get; }

    internal IReadOnlyList<byte[]> Data { get; }

    internal static string Placeholder(string nonce, int index) => nonce + index.ToString("x" + IndexDigits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    internal static long Base64Length(int bytes) => 4L * ((bytes + 2) / 3);

    /// <summary>Writes <paramref name="template"/> with every placeholder replaced by its picture's base64 text.</summary>
    internal void Write(string template, TextWriter writer)
    {
        int from = 0;
        while (true)
        {
            int at = template.IndexOf(Nonce, from, StringComparison.Ordinal);
            int digitsAt = at + Nonce.Length;
            if (at < 0 || digitsAt + IndexDigits > template.Length
                || !int.TryParse(template.AsSpan(digitsAt, IndexDigits), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int index)
                || (uint)index >= (uint)Data.Count)
            {
                // Not a placeholder (nothing but this page's own markup holds the nonce, so this only ends the scan).
                writer.Write(template.AsSpan(from));
                return;
            }

            writer.Write(template.AsSpan(from, at - from));
            WriteBase64(Data[index], writer);
            from = digitsAt + IndexDigits;
        }
    }

    private static void WriteBase64(byte[] data, TextWriter writer)
    {
        Span<char> chars = stackalloc char[PieceBytes / 3 * 4];
        for (int i = 0; i < data.Length; i += PieceBytes)
        {
            int n = Math.Min(PieceBytes, data.Length - i);
            Convert.TryToBase64Chars(data.AsSpan(i, n), chars, out int written);
            writer.Write(chars[..written]);
        }
    }
}
