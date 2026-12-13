using OffPlay.Core.Markers;

namespace OffPlay.Detection.Tests;

public class TailCreditsAnalyzerTests
{
    private const double WindowLength = 270;

    [Fact]
    public void Parses_blackdetect_pairs()
    {
        string log =
            "[blackdetect @ 0x1] black_start:30.00 black_end:60.00 black_duration:30.00\n" +
            "[blackdetect @ 0x2] black_start:210.00 black_end:270.00 black_duration:60.00\n";

        var runs = TailCreditsAnalyzer.ParseBlackRuns(log);

        Assert.Equal(2, runs.Count);
        Assert.Equal((30.0, 60.0), (runs[0].StartSeconds, runs[0].EndSeconds));
        Assert.Equal((210.0, 270.0), (runs[1].StartSeconds, runs[1].EndSeconds));
    }

    [Fact]
    public void Parses_silencedetect_including_a_run_open_at_eof()
    {
        string log =
            "[silencedetect @ 0x1] silence_start: 30.05\n" +
            "[silencedetect @ 0x1] silence_end: 60.10 | silence_duration: 30.05\n" +
            "[silencedetect @ 0x1] silence_start: 260.20\n";

        var runs = TailCreditsAnalyzer.ParseSilenceRuns(log, WindowLength);

        Assert.Equal(2, runs.Count);
        Assert.Equal((30.05, 60.1), (runs[0].StartSeconds, runs[0].EndSeconds));
        Assert.Equal((260.2, WindowLength), (runs[1].StartSeconds, runs[1].EndSeconds)); // open at EOF → runs to the window's end
    }

    [Fact]
    public void A_silence_start_that_was_never_closed_is_dropped_not_stretched_to_the_end()
    {
        // D-08: reports from several audio tracks used to be read as one, and a start with no end
        // before the next start was taken to run to the end of the file, 52 to 141 s before the
        // real credits on 15 of 35 episodes.
        string log =
            "[silencedetect @ 0x1] silence_start: 129.40\n" +
            "[silencedetect @ 0x2] silence_start: 268.90\n" +
            "[silencedetect @ 0x2] silence_end: 270.00 | silence_duration: 1.10\n";

        var runs = TailCreditsAnalyzer.ParseSilenceRuns(log, WindowLength);

        Assert.Single(runs);
        Assert.Equal((268.9, 270.0), (runs[0].StartSeconds, runs[0].EndSeconds));
        Assert.Null(TailCreditsAnalyzer.SelectCreditsCandidate(
            Array.Empty<AnalysisRun>(), runs, WindowLength, SectionHeuristics.Credits));
    }

    [Fact]
    public void Selects_the_onset_of_the_trailing_ending_section()
    {
        var midBlack = new AnalysisRun(30, 60);
        var tailBlack = new AnalysisRun(210, 270); // picture fades out first…
        var midSilence = new AnalysisRun(31, 59);
        var tailSilence = new AnalysisRun(262, 270); // …audio goes silent 52s later

        var candidate = TailCreditsAnalyzer.SelectCreditsCandidate(
            new[] { midBlack, tailBlack }, new[] { midSilence, tailSilence },
            WindowLength, SectionHeuristics.Credits);

        Assert.NotNull(candidate);
        Assert.Equal((210.0, 270.0), candidate!.Value); // the ending sequence = earliest trailing onset → EOF
    }

    [Fact]
    public void Trailing_black_without_silence_also_qualifies()
    {
        var candidate = TailCreditsAnalyzer.SelectCreditsCandidate(
            new[] { new AnalysisRun(210, 270) }, Array.Empty<AnalysisRun>(),
            WindowLength, SectionHeuristics.Credits);

        Assert.NotNull(candidate);
        Assert.Equal((210.0, 270.0), candidate!.Value);
    }

    [Fact]
    public void Mid_file_blackouts_never_qualify()
    {
        var candidate = TailCreditsAnalyzer.SelectCreditsCandidate(
            new[] { new AnalysisRun(30, 60) }, Array.Empty<AnalysisRun>(),
            WindowLength, SectionHeuristics.Credits);

        Assert.Null(candidate); // credits live at the end of the file, not the middle
    }

    [Fact]
    public void Too_short_and_overlong_trailing_sections_are_rejected()
    {
        var blip = new AnalysisRun(265, 270); // 5s — below the 20s credits minimum
        var wholeFile = new AnalysisRun(0, 270); // longer than the 240s credits maximum

        Assert.Null(TailCreditsAnalyzer.SelectCreditsCandidate(
            new[] { blip }, Array.Empty<AnalysisRun>(), WindowLength, SectionHeuristics.Credits));
        Assert.Null(TailCreditsAnalyzer.SelectCreditsCandidate(
            new[] { wholeFile }, Array.Empty<AnalysisRun>(), WindowLength, SectionHeuristics.Credits));
    }

    [Fact]
    public void Empty_reports_yield_nothing()
    {
        Assert.Null(TailCreditsAnalyzer.SelectCreditsCandidate(
            Array.Empty<AnalysisRun>(), Array.Empty<AnalysisRun>(), WindowLength, SectionHeuristics.Credits));
        Assert.Empty(TailCreditsAnalyzer.ParseBlackRuns(string.Empty));
        Assert.Empty(TailCreditsAnalyzer.ParseSilenceRuns(string.Empty, WindowLength));
    }
}