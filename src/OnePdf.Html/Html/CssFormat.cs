using System.Globalization;

namespace OnePdf.Html;

/// <summary>Number formatting for generated CSS and attributes: invariant, at most three decimals, no exponent, no negative zero, so output is stable across platforms.</summary>
internal static class CssFormat
{
    internal static string Num(double value)
    {
        if (!double.IsFinite(value))
        {
            return "0";
        }

        double r = Math.Round(value, 3, MidpointRounding.AwayFromZero);
        if (r == 0)
        {
            return "0";
        }

        return r.ToString("0.###", CultureInfo.InvariantCulture);
    }

    internal static string Px(double value) => Num(value) + "px";
}
