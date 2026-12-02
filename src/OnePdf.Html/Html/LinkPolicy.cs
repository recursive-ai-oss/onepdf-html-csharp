namespace OnePdf.Html;

/// <summary>
/// Which link targets of a PDF reach the output. HTML opened in a browser can run a <c>javascript:</c> URL or reach local files, so only
/// <c>http</c>, <c>https</c> and <c>mailto</c> targets and anchors inside the document are kept (the kept URL is still escaped by the serialiser).
/// </summary>
internal static class LinkPolicy
{
    private const int MaxLength = 8192;

    /// <summary>True when <paramref name="uri"/> may become an <c>href</c>; otherwise <paramref name="reason"/> says why not.</summary>
    internal static bool TryAcceptUri(string uri, out string href, out string reason)
    {
        href = string.Empty;
        reason = string.Empty;
        string s = uri.Trim();
        if (s.Length == 0)
        {
            reason = "the link target is empty";
            return false;
        }

        if (s.Length > MaxLength)
        {
            reason = "the link target is too long";
            return false;
        }

        foreach (char c in s)
        {
            // Browsers drop tabs and newlines inside a URL, so "java<TAB>script:" is a script URL; refuse any control character.
            if (c < 0x20 || c == 0x7f || (c >= 0x80 && c < 0xa0))
            {
                reason = "the link target contains control characters";
                return false;
            }
        }

        int colon = s.IndexOf(':', StringComparison.Ordinal);
        if (colon <= 0 || !IsScheme(s.AsSpan(0, colon)))
        {
            reason = "the link target has no URL scheme";
            return false;
        }

        string scheme = s[..colon].ToLowerInvariant();
        switch (scheme)
        {
            case "http":
            case "https":
                if (!s.AsSpan(colon + 1).StartsWith("//", StringComparison.Ordinal) || s.Length <= colon + 3)
                {
                    reason = "the web address has no host";
                    return false;
                }

                break;
            case "mailto":
                if (s.Length == colon + 1)
                {
                    reason = "the mail address is empty";
                    return false;
                }

                break;
            default:
                reason = $"the '{scheme}' scheme is not kept (only http, https and mailto are)";
                return false;
        }

        href = s;
        return true;
    }

    private static bool IsScheme(ReadOnlySpan<char> s)
    {
        if (!char.IsAsciiLetter(s[0]))
        {
            return false;
        }

        foreach (char c in s)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '+' or '-' or '.'))
            {
                return false;
            }
        }

        return true;
    }
}
