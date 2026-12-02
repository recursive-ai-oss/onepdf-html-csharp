namespace OnePdf.Html;

/// <summary>Reads weight, slant and family from a PDF font name, the only place the text layer says it.</summary>
internal static class FontStyle
{
    internal static bool IsBold(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return false;
        }

        return Has(name, "bold") || Has(name, "black") || Has(name, "heavy") || Has(name, "demi") || Has(name, "-bd") || Has(name, ",bd");
    }

    internal static bool IsItalic(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return false;
        }

        return Has(name, "italic") || Has(name, "oblique") || Has(name, "slanted") || Has(name, "-it") && !Has(name, "-ide");
    }

    /// <summary>
    /// A generic CSS family for the font: "mono" for fixed-width names, "serif" for the usual serif families, otherwise "sans". A guess from the name,
    /// which is all a PDF that does not describe its fonts gives.
    /// </summary>
    internal static string Family(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return "sans";
        }

        if (Has(name, "mono") || Has(name, "courier") || Has(name, "consolas") || Has(name, "typewriter") || Has(name, "lucidacon") || Has(name, "menlo") || Has(name, "cousine"))
        {
            return "mono";
        }

        if (Has(name, "sans") || Has(name, "arial") || Has(name, "helvet") || Has(name, "calibri") || Has(name, "verdana") || Has(name, "tahoma") || Has(name, "gothic"))
        {
            return "sans";
        }

        if (Has(name, "times") || Has(name, "serif") || Has(name, "roman") || Has(name, "georgia") || Has(name, "garamond") || Has(name, "palatino") || Has(name, "minion")
            || Has(name, "cambria") || Has(name, "bookman") || Has(name, "century") || Has(name, "baskerville") || Has(name, "caslon") || Has(name, "tinos") || Has(name, "cmr") || Has(name, "mincho") || Has(name, "song"))
        {
            return "serif";
        }

        return "sans";
    }

    private static bool Has(string name, string part) => name.Contains(part, StringComparison.OrdinalIgnoreCase);
}
