using System.Numerics;
using OffPlay.Core.Markers;
using OffPlay.Engine;
using OffPlay.Store;

namespace OffPlay.Detection.Tests;

/// <summary>
/// The phone's way of detecting (libmpv decodes, managed chromaprint) against the Windows way
/// (ffmpeg and fpcalc), here on Windows where both can run. Needs lib\mpv and the tools.
/// <c>OFFPLAY_DETECTION_FOLDER</c> can name a real series folder: both ways then analyse its
/// first five episodes, and the intros and credits they find must agree.
/// </summary>
public class EngineAnalysisToolsTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static bool EngineHere => File.Exists(Path.Combine(AppContext.BaseDirectory, "libmpv-2.dll"));

    [Fact]
    public async Task Engine_fingerprint_is_the_same_audio_as_ffmpeg_and_fpcalc()
    {
        if (!NativeTools.AllPresent || !EngineHere)
        {
            output.WriteLine("tools or engine not found: not compared");
            return;
        }

        string folder = Directory.CreateTempSubdirectory("offplay-engine-tools-").FullName;
        try
        {
            string media = Path.Combine(folder, "tune.mka");
            await Run(NativeTools.Ffmpeg!, "-hide_banner", "-loglevel", "error", "-y",
                "-f", "lavfi", "-i",
                "aevalsrc=0.4*sin(2*PI*(220*pow(2\\,floor(mod(t*2\\,12))/12))*t)|0.3*sin(2*PI*(330+55*floor(mod(t/3\\,4)))*t):s=48000:d=120",
                "-c:a", "aac", "-b:a", "160k", media);

            var engine = new MpvAnalysisTools();
            double? duration = await engine.TryProbeDurationSecondsAsync(media, default);
            double? expected = await ProcessAnalysisTools.Instance.TryProbeDurationSecondsAsync(media, default);
            output.WriteLine($"duration: engine {duration}, ffprobe {expected}");
            Assert.NotNull(duration);
            Assert.InRange(duration!.Value, expected!.Value - 0.1, expected.Value + 0.1);

            foreach (double start in new[] { 0.0, 37.5 })
            {
                var a = await engine.FingerprintAsync(media, start, 60, 0, folder, default);
                var b = await ProcessAnalysisTools.Instance.FingerprintAsync(media, start, 60, 0, folder, default);
                double agreement = Agreement(a.Frames, b.Frames, out int shift);
                output.WriteLine($"from {start} s: engine {a.Frames.Length} frames, fpcalc {b.Frames.Length}; bits agreeing {agreement:P2} (best at a shift of {shift} frames)");
                Assert.InRange(Math.Abs(a.Frames.Length - b.Frames.Length), 0, 3);
                Assert.Equal(0, shift);
                Assert.True(agreement >= 0.9, $"{agreement:P2}");
            }

            await Assert.ThrowsAsync<MediaToolException>(() => engine.FingerprintAsync(media, 0, 60, 1, folder, default));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task Engine_detection_finds_the_same_sections_on_a_real_series_when_one_is_named()
    {
        string? series = Environment.GetEnvironmentVariable("OFFPLAY_DETECTION_FOLDER");
        if (!NativeTools.AllPresent || !EngineHere || string.IsNullOrWhiteSpace(series) || !Directory.Exists(series))
            return;

        var paths = Directory.GetFiles(series).Where(p => p.EndsWith(".mkv", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.OrdinalIgnoreCase).Take(5).ToList();
        string folder = Directory.CreateTempSubdirectory("offplay-engine-detect-").FullName;
        try
        {
            var windows = await Detect(Path.Combine(folder, "windows.db"), null, paths);
            var phone = await Detect(Path.Combine(folder, "phone.db"), new MpvAnalysisTools(), paths);

            foreach (string path in paths)
            {
                string name = Path.GetFileName(path);
                var w = windows[path];
                var p = phone[path];
                output.WriteLine($"{name}\n  windows: {Describe(w)}\n  phone:   {Describe(p)}");

                foreach (MarkerKind kind in new[] { MarkerKind.Intro, MarkerKind.Credits })
                {
                    var a = w.FirstOrDefault(m => m.Kind == kind);
                    var b = p.FirstOrDefault(m => m.Kind == kind);
                    Assert.True((a is null) == (b is null), $"{name} {kind}: windows {Describe(w)} / phone {Describe(p)}");
                    if (a is not null && b is not null)
                    {
                        Assert.InRange(b.StartSeconds, a.StartSeconds - 1.5, a.StartSeconds + 1.5);
                        Assert.InRange(b.EndSeconds, a.EndSeconds - 1.5, a.EndSeconds + 1.5);
                        Assert.Equal(a.IsTrustedForAutoSkip, b.IsTrustedForAutoSkip);
                    }
                }
            }
        }
        finally
        {
            SqliteCleanup();
            Directory.Delete(folder, recursive: true);
        }
    }

    private async Task<Dictionary<string, List<Marker>>> Detect(string databasePath, IAnalysisTools? tools, List<string> paths)
    {
        using var database = new MediaDatabase(databasePath);
        var detection = new DetectionService(database, tools);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var result = await detection.AnalyzeFolderAsync(paths);
        output.WriteLine($"{(tools is null ? "windows" : "phone")} way: analysed {result.Analyzed}, failed {result.Failed} in {watch.Elapsed.TotalSeconds:F0} s");

        var markers = new MarkerRepository(database);
        return paths.ToDictionary(p => p, p => markers.GetFor(result.Hashes[p])
            .Where(m => m.Source == MarkerSource.AudioFingerprint).OrderBy(m => m.StartSeconds).ToList());
    }

    private static void SqliteCleanup() => Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

    private static string Describe(List<Marker> markers)
        => markers.Count == 0 ? "nothing"
            : string.Join(", ", markers.Select(m => $"{m.Kind} {m.StartSeconds:F1}-{m.EndSeconds:F1} ({m.Confidence:F2})"));

    /// <summary>The share of bits that agree at the best alignment within ±8 frames.</summary>
    private static double Agreement(uint[] a, uint[] b, out int bestShift)
    {
        double best = 0;
        bestShift = 0;
        for (int shift = -8; shift <= 8; shift++)
        {
            int same = 0, total = 0;
            for (int i = 0; i < a.Length; i++)
            {
                int j = i + shift;
                if (j < 0 || j >= b.Length)
                    continue;
                same += 32 - BitOperations.PopCount(a[i] ^ b[j]);
                total += 32;
            }
            double share = total == 0 ? 0 : (double)same / total;
            if (share > best)
            {
                best = share;
                bestShift = shift;
            }
        }
        return best;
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
