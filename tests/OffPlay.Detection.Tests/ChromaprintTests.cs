using System.Numerics;

namespace OffPlay.Detection.Tests;

/// <summary>
/// The managed <see cref="Chromaprint"/> (used on the phone) against the real fpcalc (used on
/// Windows), on the same WAV. Runs where lib\ffmpeg and lib\chromaprint are present.
/// <c>OFFPLAY_CHROMAPRINT_MEDIA</c> can name a real video to compare on as well (its first
/// five minutes).
/// </summary>
public class ChromaprintTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    public async Task Matches_fpcalc_on_music_like_audio()
    {
        if (!NativeTools.AllPresent)
        {
            output.WriteLine("tools not found: not compared");
            return;
        }

        string folder = Directory.CreateTempSubdirectory("offplay-chromaprint-").FullName;
        try
        {
            string wav = Path.Combine(folder, "tune.wav");
            // A melody stepping through notes over two chords, with some noise: chroma that moves.
            await Run(NativeTools.Ffmpeg!, "-hide_banner", "-loglevel", "error", "-y",
                "-f", "lavfi", "-i",
                "aevalsrc=0.4*sin(2*PI*(220*pow(2\\,floor(mod(t*2\\,12))/12))*t)+0.3*sin(2*PI*(330+55*floor(mod(t/3\\,4)))*t):s=44100:d=90",
                "-f", "lavfi", "-i", "anoisesrc=d=90:c=pink:a=0.05:s=44100",
                "-filter_complex", "amix=inputs=2:normalize=0",
                "-ac", "1", "-ar", "11025", wav);

            AssertSame(await Fpcalc(wav, 90), Chromaprint.Compute(Chromaprint.ReadWavSamples(wav, out _, out _)));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task Matches_fpcalc_on_a_real_episode_when_one_is_named()
    {
        string? media = Environment.GetEnvironmentVariable("OFFPLAY_CHROMAPRINT_MEDIA");
        if (!NativeTools.AllPresent || string.IsNullOrWhiteSpace(media) || !File.Exists(media))
            return;

        string folder = Directory.CreateTempSubdirectory("offplay-chromaprint-").FullName;
        try
        {
            string wav = Path.Combine(folder, "episode.wav");
            await MediaTools.ExtractAudioSegmentAsync(NativeTools.Ffmpeg!, media, 0, 300, wav);
            AssertSame(await Fpcalc(wav, 300), Chromaprint.Compute(Chromaprint.ReadWavSamples(wav, out _, out _)));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Too_little_audio_gives_no_frames()
    {
        Assert.Empty(Chromaprint.Compute(new short[11025]));
    }

    private void AssertSame(uint[] expected, uint[] actual)
    {
        int frames = Math.Min(expected.Length, actual.Length);
        int differingBits = 0;
        var perClassifier = new int[16];
        for (int i = 0; i < frames; i++)
        {
            uint diff = expected[i] ^ actual[i];
            differingBits += BitOperations.PopCount(diff);
            for (int c = 0; c < 16; c++)
            {
                if (((diff >> (30 - (2 * c))) & 3) != 0)
                    perClassifier[c]++;
            }
        }

        double agreement = 1 - (differingBits / (32.0 * Math.Max(1, frames)));
        string report = $"fpcalc {expected.Length} frames, managed {actual.Length}; bits agreeing {agreement:P3}; " +
                        "frames differing per classifier: " + string.Join(" ", perClassifier);

        output.WriteLine(report);
        Assert.True(Math.Abs(expected.Length - actual.Length) <= 1, report);
        Assert.True(agreement >= 0.995, report);
    }

    private static async Task<uint[]> Fpcalc(string wav, double seconds)
    {
        var fingerprint = await MediaTools.FingerprintAsync(NativeTools.Fpcalc!, wav, seconds);
        return fingerprint.Frames;
    }

    private static async Task Run(string tool, params string[] arguments)
    {
        var start = new System.Diagnostics.ProcessStartInfo(tool) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        using var process = System.Diagnostics.Process.Start(start)!;
        string error = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, error);
    }
}
