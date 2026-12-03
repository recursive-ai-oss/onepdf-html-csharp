namespace OnePdf.Html.Ocr;

/// <summary>Checks language tags.</summary>
internal static class LanguageTags
{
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
}
