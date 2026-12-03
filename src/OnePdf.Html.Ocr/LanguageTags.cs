namespace OnePdf.Html.Ocr;

/// <summary>Reads language tags: well-formedness and whether the recognizer can read the language's script.</summary>
internal static class LanguageTags
{
    // Primary subtags whose script the recognizer (Latin, Greek and Cyrillic in one model) cannot read.
    private static readonly HashSet<string> Unsupported = new(StringComparer.OrdinalIgnoreCase)
    {
        "zh", "ja", "ko", "yue", "wuu", "ar", "arz", "fa", "ur", "ps", "sd", "ug", "ckb", "he", "yi", "hi", "mr", "ne", "sa", "bn", "as", "gu", "pa", "ta", "te", "kn", "ml", "si",
        "th", "lo", "km", "my", "ka", "hy", "am", "ti", "dv", "bo",
    };

    // Script subtags that name an unsupported script whatever the language.
    private static readonly HashSet<string> UnsupportedScripts = new(StringComparer.OrdinalIgnoreCase)
    {
        "Hans", "Hant", "Hani", "Jpan", "Kore", "Hang", "Arab", "Hebr", "Deva", "Beng", "Thai", "Taml", "Telu", "Knda", "Mlym", "Sinh", "Laoo", "Khmr", "Mymr", "Geor", "Armn", "Ethi", "Tibt",
    };

    internal static bool IsWellFormed(string? tag)
    {
        if (string.IsNullOrEmpty(tag) || tag.Length > 35)
        {
            return false;
        }

        string[] parts = tag.Split('-');
        for (int i = 0; i < parts.Length; i++)
        {
            string p = parts[i];
            if (p.Length is < 1 or > 8)
            {
                return false;
            }

            foreach (char c in p)
            {
                if (!(c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9'))
                {
                    return false;
                }
            }
        }

        return parts[0].Length is >= 2 and <= 8 && parts[0].All(static c => char.IsAsciiLetter(c));
    }

    /// <summary>True when the recognizer can read the language's script.</summary>
    internal static bool IsReadable(string tag)
    {
        string[] parts = tag.Split('-');
        foreach (string p in parts.Skip(1))
        {
            if (p.Length == 4 && UnsupportedScripts.Contains(p))
            {
                return false;
            }
        }

        return !Unsupported.Contains(parts[0]);
    }
}
