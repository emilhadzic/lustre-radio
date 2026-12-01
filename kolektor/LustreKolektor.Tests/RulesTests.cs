using LustreKolektor;
using Xunit;

namespace LustreKolektor.Tests;

public sealed class RulesTests
{
    [Theory]
    [InlineData("http://creativecommons.org/licenses/by-nc-sa/3.0/", "CC BY-NC-SA")]
    [InlineData("https://creativecommons.org/licenses/by/4.0/", "CC BY")]
    [InlineData("http://creativecommons.org/licenses/by-nd/3.0/", "CC BY-ND")]
    [InlineData("http://creativecommons.org/publicdomain/zero/1.0/", "CC0")]
    [InlineData("http://creativecommons.org/publicdomain/mark/1.0/", "javno dobro")]
    [InlineData("", "licenca nepoznata")]
    public void License_is_labelled_never_rejected(string url, string label) => Assert.Equal(label, Rules.LicenseLabel(url));

    [Theory]
    [InlineData("Song (acapella)", true)]
    [InlineData("Intro", true)]
    [InlineData("drum loops vol 2", true)]
    [InlineData("Introspection", false)]
    [InlineData("Deep Groove", false)]
    public void Partial_tracks_are_recognised(string title, bool partial) => Assert.Equal(partial, Rules.IsPartial(title));

    [Theory]
    [InlineData("electronic; Deep House; netlabel", Genres.DeepHouse)]
    [InlineData("chill out, lounge", Genres.Lounge)]
    [InlineData("nu-jazz", Genres.Jazz)]
    [InlineData("techno", null)]
    public void Genre_from_tags(string tags, string? genre) => Assert.Equal(genre, Rules.GenreOf(tags));

    [Fact]
    public void Same_artist_is_recognised_in_collaborations()
    {
        Assert.True(Rules.ArtistTokens("Broca's Area & Zzaj").Overlaps(Rules.ArtistTokens("Dick Metcalf, aka Rotcod Zzaj")));
        Assert.True(Rules.ArtistTokens("Floating Mind").Overlaps(Rules.ArtistTokens("FloatingMind")));
        Assert.False(Rules.ArtistTokens("Zero V").Overlaps(Rules.ArtistTokens("Humdrm")));
    }

    [Fact]
    public void Good_deep_house_passes_and_bad_encoding_fails()
    {
        var good = new SoundFacts(122, true, -11, 2200, 19000, 0, 0);
        var (goodScore, _) = Rules.Fit(Genres.DeepHouse, good);
        Assert.True(goodScore >= Rules.MinScore, $"ocena {goodScore}");

        var bad = good with { CutoffHz = 11000, InnerSilences = 1, TempoStable = false };
        var (badScore, reasons) = Rules.Fit(Genres.DeepHouse, bad);
        Assert.True(badScore < Rules.MinScore, $"ocena {badScore}");
        Assert.Contains(reasons, r => r.Contains("kHz", StringComparison.Ordinal));
    }

    [Fact]
    public void Slow_tempo_counted_double_is_accepted_for_lounge()
    {
        var (score, _) = Rules.Fit(Genres.Lounge, new SoundFacts(55, true, -14, 2000, 18000, 0, 0));
        Assert.Equal(100, score); // 55 BPM = 110 BPM izmeren na pola
    }

    [Theory]
    [InlineData(Genres.DeepHouse, 122.0, Moods.Evening)]
    [InlineData(Genres.Jazz, 95.0, Moods.Morning)]
    [InlineData(Genres.Lounge, 100.0, Moods.Day)]
    [InlineData(Genres.Downtempo, 80.0, Moods.Morning)]
    public void Mood_from_genre_and_tempo(string genre, double bpm, string mood) => Assert.Equal(mood, Rules.MoodOf(genre, bpm));

    [Fact]
    public void Fft_finds_a_sine()
    {
        var re = new double[1024];
        var im = new double[1024];
        for (var i = 0; i < re.Length; i++)
        {
            re[i] = Math.Sin(2 * Math.PI * 64 * i / re.Length);
        }

        SoundCheck.Fft(re, im);
        var mags = re.Select((r, k) => Math.Sqrt((r * r) + (im[k] * im[k]))).Take(512).ToArray();
        Assert.Equal(64, Array.IndexOf(mags, mags.Max()));
    }

    [Theory]
    [InlineData("01 - Monochromatic - Immobility-", "MonoChromatic", "Immobility")]
    [InlineData("Latex Distortion - Ijjoojji", "Latex Distortion", "Ijjoojji")]
    [InlineData("Night Walk", "Kay Grove", "Night Walk")]
    [InlineData("1999", "Prince Tribute", "1999")]
    public void Title_without_track_number_and_repeated_artist(string title, string artist, string clean) =>
        Assert.Equal(clean, Rules.CleanTitle(title, artist));
}
