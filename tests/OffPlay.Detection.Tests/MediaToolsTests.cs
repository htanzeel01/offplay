namespace OffPlay.Detection.Tests;

public class MediaToolsTests
{
    [Fact]
    public void Parses_raw_fpcalc_output_with_the_fixed_frame_step()
    {
        const string output = "DURATION=363\nFINGERPRINT=1,2,4294967295, 7\n";

        Fingerprint? fingerprint = MediaTools.ParseFingerprint(output);

        Assert.NotNull(fingerprint);
        Assert.Equal(new uint[] { 1, 2, 4294967295, 7 }, fingerprint!.Frames);

        // D-03: the step is chromaprint's own, never "duration divided by frame count".
        Assert.Equal(4096.0 / 3 / 11025, fingerprint.FrameSeconds, 9);
        Assert.InRange(fingerprint.FrameSeconds, 0.1238, 0.1239);
    }

    [Fact]
    public void A_six_minute_window_gives_frames_that_span_six_minutes()
    {
        // What fpcalc returns for 363 s when it is told the length: 2914 frames.
        string output = "DURATION=363\nFINGERPRINT=" + string.Join(",", Enumerable.Range(1, 2914));

        Fingerprint fingerprint = MediaTools.ParseFingerprint(output)!;

        Assert.InRange(fingerprint.TotalSeconds + Fingerprint.FrameSpanSeconds, 362, 364);
    }

    [Theory]
    [InlineData("")]
    [InlineData("DURATION=10\n")]
    [InlineData("DURATION=10\nFINGERPRINT=\n")]
    [InlineData("FINGERPRINT=1,x,3\n")]
    [InlineData("ERROR: could not open file\n")]
    public void Output_without_frames_is_no_fingerprint(string output)
    {
        Assert.Null(MediaTools.ParseFingerprint(output));
    }

    [Fact]
    public void Analysis_windows_follow_the_plan()
    {
        Assert.Equal(581.4, DetectionService.IntroWindowOf(1453.5).Length, 6);     // two fifths of the runtime
        Assert.Equal((0.0, 600.0), DetectionService.IntroWindowOf(3600));       // capped at ten minutes
        Assert.Equal((1183.5, 270.0), DetectionService.CreditsWindowOf(1453.5)); // the last four and a half minutes
        Assert.Equal((0.0, 200.0), DetectionService.CreditsWindowOf(200));       // a short file: all of it
    }
}
