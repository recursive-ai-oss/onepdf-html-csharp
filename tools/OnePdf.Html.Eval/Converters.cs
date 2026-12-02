using System.Diagnostics;

namespace OnePdf.Html.Eval;

/// <summary>
/// A converter under test, run as an external command: <c>Exe</c> with <c>Args</c> split on spaces, then <c>{in}</c> (the PDF),
/// <c>{out}</c> (an empty output directory), <c>{outfile}</c> (<c>{out}/&lt;name&gt;.html</c>) and <c>{mode}</c> (<c>fixed</c> or <c>semantic</c>)
/// replaced in each argument. A converter with no <c>Exe</c> is a drop-in folder: its outputs were made elsewhere and sit in
/// <c>DropIn/&lt;name&gt;.html</c> with their assets beside them.
/// </summary>
internal sealed record Converter(string Name, string? Exe, string Args, string? DropIn, string? PageSelector = null)
{
    internal const string OursArgs = "{in} -o {outfile} --mode {mode}";

    /// <summary>The converter's output for one PDF.</summary>
    internal sealed record Result(bool Ok, string? Html, string OutDir, double Millis, long Bytes, string Error);

    internal Result Run(string pdf, string workDir, string mode, int timeoutSeconds)
    {
        string stem = Path.GetFileNameWithoutExtension(pdf);
        if (Exe is null)
        {
            string? html = DropIn is null ? null : FindHtml(DropIn, stem, exact: true);
            return html is null
                ? new Result(false, null, DropIn ?? "", 0, 0, $"no {stem}.html in {DropIn}")
                : new Result(true, html, Path.GetDirectoryName(html)!, 0, FileSize(html), "");
        }

        string outDir = Path.Combine(workDir, Name, stem);
        if (Directory.Exists(outDir))
        {
            Directory.Delete(outDir, recursive: true);
        }

        Directory.CreateDirectory(outDir);
        string outFile = Path.Combine(outDir, stem + ".html");
        var psi = new ProcessStartInfo(Exe) { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false, WorkingDirectory = outDir };
        foreach (string a in Args.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            psi.ArgumentList.Add(a.Replace("{in}", Path.GetFullPath(pdf), StringComparison.Ordinal).Replace("{outfile}", outFile, StringComparison.Ordinal)
                .Replace("{out}", outDir, StringComparison.Ordinal).Replace("{mode}", mode, StringComparison.Ordinal));
        }

        var sw = Stopwatch.StartNew();
        try
        {
            using Process p = Process.Start(psi) ?? throw new InvalidOperationException("could not start " + Exe);
            Task<string> err = p.StandardError.ReadToEndAsync();
            Task<string> o = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(TimeSpan.FromSeconds(timeoutSeconds)))
            {
                p.Kill(entireProcessTree: true);
                return new Result(false, null, outDir, sw.Elapsed.TotalMilliseconds, 0, $"timed out after {timeoutSeconds} s");
            }

            p.WaitForExit();
            double ms = sw.Elapsed.TotalMilliseconds;
            string? html = FindHtml(outDir, stem, exact: false);
            string text = (err.GetAwaiter().GetResult() + o.GetAwaiter().GetResult()).Trim();
            if (p.ExitCode != 0 || html is null)
            {
                return new Result(false, html, outDir, ms, DirSize(outDir), $"exit {p.ExitCode}: {Truncate(text)}");
            }

            return new Result(true, html, outDir, ms, DirSize(outDir), "");
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            return new Result(false, null, outDir, 0, 0, "cannot run converter: " + e.Message);
        }
    }

    private static string Truncate(string s) => s.Length <= 300 ? s.Replace('\n', ' ') : string.Concat(s.AsSpan(0, 300), "...").Replace('\n', ' ');

    private static string? FindHtml(string dir, string stem, bool exact)
    {
        string direct = Path.Combine(dir, stem + ".html");
        if (File.Exists(direct))
        {
            return direct;
        }

        if (exact)
        {
            string alt = Path.Combine(dir, stem, "index.html");
            return File.Exists(alt) ? alt : null;
        }

        string[] all = Directory.GetFiles(dir, "*.html", SearchOption.AllDirectories);
        Array.Sort(all, StringComparer.Ordinal);
        return all.FirstOrDefault(f => Path.GetFileName(f) == "index.html") ?? all.FirstOrDefault();
    }

    private static long FileSize(string f) => new FileInfo(f).Length;

    internal static long DirSize(string dir) => Directory.Exists(dir) ? Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length) : 0;
}

/// <summary>The machine a run happened on, recorded in every result.</summary>
internal static class Machine
{
    internal static string Describe()
    {
        string cpu = "unknown CPU";
        try
        {
            string? line = File.ReadLines("/proc/cpuinfo").FirstOrDefault(l => l.StartsWith("model name", StringComparison.Ordinal));
            if (line is not null)
            {
                cpu = line[(line.IndexOf(':', StringComparison.Ordinal) + 1)..].Trim();
            }
        }
        catch (IOException)
        {
        }

        return $"{Environment.MachineName}; {cpu}; {Environment.ProcessorCount} logical cores; {System.Runtime.InteropServices.RuntimeInformation.OSDescription}; " +
               $".NET {Environment.Version}; load {Load()}";
    }

    internal static string Load()
    {
        try
        {
            return File.ReadAllText("/proc/loadavg").Split(' ')[0];
        }
        catch (IOException)
        {
            return "n/a";
        }
    }

    internal static string Version(string exe, string arg)
    {
        try
        {
            var psi = new ProcessStartInfo(exe, arg) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            using Process p = Process.Start(psi)!;
            string o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
            p.WaitForExit(10000);
            return o.Trim().Split('\n')[0];
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return "unavailable";
        }
    }
}
