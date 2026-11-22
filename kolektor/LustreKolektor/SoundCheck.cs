using LustreRadio.Audio;
using LustreRadio.Library;

namespace LustreKolektor;

/// <summary>
/// Provera zvuka. Prvo isti skener koji koristi radio (dekodiranje, trajanje, glasnoca, tempo):
/// ako ga skener radija ne prihvati, pesma ne ulazi. Zatim dodatna provera kolektora:
/// tisina usred pesme, gornja granica frekvencija (lose kodiranje), ostrina zvuka i klipovanje.
/// </summary>
public static class SoundCheck
{
    private const int FftSize = 4096;
    private const double WindowSeconds = 0.1;
    private const double SilenceDb = -50;
    private const double MinSilenceSeconds = 2;

    public static (ScannedFile Scan, SoundFacts? Facts) Check(string path)
    {
        var scan = TrackScanner.Scan(path);
        if (!scan.DecodeOk)
        {
            return (scan, null);
        }

        var extra = Extra(path, scan);
        var facts = new SoundFacts(
            scan.Tempo?.Bpm,
            scan.Tempo?.Stable ?? false,
            scan.Lufs,
            extra.Centroid,
            extra.Cutoff,
            extra.Clip,
            extra.Silences);
        return (scan, facts);
    }

    private static (double? Centroid, double? Cutoff, double Clip, int Silences) Extra(string path, ScannedFile scan)
    {
        try
        {
            using var source = Decoders.Open(path, new AudioFormat(scan.SampleRate, 2), scan.DecoderId);
            var rate = scan.SampleRate;
            var total = scan.ExactFrames;
            var midStart = Math.Max(0, total / 2 - (long)(15 * rate));
            var midEnd = Math.Min(total, midStart + (long)(30 * rate));
            var window = Math.Max(1, (int)(rate * WindowSeconds));

            var spectrum = new double[FftSize / 2];
            var re = new double[FftSize];
            var im = new double[FftSize];
            var fill = 0;
            var blocks = 0;
            long clipped = 0, midSamples = 0;

            double windowEnergy = 0;
            var windowCount = 0;
            var silentRun = 0;
            var silences = 0;
            var silentWindowsNeeded = (int)(MinSilenceSeconds / WindowSeconds);

            var buffer = new float[8192];
            long frame = 0;
            int read;
            while ((read = source.Read(buffer)) > 0)
            {
                for (var i = 0; i < read; i++, frame++)
                {
                    var l = buffer[2 * i];
                    var r = buffer[(2 * i) + 1];
                    var mono = (l + r) * 0.5;

                    windowEnergy += mono * mono;
                    if (++windowCount == window)
                    {
                        var db = 10 * Math.Log10((windowEnergy / window) + 1e-12);
                        var seconds = frame / (double)rate;
                        var inner = seconds > 10 && seconds < (total / (double)rate) - 15;
                        if (inner && db < SilenceDb)
                        {
                            if (++silentRun == silentWindowsNeeded)
                            {
                                silences++;
                            }
                        }
                        else
                        {
                            silentRun = 0;
                        }

                        windowEnergy = 0;
                        windowCount = 0;
                    }

                    if (frame >= midStart && frame < midEnd)
                    {
                        midSamples += 2;
                        if (Math.Abs(l) > 0.999f)
                        {
                            clipped++;
                        }

                        if (Math.Abs(r) > 0.999f)
                        {
                            clipped++;
                        }

                        re[fill] = mono * Hann(fill);
                        im[fill] = 0;
                        if (++fill == FftSize)
                        {
                            Fft(re, im);
                            for (var k = 0; k < spectrum.Length; k++)
                            {
                                spectrum[k] += Math.Sqrt((re[k] * re[k]) + (im[k] * im[k]));
                            }

                            blocks++;
                            fill = 0;
                        }
                    }
                }
            }

            if (blocks == 0)
            {
                return (null, null, 0, silences);
            }

            double max = 0, sum = 0, weighted = 0;
            for (var k = 1; k < spectrum.Length; k++)
            {
                max = Math.Max(max, spectrum[k]);
                sum += spectrum[k];
                weighted += spectrum[k] * k;
            }

            var binHz = rate / (double)FftSize;
            var threshold = max * 1e-3; // -60 dB od najjaceg dela spektra
            var top = 0;
            for (var k = spectrum.Length - 1; k > 0; k--)
            {
                if (spectrum[k] > threshold)
                {
                    top = k;
                    break;
                }
            }

            var centroid = sum > 0 ? weighted / sum * binHz : (double?)null;
            var clip = midSamples > 0 ? clipped / (double)midSamples : 0;
            return (centroid, top * binHz, clip, silences);
        }
        catch (Exception)
        {
            // dodatna provera nije obavezna; skener radija je vec prihvatio fajl
            return (null, null, 0, 0);
        }
    }

    private static double Hann(int n) => 0.5 * (1 - Math.Cos(2 * Math.PI * n / (FftSize - 1)));

    /// <summary>Brza Furijeova transformacija (radix 2, na mestu).</summary>
    internal static void Fft(double[] re, double[] im)
    {
        var n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            var bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1)
            {
                j ^= bit;
            }

            j ^= bit;
            if (i < j)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }

        for (var len = 2; len <= n; len <<= 1)
        {
            var angle = -2 * Math.PI / len;
            var wr = Math.Cos(angle);
            var wi = Math.Sin(angle);
            for (var i = 0; i < n; i += len)
            {
                double cr = 1, ci = 0;
                for (var k = 0; k < len / 2; k++)
                {
                    var a = i + k;
                    var b = a + (len / 2);
                    var tr = (re[b] * cr) - (im[b] * ci);
                    var ti = (re[b] * ci) + (im[b] * cr);
                    re[b] = re[a] - tr;
                    im[b] = im[a] - ti;
                    re[a] += tr;
                    im[a] += ti;
                    var ncr = (cr * wr) - (ci * wi);
                    ci = (cr * wi) + (ci * wr);
                    cr = ncr;
                }
            }
        }
    }
}
