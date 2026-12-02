using System.Runtime.CompilerServices;

namespace OnePdf.Html.Tests;

/// <summary>Finds the committed test files from the location of this source file, so tests need no copy step.</summary>
internal static class TestData
{
    internal static string Root { get; } = Locate();

    private static string Locate([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "testdata"));

    internal static string Of(params string[] parts) => Path.Combine([Root, .. parts]);
}
