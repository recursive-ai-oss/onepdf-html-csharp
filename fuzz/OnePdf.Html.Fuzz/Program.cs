using System.Diagnostics;
using OnePdf.Html;
using OnePdf.Html.Fuzz;
using SharpFuzz;

// One fuzz executable, one target per input surface. libFuzzer's .NET host starts the program without arguments, so the target comes from
// ONEPDF_FUZZ_TARGET. Without a libFuzzer host there are local modes:
//   replay <target> <file>...                 runs saved inputs once each (reproduces a finding)
//   mutate <target> <seconds> <seed>...       random byte-level mutation of the seeds in process, no coverage feedback (a smoke run)
//   seeds <target> <out dir>                  writes starting inputs
internal static class Program
{
    private delegate void Target(ReadOnlySpan<byte> data);

    private static readonly Dictionary<string, Target> Targets = new(StringComparer.Ordinal)
    {
        ["semantic"] = static d => ConvertTarget.Run(d, PdfHtmlMode.Semantic),
        ["fixed"] = static d => ConvertTarget.Run(d, PdfHtmlMode.FixedLayout),
        ["ocr"] = OcrTarget.Run,
        ["template"] = TemplateTarget.Run,
        ["html"] = HtmlTarget.Run,
        ["cli"] = CliTarget.Run,
    };

    private static int Main(string[] args)
    {
        if (args.Length > 2 && args[0] == "replay")
        {
            return Replay(args);
        }

        if (args.Length > 3 && args[0] == "mutate")
        {
            return Mutate(args);
        }

        if (args.Length > 2 && args[0] == "seeds")
        {
            return Seeds.Run(args[1], args[2], args.Skip(3).ToArray());
        }

        string? name = Environment.GetEnvironmentVariable("ONEPDF_FUZZ_TARGET");
        if (name is null || !Targets.TryGetValue(name, out Target? target))
        {
            Console.Error.WriteLine("set ONEPDF_FUZZ_TARGET to one of: " + string.Join(", ", Targets.Keys));
            return 2;
        }

        Fuzzer.LibFuzzer.Run(data => target(data));
        return 0;
    }

    private static int Replay(string[] args)
    {
        if (!Targets.TryGetValue(args[1], out Target? target))
        {
            Console.Error.WriteLine("unknown target " + args[1]);
            return 2;
        }

        int failures = 0;
        foreach (string f in args.Skip(2))
        {
            var sw = Stopwatch.StartNew();
            try
            {
                target(File.ReadAllBytes(f));
                Console.WriteLine($"ok {f} ({sw.Elapsed.TotalSeconds:F2}s)");
            }
            catch (Exception ex)
            {
                failures++;
                Console.WriteLine($"FAIL {f}: {ex}");
            }
        }

        return failures == 0 ? 0 : 1;
    }

    private static int Mutate(string[] args)
    {
        if (!Targets.TryGetValue(args[1], out Target? target))
        {
            Console.Error.WriteLine("unknown target " + args[1]);
            return 2;
        }

        var seeds = new List<byte[]>();
        foreach (string p in args.Skip(3))
        {
            foreach (string f in Directory.Exists(p) ? Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToArray() : new[] { p })
            {
                if (new FileInfo(f).Length < 1 << 20)
                {
                    seeds.Add(File.ReadAllBytes(f));
                }
            }
        }

        if (seeds.Count == 0)
        {
            Console.Error.WriteLine("no seeds");
            return 2;
        }

        var rnd = new Random(12345);
        var clock = Stopwatch.StartNew();
        double limit = double.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture);
        long runs = 0;
        double worst = 0;
        while (clock.Elapsed.TotalSeconds < limit)
        {
            var buf = new List<byte>(seeds[rnd.Next(seeds.Count)]);
            int edits = 1 + rnd.Next(8);
            for (int e = 0; e < edits && buf.Count > 0; e++)
            {
                int at = rnd.Next(buf.Count);
                switch (rnd.Next(5))
                {
                    case 0: buf[at] = (byte)rnd.Next(256); break;
                    case 1: buf[at] ^= (byte)(1 << rnd.Next(8)); break;
                    case 2: buf.RemoveRange(at, Math.Min(1 + rnd.Next(16), buf.Count - at)); break;
                    case 3:
                        int from = rnd.Next(buf.Count);
                        buf.InsertRange(at, buf.GetRange(from, Math.Min(64, buf.Count - from)));
                        break;
                    default:
                        int len = rnd.Next(1, 12);
                        for (int k = 0; k < len; k++)
                        {
                            buf.Insert(at, (byte)('0' + rnd.Next(10)));
                        }

                        break;
                }
            }

            byte[] input = [.. buf];
            double t0 = clock.Elapsed.TotalSeconds;
            try
            {
                target(input);
            }
            catch (Exception ex)
            {
                string? work = Environment.GetEnvironmentVariable("ONEPDF_FUZZ_WORK");
                string saved;
                if (string.IsNullOrEmpty(work))
                {
                    saved = "not saved (set ONEPDF_FUZZ_WORK)";
                }
                else
                {
                    string dir = Path.Combine(work, "findings", "mutate");
                    Directory.CreateDirectory(dir);
                    saved = Path.Combine(dir, $"crash-{args[1]}-{runs}.bin");
                    File.WriteAllBytes(saved, input);
                }

                Console.WriteLine($"CRASH {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}\nsaved {saved}");
                return 1;
            }

            worst = Math.Max(worst, clock.Elapsed.TotalSeconds - t0);
            runs++;
        }

        Console.WriteLine($"target={args[1]} seeds={seeds.Count} runs={runs} slowest={worst:F3}s crashes=0");
        return 0;
    }
}
