namespace OffPlay.Detection.Tests;

public class FingerprintMatcherTests
{
    private const double FrameSeconds = Fingerprint.ChromaprintFrameSeconds;

    /// <summary>
    /// Builds a fingerprint from blocks of "audio". Each block is a seeded pseudo-random frame
    /// sequence, as real audio is: the same seed gives the same frames, different seeds differ in
    /// about 16 of 32 bits, and a sequence does not resemble a shifted copy of itself.
    /// </summary>
    private static Fingerprint Fp(params (int Seed, double Seconds)[] blocks)
    {
        var frames = new List<uint>();

        foreach (var (seed, seconds) in blocks)
        {
            var random = new Random(seed);
            int count = (int)Math.Round(seconds / FrameSeconds);
            for (int i = 0; i < count; i++)
                frames.Add((uint)random.NextInt64(0, uint.MaxValue));
        }

        return new Fingerprint(frames.ToArray(), FrameSeconds);
    }

    /// <summary>Flips one random bit in a share of the frames, the way a re-encode does.</summary>
    private static Fingerprint Noisy(Fingerprint source, int seed, double share = 0.5)
    {
        var random = new Random(seed);
        uint[] frames = source.Frames.Select(f => random.NextDouble() < share ? f ^ (1u << random.Next(32)) : f).ToArray();
        return new Fingerprint(frames, source.FrameSeconds);
    }

    private const int Theme = 1;

    [Fact]
    public void Finds_a_shared_intro_at_the_start_of_both_episodes()
    {
        var a = Fp((Theme, 90), (10, 270));
        var b = Noisy(Fp((Theme, 90), (11, 270)), seed: 5);

        var section = FingerprintMatcher.FindSharedSection(a, b, SectionHeuristics.Intro);

        Assert.NotNull(section);
        Assert.Equal(0, section!.StartSecondsA);
        Assert.Equal(0, section.StartSecondsB);
        Assert.InRange(section.EndSecondsA, 88, 91.5);
        Assert.InRange(section.EndSecondsB, 88, 91.5);
        Assert.InRange(section.Similarity, 0.95, 1.0);
        Assert.False(section.Overlong);
    }

    [Fact]
    public void Finds_an_intro_that_sits_minutes_apart_in_the_two_episodes()
    {
        // A opens cold for 20 s; B for 200 s. The old matcher only looked 10 s either way.
        var a = Fp((20, 20), (Theme, 60), (21, 280));
        var b = Fp((30, 200), (Theme, 60), (31, 100));

        var section = FingerprintMatcher.FindSharedSection(a, b, SectionHeuristics.Intro);

        Assert.NotNull(section);
        Assert.InRange(section!.StartSecondsA, 19, 22);
        Assert.InRange(section.EndSecondsA, 78, 81.5);
        Assert.InRange(section.StartSecondsB, 199, 202);
        Assert.InRange(section.EndSecondsB, 258, 261.5);
    }

    [Fact]
    public void A_window_longer_than_two_minutes_keeps_real_times()
    {
        // D-03: times past 120 s used to be stretched about threefold.
        var a = Fp((40, 250), (Theme, 60), (41, 53));
        var b = Fp((50, 250), (Theme, 60), (51, 53));

        var section = FingerprintMatcher.FindSharedSection(a, b, SectionHeuristics.Intro);

        Assert.NotNull(section);
        Assert.InRange(section!.StartSecondsA, 249, 252);
        Assert.InRange(section.EndSecondsA, 308, 311.5);
    }

    [Fact]
    public void A_section_that_runs_to_the_end_of_the_window_ends_at_the_window_end()
    {
        var a = Fp((60, 170), (Theme, 100));
        var b = Fp((61, 170), (Theme, 100));

        var section = FingerprintMatcher.FindSharedSection(a, b, SectionHeuristics.Credits);

        Assert.NotNull(section);
        Assert.InRange(section!.StartSecondsA, 169, 172);
        Assert.InRange(section.EndSecondsA, 270, 273); // the frames plus the audio the last frame spans
    }

    [Fact]
    public void A_brief_difference_inside_the_theme_does_not_split_it()
    {
        // 1.2 s of episode-specific sound over the theme, 40 s in.
        var a = Fp((Theme, 90), (70, 200));
        uint[] frames = Fp((Theme, 90), (71, 200)).Frames;
        var random = new Random(9);
        for (int i = 323; i < 333; i++)
            frames[i] = (uint)random.NextInt64(0, uint.MaxValue);

        var section = FingerprintMatcher.FindSharedSection(a, new Fingerprint(frames, FrameSeconds), SectionHeuristics.Intro);

        Assert.NotNull(section);
        Assert.Equal(0, section!.StartSecondsA);
        Assert.InRange(section.EndSecondsA, 88, 91.5);
    }

    [Fact]
    public void Too_short_shared_audio_is_ignored()
    {
        var a = Fp((80, 20), (Theme, 5), (81, 90));
        var b = Fp((82, 60), (Theme, 5), (83, 55));

        Assert.Null(FingerprintMatcher.FindSharedSection(a, b, SectionHeuristics.Intro));
    }

    [Fact]
    public void Unrelated_audio_shares_nothing()
    {
        Assert.Null(FingerprintMatcher.FindSharedSection(Fp((90, 300)), Fp((91, 300)), SectionHeuristics.Intro));
    }

    [Fact]
    public void Self_similar_audio_does_not_fake_a_section()
    {
        // Steady synthetic noise: every frame is within a few bits of a handful of patterns, so
        // about a third of frame pairs "match" at any offset. Scattered matches must not chain.
        static Fingerprint Steady(int seed)
        {
            var random = new Random(seed);
            uint[] patterns = [0x0F0F0F0F, 0x0F0F00FF, 0x00FF0F0F];
            return new Fingerprint(
                Enumerable.Range(0, 2400).Select(_ => patterns[random.Next(3)] ^ (1u << random.Next(32))).ToArray(),
                FrameSeconds);
        }

        Assert.Null(FingerprintMatcher.FindSharedSection(Steady(1), Steady(2), SectionHeuristics.Intro));
    }

    [Fact]
    public void Whole_window_matches_are_duplicate_files_not_intros()
    {
        var a = Fp((Theme, 300));

        Assert.Null(FingerprintMatcher.FindSharedSection(a, Noisy(a, seed: 3), SectionHeuristics.Intro));
    }

    [Fact]
    public void A_run_longer_than_the_limit_is_kept_as_an_overlong_hint()
    {
        // D-14: it used to be thrown away. 200 s is longer than any intro, shorter than the window.
        var a = Fp((Theme, 200), (100, 160));
        var b = Fp((Theme, 200), (101, 160));

        var section = FingerprintMatcher.FindSharedSection(a, b, SectionHeuristics.Intro);

        Assert.NotNull(section);
        Assert.True(section!.Overlong);
        Assert.InRange(section.EndSecondsA, 198, 201.5);
    }

    [Fact]
    public void Shared_silence_never_forms_a_run()
    {
        // Pure digital silence fingerprints to one constant everywhere (fpcalc -raw),
        // so files with aligned silent stretches would otherwise "share" content.
        const uint silence = FingerprintMatcher.SilenceFingerprintFrame;
        Assert.NotEqual(0u, silence);

        uint[] Silent(int seed) => Enumerable.Repeat(silence, 400).Concat(Fp((seed, 200)).Frames).ToArray();

        Assert.Null(FingerprintMatcher.FindSharedSection(
            new Fingerprint(Silent(110), FrameSeconds), new Fingerprint(Silent(111), FrameSeconds), SectionHeuristics.Intro));
    }

    [Fact]
    public void Short_fingerprints_never_match()
    {
        var a = Fp((Theme, 3));

        Assert.Null(FingerprintMatcher.FindSharedSection(a, a, SectionHeuristics.Credits));
    }
}
