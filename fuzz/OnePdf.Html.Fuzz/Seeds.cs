using System.Security.Cryptography;

namespace OnePdf.Html.Fuzz;

/// <summary>Starting inputs for each target, in the layout the target reads.</summary>
internal static class Seeds
{
    private const int MaxPdfBytes = 96 * 1024;
    private const int MaxFiles = 300;

    private static readonly string[] Templates =
    [
        "Page <span class=\"pageNumber\"></span> of <span class=\"totalPages\"></span>",
        "<div style=\"font-size:8px\"><span class=\"title\"></span> <b>bold</b></div>",
        "<script>alert(1)</script><img src=\"x\" onerror=\"alert(2)\">",
        "<a href=\"javascript:alert(1)\">x</a><a href=\"HTTP://example.org/\">y</a>",
        "<img src=\"data:image/png;base64,AAAA\"><img src=\"http://example.org/a.png\"><img src=\"file:///etc/passwd\">",
        "<table><tr><td class=\"date\"></td><td class=\"url\"></td></tr></table>",
        "<style>@import url(http://example.org/a.css);</style><p style=\"background:url(javascript:1)\">t</p>",
        "<iframe srcdoc=\"<script>1</script>\"></iframe><object data=\"x\"></object><embed src=\"y\">",
        "<div class=\"pageNumber\" on\"x=1 onclick=2 =3 a\\\"b>text</div>",
        "<svg onload=\"1\"><script>1</script><use href=\"http://example.org/a.svg#b\"/></svg>",
        "<p>&amp;&lt;&#0;&#x110000;&#xD800;&notanentity; \u202e\ud800</p>",
    ];

    private static readonly string[] Documents =
    [
        "<h1>Title</h1><p>Hello <a href=\"https://example.org/\">world</a></p>",
        "<!DOCTYPE html><html><head><title>T</title><style>p{color:red}</style></head><body><h2>Two</h2><ul><li>a<li>b</ul><table><tr><th>h<td>c</table></body></html>",
        "<p style=\"page-break-after:always\">one</p><p>two</p><img src=\"data:image/gif;base64,R0lGODlhAQABAAAAACw=\">",
        "<div style=\"column-count:2\">" + "text " + "</div>",
        "<p>\u05E9\u05DC\u05D5\u05DD \u0627\u0644\u0639\u0631\u0628\u064A\u0629 \u3042\u3044</p>",
        "<link rel=stylesheet href=\"http://example.org/a.css\"><p onclick=x>t</p><script>document.write(1)</script>",
        "<img src=\"../outside.png\"><img src=\"file:///etc/hostname\"><a href=\"javascript:1\">j</a>",
    ];

    public static int Run(string target, string outDir, string[] extraDirs)
    {
        Directory.CreateDirectory(outDir);
        int n = 0;
        switch (target)
        {
            case "semantic":
            case "fixed":
                foreach (string f in PdfFiles(extraDirs))
                {
                    byte[] pdf = File.ReadAllBytes(f);
                    byte flags = (byte)(n * 37);
                    byte api = (byte)(n % 16);
                    Write(outDir, f, [flags, api, .. pdf]);
                    n++;
                }

                break;
            case "ocr":
                Write(outDir, "lang1", [0, .. "en,de,zh-Hans,ar,x-private,\u00e9"u8]);
                Write(outDir, "lang2", [2, .. "sr-Latn-RS en-US\0\0a-b-c-d-e-f-g-h-i-j-k-l-m-n"u8]);
                for (int i = 1; i <= 24; i++)
                {
                    var rnd = new Random(i);
                    byte[] script = new byte[40 + (i * 12)];
                    rnd.NextBytes(script);
                    Write(outDir, "stand" + i, [(byte)((i & 1) == 0 ? 3 : 7), .. script]);
                }

                break;
            case "template":
                foreach (string t in Templates)
                {
                    Write(outDir, t, System.Text.Encoding.UTF8.GetBytes(t));
                }

                break;
            case "html":
                for (int i = 0; i < Documents.Length; i++)
                {
                    string t1 = Templates[i % Templates.Length];
                    string t2 = Templates[(i + 3) % Templates.Length];
                    string joined = Documents[i] + "\0" + t1 + "\0" + t2 + "\0" + "Header text";
                    Write(outDir, "doc" + i, [(byte)(0x3F + (i * 5)), .. System.Text.Encoding.UTF8.GetBytes(joined)]);
                }

                break;
            case "cli":
                // 0xC0 + n picks option n from the tool's vocabulary; 0 separates literal arguments.
                Write(outDir, "c1", [0xC2, 0xC0 + 7, 0, .. "in.pdf"u8]);
                Write(outDir, "c2", [0xC1, .. "in.html"u8, 0xC5, .. "out.pdf"u8]);
                Write(outDir, "c3", [.. "in.pdf"u8, 0xC6, 0xC0 + 3, .. "1-3,5"u8, 0xC0 + 10, 0, 0xC0 + 12, 0xC0 + 14]);
                Write(outDir, "c4", [0xC0 + 51, 0, 0xC0 + 55, .. "A4"u8, 0xC0 + 20, 0xC0 + 34, .. "web"u8]);
                Write(outDir, "c5", [0xC0 + 41, .. "foo<b>"u8, 0, 0xC0 + 48, .. "2026-01-01"u8, 0, .. "-"u8]);
                Write(outDir, "c6", [0xC1, 0xC0 + 22, .. "1,2,3,4"u8, 0, .. "-"u8]);
                break;
            default:
                Console.Error.WriteLine("unknown target " + target);
                return 2;
        }

        Console.WriteLine(Directory.GetFiles(outDir).Length + " seeds in " + outDir);
        return 0;
    }

    private static IEnumerable<string> PdfFiles(string[] extraDirs)
    {
        string root = Repo.Root();
        var dirs = new List<string>();
        foreach (string sub in new[] { "testdata/generated", "testdata/repros", "testdata/smoke", "testdata/eval/files", "testdata/eval/heldout", "testdata/eval/semantic", "testdata/eval/scan" })
        {
            string d = Path.Combine(root, sub);
            if (Directory.Exists(d))
            {
                dirs.Add(d);
            }
        }

        dirs.AddRange(extraDirs.Where(Directory.Exists));
        int count = 0;
        foreach (string d in dirs)
        {
            foreach (string f in Directory.EnumerateFiles(d, "*.pdf", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            {
                if (new FileInfo(f).Length <= MaxPdfBytes && count < MaxFiles)
                {
                    count++;
                    yield return f;
                }
            }
        }
    }

    private static void Write(string dir, string key, byte[] content) =>
        File.WriteAllBytes(Path.Combine(dir, "seed-" + Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key)))[..12].ToLowerInvariant()), content);
}
