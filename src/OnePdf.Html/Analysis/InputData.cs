namespace OnePdf.Html;

/// <summary>The bytes of the PDF, read into memory at most once and only when something (the page picture) needs them.</summary>
internal sealed class InputData
{
    private readonly string? _path;
    private readonly long _maxBytes;
    private readonly Lock _gate = new();
    private ReadOnlyMemory<byte>? _bytes;

    internal InputData(string path, long maxBytes)
    {
        _path = path;
        _maxBytes = maxBytes;
    }

    internal InputData(ReadOnlyMemory<byte> bytes)
    {
        _bytes = bytes;
        _maxBytes = long.MaxValue;
    }

    internal string? FileStem => _path is null ? null : Path.GetFileNameWithoutExtension(_path);

    internal ReadOnlyMemory<byte> GetBytes()
    {
        lock (_gate)
        {
            if (_bytes is { } b)
            {
                return b;
            }

            using var fs = new FileStream(_path!, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (fs.Length > _maxBytes)
            {
                throw new PdfHtmlLimitException($"The file is {fs.Length} bytes; the limit is {_maxBytes}.");
            }

            byte[] data = new byte[(int)fs.Length];
            fs.ReadExactly(data);
            _bytes = data;
            return data;
        }
    }

    /// <summary>Reads a stream to memory, refusing more than <paramref name="maxBytes"/> before allocating beyond what has been read.</summary>
    internal static byte[] ReadAll(Stream s, long maxBytes)
    {
        if (s.CanSeek)
        {
            long remaining = s.Length - s.Position;
            if (remaining > maxBytes)
            {
                throw new PdfHtmlLimitException($"The input is {remaining} bytes; the limit is {maxBytes}.");
            }
        }

        using var ms = new MemoryStream();
        byte[] buf = new byte[81920];
        int n;
        while ((n = s.Read(buf, 0, buf.Length)) > 0)
        {
            if (ms.Length + n > maxBytes)
            {
                throw new PdfHtmlLimitException($"The input is larger than the limit of {maxBytes} bytes.");
            }

            ms.Write(buf, 0, n);
        }

        return ms.ToArray();
    }
}
