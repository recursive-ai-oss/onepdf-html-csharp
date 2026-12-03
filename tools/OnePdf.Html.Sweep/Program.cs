using System.Diagnostics;
using OnePdf;
using OnePdf.Html;
using OnePdf.Html.Safety;

namespace OnePdf.Html.Sweep;

// Converts every PDF under the given folders to HTML, in semantic and in fixed-layout mode, one process per file and mode, and writes
// a CSV with one row per conversion. See fuzz/README.md for the commands.
//
//   OnePdf.Html.Sweep --dir <folder>... [--out sweep.csv] [--modes semantic,fixed] [--jobs 1] [--page-seconds 10] [--file-seconds 300]
//                     [--peak-mb 1024] [--limit N] [--skip N] [--lenient-characters]
//
// A hang is any page over --page-seconds, or a file that does not finish within --file-seconds (the child is killed). Over --peak-mb of
// peak working set is a memory finding. Outcomes: ok, typed:<exception> (a documented error for a file that is not usable, counted
// as expected), crash:<exception> (anything else), violation (the output failed the output-safety check), hang, memory.
// Exit code 0 when no row is crash, violation, hang or memory; 1 otherwise; 2 for a usage error.
internal static class Program
{
    private const string Header = "file,mode,outcome,detail,pages,seconds,max_page_seconds,peak_mb,html_bytes,diagnostics,violations,sha256";

    private static int Main(string[] args)
    {
        if (args.Length >= 3 && args[0] == "--child")
        {
            return Child(args[1], args[2], !(args.Length > 4 && args[4] == "lenient"));
        }

        var dirs = new List<string>();
        string outPath = "sweep.csv";
        string[] modes = ["semantic", "fixed"];
        int jobs = 1;
        double pageSeconds = 10;
        double fileSeconds = 300;
        double peakMb = 1024;
        int limit = int.MaxValue;
        int skip = 0;
        bool lenient = false;
        for (int i = 0; i < args.Length; i++)
        {
            string Value() => i + 1 < args.Length ? args[++i] : throw new ArgumentException(args[i] + " needs a value");
            try
            {
                switch (args[i])
                {
                    case "--dir": dirs.Add(Value()); break;
                    case "--out": outPath = Value(); break;
                    case "--modes": modes = Value().Split(',', StringSplitOptions.RemoveEmptyEntries); break;
                    case "--jobs": jobs = int.Parse(Value(), CultureInfo.InvariantCulture); break;
                    case "--page-seconds": pageSeconds = double.Parse(Value(), CultureInfo.InvariantCulture); break;
                    case "--file-seconds": fileSeconds = double.Parse(Value(), CultureInfo.InvariantCulture); break;
                    case "--peak-mb": peakMb = double.Parse(Value(), CultureInfo.InvariantCulture); break;
                    case "--limit": limit = int.Parse(Value(), CultureInfo.InvariantCulture); break;
                    case "--skip": skip = int.Parse(Value(), CultureInfo.InvariantCulture); break;
                    case "--lenient-characters": lenient = true; break;
                    default: throw new ArgumentException("unknown option " + args[i]);
                }
            }
            catch (Exception e) when (e is ArgumentException or FormatException)
            {
                Console.Error.WriteLine(e.Message);
                return 2;
            }
        }

        if (dirs.Count == 0 || modes.Any(static m => m is not ("semantic" or "fixed")) || jobs < 1)
        {
            Console.Error.WriteLine("usage: OnePdf.Html.Sweep --dir <folder>... [--out file.csv] [--modes semantic,fixed] [--jobs n] [--page-seconds s] [--file-seconds s] [--peak-mb m] [--limit n] [--skip n] [--lenient-characters]");
            return 2;
        }

        var files = new List<string>();
        foreach (string d in dirs)
        {
            if (!Directory.Exists(d))
            {
                Console.Error.WriteLine("no such folder: " + d);
                return 2;
            }

            files.AddRange(Directory.EnumerateFiles(d, "*.pdf", SearchOption.AllDirectories).Order(StringComparer.Ordinal));
        }

        files = files.Skip(skip).Take(limit).ToList();
        Console.Error.WriteLine($"{files.Count} files x {modes.Length} modes, {jobs} at a time");
        var work = new List<(string File, string Mode)>(files.SelectMany(f => modes.Select(m => (f, m))));
        var rows = new string?[work.Count];
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var clock = Stopwatch.StartNew();
        int next = -1;
        int done = 0;
        object gate = new();
        using var csv = new StreamWriter(outPath, false, new UTF8Encoding(false)) { NewLine = "\n" };
        csv.WriteLine(Header);
        var workers = new Task[jobs];
        for (int w = 0; w < jobs; w++)
        {
            workers[w] = Task.Run(() =>
            {
                while (true)
                {
                    int i = Interlocked.Increment(ref next);
                    if (i >= work.Count)
                    {
                        return;
                    }

                    (string file, string mode) = work[i];
                    string row = RunOne(file, mode, pageSeconds, fileSeconds, peakMb, lenient, out string outcome);
                    lock (gate)
                    {
                        rows[i] = row;
                        string key = outcome.Split(':')[0];
                        counts[key] = counts.GetValueOrDefault(key) + 1;
                        csv.WriteLine(row);
                        csv.Flush();
                        done++;
                        if (done % 50 == 0)
                        {
                            Console.Error.WriteLine($"{done}/{work.Count} after {clock.Elapsed.TotalSeconds:F0} s");
                        }
                    }
                }
            });
        }

        Task.WaitAll(workers);
        Console.WriteLine($"{work.Count} conversions in {clock.Elapsed.TotalSeconds:F0} s: " + string.Join(", ", counts.OrderBy(static kv => kv.Key, StringComparer.Ordinal).Select(static kv => kv.Key + " " + kv.Value)));
        bool bad = counts.Keys.Any(static k => k is "crash" or "violation" or "hang" or "memory");
        foreach (string? r in rows.Where(static r => r is not null && (r.Contains(",crash:", StringComparison.Ordinal) || r.Contains(",violation,", StringComparison.Ordinal)
            || r.Contains(",hang,", StringComparison.Ordinal) || r.Contains(",memory,", StringComparison.Ordinal))))
        {
            Console.WriteLine("FINDING " + r);
        }

        return bad ? 1 : 0;
    }

    // ---------------------------------------------------------------- parent: one child process per conversion

    private static string RunOne(string file, string mode, double pageSeconds, double fileSeconds, double peakMb, bool lenient, out string outcome)
    {
        string? exe = Environment.ProcessPath;
        string self = typeof(Program).Assembly.Location;
        var psi = new ProcessStartInfo(exe!) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        if (Path.GetFileNameWithoutExtension(exe) == "dotnet")
        {
            psi.ArgumentList.Add(self);
        }

        psi.ArgumentList.Add("--child");
        psi.ArgumentList.Add(file);
        psi.ArgumentList.Add(mode);
        psi.ArgumentList.Add(pageSeconds.ToString(CultureInfo.InvariantCulture));
        psi.ArgumentList.Add(lenient ? "lenient" : "strict");
        var sw = Stopwatch.StartNew();
        using Process p = Process.Start(psi)!;
        Task<string> stdout = p.StandardOutput.ReadToEndAsync();
        Task<string> stderr = p.StandardError.ReadToEndAsync();
        double peakSeen = 0;
        bool killed = false;
        string killReason = "";
        while (!p.WaitForExit(100))
        {
            try
            {
                p.Refresh();
                peakSeen = Math.Max(peakSeen, p.WorkingSet64 / 1048576.0);
            }
            catch (InvalidOperationException)
            {
            }

            if (sw.Elapsed.TotalSeconds > fileSeconds)
            {
                killReason = $"file not finished after {fileSeconds:F0} s";
            }
            else if (peakSeen > Math.Max(peakMb * 4, 4096))
            {
                killReason = $"working set over {peakSeen:F0} MB";
            }

            if (killReason.Length > 0)
            {
                killed = true;
                p.Kill(true);
                p.WaitForExit();
                break;
            }
        }

        string output = stdout.Result.Trim();
        string errText = stderr.Result.Trim();
        string name = Csv(file);
        if (killed)
        {
            outcome = killReason.StartsWith("file", StringComparison.Ordinal) ? "hang" : "memory";
            return $"{name},{mode},{outcome},{Csv(killReason)},,{sw.Elapsed.TotalSeconds:F2},,{peakSeen:F0},,,,";
        }

        // The child prints one line: outcome|detail|pages|seconds|maxPageSeconds|peakMb|htmlBytes|diagnostics|violations|sha256
        string line = output.Split('\n').LastOrDefault(static l => l.Contains('|', StringComparison.Ordinal)) ?? "";
        string[] f = line.Split('|');
        if (f.Length < 10)
        {
            outcome = "crash";
            string why = errText.Length > 0 ? errText.Split('\n')[0] : "exit code " + p.ExitCode + ", no result";
            return $"{name},{mode},crash:process,{Csv(why)},,{sw.Elapsed.TotalSeconds:F2},,{peakSeen:F0},,,,";
        }

        outcome = f[0];
        double.TryParse(f[5], NumberStyles.Float, CultureInfo.InvariantCulture, out double peak);
        double.TryParse(f[4], NumberStyles.Float, CultureInfo.InvariantCulture, out double maxPage);
        if (outcome == "ok" || outcome.StartsWith("typed", StringComparison.Ordinal))
        {
            if (maxPage > pageSeconds)
            {
                outcome = "hang";
                f[1] = $"a page took {maxPage:F1} s";
            }
            else if (Math.Max(peak, 0) > peakMb)
            {
                outcome = "memory";
                f[1] = $"peak {peak:F0} MB over {peakMb:F0} MB";
            }
        }

        return $"{name},{mode},{Csv(outcome)},{Csv(f[1])},{f[2]},{f[3]},{f[4]},{f[5]},{f[6]},{f[7]},{Csv(f[8])},{f[9]}";
    }

    private static string Csv(string s) => s.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + s.Replace("\"", "\"\"", StringComparison.Ordinal).Replace('\n', ' ').Replace('\r', ' ') + "\"" : s;

    // ---------------------------------------------------------------- child: one conversion, page by page

    private static int Child(string file, string mode, bool strict)
    {
        var options = new PdfHtmlOptions
        {
            Mode = mode == "fixed" ? PdfHtmlMode.FixedLayout : PdfHtmlMode.Semantic,
            MaxDegreeOfParallelism = 1,
        };
        var sw = Stopwatch.StartNew();
        int pages = 0;
        double maxPage = 0;
        long bytes = 0;
        int diagnostics = 0;
        string outcome = "ok";
        string detail = "";
        string violations = "";
        string sha = "";
        using var hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        try
        {
            using PdfHtmlConverter c = PdfHtmlConverter.Open(file, options);
            PdfHtmlDocumentShell shell = c.CreateShell();
            var html = new StringBuilder(shell.Prefix);
            hash.AppendData(Encoding.UTF8.GetBytes(shell.Prefix));
            foreach (int index in c.SelectedPages)
            {
                var t = Stopwatch.StartNew();
                PdfHtmlPage page = c.ConvertPage(index);
                maxPage = Math.Max(maxPage, t.Elapsed.TotalSeconds);
                pages++;
                bytes += page.Html.Length;
                html.Append(page.Html);
                hash.AppendData(Encoding.UTF8.GetBytes(page.Html));
                // The document is checked in pieces of a few MiB of text, each opened with the document's head: the check parses what it is given in
                // one piece, and a whole book of inline pictures would need several times its size.
                if (html.Length > 4 << 20)
                {
                    html.Append(shell.Suffix);
                    CheckPiece(html.ToString(), strict, ref outcome, ref violations);
                    html.Clear();
                    html.Append(shell.Prefix);
                }
            }

            diagnostics = c.Diagnostics.Count;
            html.Append(shell.Suffix);
            hash.AppendData(Encoding.UTF8.GetBytes(shell.Suffix));
            sha = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
            CheckPiece(html.ToString(), strict, ref outcome, ref violations);
        }
        catch (Exception e) when (e is PdfException or PdfHtmlLimitException or ArgumentException)
        {
            outcome = "typed:" + e.GetType().Name;
            detail = e.Message;
        }
        catch (Exception e)
        {
            outcome = "crash:" + e.GetType().Name;
            detail = e.Message + " @ " + (e.StackTrace ?? "").Split('\n').FirstOrDefault()?.Trim();
        }

        double peak = Process.GetCurrentProcess().PeakWorkingSet64 / 1048576.0;
        Console.WriteLine(string.Join('|', outcome, Clean(detail), pages, sw.Elapsed.TotalSeconds.ToString("F2", CultureInfo.InvariantCulture), maxPage.ToString("F2", CultureInfo.InvariantCulture),
            peak.ToString("F0", CultureInfo.InvariantCulture), bytes, diagnostics, Clean(violations), sha));
        return 0;
    }

    private static void CheckPiece(string html, bool strict, ref string outcome, ref string violations)
    {
        List<string> found = OutputSafety.Check(html, 5, strict ? OutputChecks.Output : OutputChecks.Output & ~OutputChecks.Characters);
        if (found.Count > 0)
        {
            outcome = "violation";
            violations = violations.Length == 0 ? string.Join(" ; ", found) : violations + " ; " + string.Join(" ; ", found);
        }
    }

    private static string Clean(string s) => s.Replace('|', '/').Replace('\n', ' ').Replace('\r', ' ');
}
