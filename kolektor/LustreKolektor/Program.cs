using System.Globalization;

namespace LustreKolektor;

/// <summary>
/// LustreKolektor.exe [--folder C:\LustreKolektor] [--cilj 100] [--minuta 0] [--min-disk-gb 5] [--samo-ulaz] [--bez-ccmixter]
/// Bez argumenata: folder C:\LustreKolektor, cilj 100 pesama.
/// </summary>
public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;

        // nizi prioritet: kolektor nikad ne uzima procesor radiju (radio radi sa normalnim/visim prioritetom)
        try
        {
            System.Diagnostics.Process.GetCurrentProcess().PriorityClass = System.Diagnostics.ProcessPriorityClass.BelowNormal;
        }
        catch (System.ComponentModel.Win32Exception)
        {
        }

        var folder = Arg(args, "--folder") ?? @"C:\LustreKolektor";
        var target = int.TryParse(Arg(args, "--cilj"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var t) ? t : 100;
        var minutes = int.TryParse(Arg(args, "--minuta"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var m) ? m : 0;
        var minDisk = double.TryParse(Arg(args, "--min-disk-gb"), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 5;

        var sources = new List<ICatalogSource>();
        if (!args.Contains("--samo-ulaz"))
        {
            sources.Add(new InternetArchiveSource());
            if (!args.Contains("--bez-ccmixter"))
            {
                sources.Add(new CcMixterSource());
            }
        }

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            Console.WriteLine("Zaustavljam posle trenutne pesme...");
            cts.Cancel();
        };

        var collector = new Collector(new CollectorOptions { BaseFolder = folder, Target = target, MaxMinutes = minutes, MinFreeDiskGb = minDisk }, sources);
        try
        {
            var summary = await collector.RunAsync(cts.Token).ConfigureAwait(false);
            Console.WriteLine();
            Console.WriteLine($"Gotovo. Dodato {summary.Added} pesama. Muzika: {collector.Library}");
            Console.WriteLine($"Izvestaj: {Path.Combine(folder, "izvestaj.txt")}");
            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine("Greska: " + ex.Message);
            return 2;
        }
    }

    private static string? Arg(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
