using OffPlay.Core.Library;
using OffPlay.Core.Playlists;

namespace OffPlay.Core.Tests;

/// <summary>The viewer's corrections to how folders were read: merging series and splitting one into its seasons.</summary>
public sealed class LibraryArrangementTests
{
    private static ScannedSeason Season(string path, string name, params string[] files)
        => new(path, name, false, files.Select(file => new VideoFile(path + "\\" + file, file)).ToList());

    private static ScannedSeries OneFolder(string path, string name, params string[] files)
        => new(path, name, [Season(path, "", files)]);

    private static readonly ScannedSeries Season4 = OneFolder(@"H:\dbz\Season 4", "Dragonball Z · Season 4", "108.mkv", "109.mkv");
    private static readonly ScannedSeries Season5 = OneFolder(@"H:\dbz\Season 5", "Dragonball Z · Season 5", "140.mkv");
    private static readonly ScannedSeries Android = OneFolder(@"H:\dbz\Android Saga", "Android Saga", "126.mp4");
    private static readonly ScannedSeries DrStone = OneFolder(@"H:\dbz\Dr. Stone", "Dr. Stone", "S01E19.mkv");

    private static readonly ScannedSeries WithSeasons = new(@"D:\Shows\Show", "Show",
    [
        Season(@"D:\Shows\Show", "", "Show - 00 Pilot.mkv"),
        Season(@"D:\Shows\Show\Season 1", "Season 1", "S01E01.mkv", "S01E02.mkv"),
        Season(@"D:\Shows\Show\Season 2", "Season 2", "S02E01.mkv"),
    ]);

    [Fact]
    public void Nothing_to_apply_leaves_the_scan_as_it_is()
    {
        IReadOnlyList<ScannedSeries> found = [Season4, Season5];
        Assert.Same(found, LibraryArrangement.Apply(found, SeriesArrangement.None));
    }

    [Fact]
    public void A_merged_series_becomes_a_season_of_the_other_one_in_the_order_merged()
    {
        var arrangement = new SeriesArrangement([], [new(Android.Path, Season4.Path), new(Season5.Path, Season4.Path)]);

        var result = LibraryArrangement.Apply([Android, DrStone, Season4, Season5], arrangement);

        Assert.Equal([DrStone.Path, Season4.Path], result.Select(s => s.Path));
        var merged = result[1];
        Assert.Equal("Dragonball Z · Season 4", merged.Name);
        Assert.Equal(["Dragonball Z · Season 4", "Android Saga", "Dragonball Z · Season 5"], merged.Seasons.Select(s => s.Name));
        Assert.Equal(["108.mkv", "109.mkv", "126.mp4", "140.mkv"], merged.Episodes.Select(e => e.FileName));
    }

    [Fact]
    public void A_merge_whose_partner_is_not_in_this_scan_changes_nothing()
    {
        var arrangement = new SeriesArrangement([], [new(Season5.Path, @"E:\elsewhere\Season 4")]);

        var result = LibraryArrangement.Apply([Season4, Season5], arrangement);

        Assert.Equal([Season4.Path, Season5.Path], result.Select(s => s.Path));
    }

    [Fact]
    public void Merging_into_a_merged_series_goes_to_the_top_and_a_loop_is_ignored()
    {
        var arrangement = new SeriesArrangement([],
        [
            new(Season5.Path, Season4.Path),
            new(Android.Path, Season5.Path),  // Season 5 is part of Season 4 now: Android joins Season 4
            new(Season4.Path, Android.Path),  // would make a loop
        ]);

        var result = LibraryArrangement.Apply([Season4, Season5, Android], arrangement);

        var only = Assert.Single(result);
        Assert.Equal(Season4.Path, only.Path);
        Assert.Equal(["108.mkv", "109.mkv", "140.mkv", "126.mp4"], only.Episodes.Select(e => e.FileName));
    }

    [Fact]
    public void A_split_series_becomes_one_series_per_season_folder()
    {
        var arrangement = new SeriesArrangement([WithSeasons.Path + "\\"], []);

        var result = LibraryArrangement.Apply([WithSeasons, DrStone], arrangement);

        Assert.Equal([@"D:\Shows\Show", @"D:\Shows\Show\Season 1", @"D:\Shows\Show\Season 2", DrStone.Path], result.Select(s => s.Path));
        Assert.Equal(["Show", "Show · Season 1", "Show · Season 2", "Dr. Stone"], result.Select(s => s.Name));
        Assert.All(result.Take(3), series => Assert.Equal("", Assert.Single(series.Seasons).Name));
        Assert.Equal(2, result[1].Episodes.Count());
    }

    [Fact]
    public void A_series_of_one_season_is_not_split()
    {
        var result = LibraryArrangement.Apply([DrStone], new SeriesArrangement([DrStone.Path], []));

        Assert.Equal(DrStone, Assert.Single(result));
    }

    [Fact]
    public void A_season_split_off_one_series_can_be_merged_into_another()
    {
        var arrangement = new SeriesArrangement([WithSeasons.Path], [new(@"D:\Shows\Show\Season 2", DrStone.Path)]);

        var result = LibraryArrangement.Apply([WithSeasons, DrStone], arrangement);

        Assert.Equal(3, result.Count);
        var stone = result.Single(s => s.Path == DrStone.Path);
        Assert.Equal(["Dr. Stone", "Show · Season 2"], stone.Seasons.Select(s => s.Name));
    }
}
