using OffPlay.Core.Library;
using OffPlay.Core.Playlists;

namespace OffPlay.Core.Tests;

/// <summary>The library's reading of a folder tree: what is a series, what is a season, what it is called.</summary>
public sealed class LibraryScannerTests
{
    /// <summary>A disk made of "folder → file names"; folders exist because something is in or under them.</summary>
    private sealed class FakeDisk : ILibraryFileSystem
    {
        private readonly Dictionary<string, List<string>> _files = new(StringComparer.OrdinalIgnoreCase);

        public FakeDisk Add(string folder, params string[] fileNames)
        {
            if (!_files.TryGetValue(folder, out var list))
                _files[folder] = list = [];

            list.AddRange(fileNames);
            return this;
        }

        public IReadOnlyList<string> GetDirectories(string path)
        {
            string prefix = path.TrimEnd('\\') + "\\";
            return _files.Keys
                .Where(folder => folder.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .Select(folder => prefix + folder[prefix.Length..].Split('\\')[0])
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public IReadOnlyList<VideoFile> GetVideos(string path)
            => _files.TryGetValue(path.TrimEnd('\\'), out var names)
                ? names.Select(name => new VideoFile(path.TrimEnd('\\') + "\\" + name, name)).ToList()
                : [];
    }

    private static string[] Episodes(string format, int from, int to)
        => Enumerable.Range(from, to - from + 1).Select(n => string.Format(format, n)).ToArray();

    [Fact]
    public void A_folder_of_episodes_is_one_series_named_by_its_files()
    {
        var disk = new FakeDisk().Add(@"D:\Shows\[Group] Dr. Stone S1", Episodes("[Group] Dr. Stone - S01E{0:00}.mkv", 1, 6));

        var series = Assert.Single(new LibraryScanner(disk).Scan(@"D:\Shows\[Group] Dr. Stone S1"));

        Assert.Equal("Dr. Stone", series.Name);
        var season = Assert.Single(series.Seasons);
        Assert.Equal(6, season.Episodes.Count);
        Assert.Equal("[Group] Dr. Stone - S01E01.mkv", season.Episodes[0].FileName);
    }

    [Fact]
    public void Numbered_folders_side_by_side_are_the_seasons_of_one_series()
    {
        var disk = new FakeDisk()
            .Add(@"H:\DBZ\1a. TV Series (1989-96)\01. The SAIYAN Saga (Eps. 001-035)", Episodes("Dragon Ball Z - S01 E{0:000} - Title (1080p BluRay).mkv", 1, 3))
            .Add(@"H:\DBZ\1a. TV Series (1989-96)\02. The NAMEK Saga (Eps. 036-067)", Episodes("Dragon Ball Z - S02 E{0:000} - Title (1080p BluRay).mkv", 36, 38))
            .Add(@"H:\DBZ\1a. TV Series (1989-96)\10. The CELL GAMES Saga (Eps. 166-194)", Episodes("Dragon Ball Z - S06 E{0:000} - Title (1080p BluRay).mkv", 166, 167));

        var series = Assert.Single(new LibraryScanner(disk).Scan(@"H:\DBZ"));

        Assert.Equal(@"H:\DBZ\1a. TV Series (1989-96)", series.Path);
        Assert.Equal("Dragon Ball Z", series.Name);
        Assert.Equal(
            ["01. The SAIYAN Saga (Eps. 001-035)", "02. The NAMEK Saga (Eps. 036-067)", "10. The CELL GAMES Saga (Eps. 166-194)"],
            series.Seasons.Select(season => season.Name));
        Assert.Equal(8, series.Episodes.Count());
    }

    [Fact]
    public void Season_folders_sort_naturally_and_extras_come_last()
    {
        var disk = new FakeDisk()
            .Add(@"D:\Show\Season 10", "Show S10E01.mkv")
            .Add(@"D:\Show\Season 2", "Show S02E01.mkv")
            .Add(@"D:\Show\Specials", "Show Special 01.mkv")
            .Add(@"D:\Show\Season 1", "Show S01E01.mkv", "Show S01E02.mkv");

        var series = Assert.Single(new LibraryScanner(disk).Scan(@"D:\Show"));

        Assert.Equal(["Season 1", "Season 2", "Season 10", "Specials"], series.Seasons.Select(season => season.Name));
        Assert.Equal([false, false, false, true], series.Seasons.Select(season => season.IsExtras));
        Assert.Equal("Show", series.Name);
    }

    [Fact]
    public void A_folder_of_unrelated_folders_is_many_series()
    {
        var disk = new FakeDisk()
            .Add(@"H:\dbz\01 Emperor Pilaf Saga", Episodes("{0:000} Some Title.mp4", 1, 3))
            .Add(@"H:\dbz\Android Saga", Episodes("Episode  {0}-The Androids Appear.mp4", 126, 128))
            .Add(@"H:\dbz\Season 4", Episodes("Dragonball.Z.-.{0}.-.1080p.BluRay.x264.GRP.mkv", 108, 110))
            .Add(@"H:\dbz\[Group] Dr. Stone S1", Episodes("[Group] Dr. Stone - S01E{0:00}.mkv", 19, 24));

        var found = new LibraryScanner(disk).Scan(@"H:\dbz");

        Assert.Equal(4, found.Count);
        Assert.Equal(
            ["01 Emperor Pilaf Saga", "Android Saga", "Dr. Stone", "Dragonball Z · Season 4"],
            found.Select(series => series.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Folders_that_only_look_numbered_are_not_merged()
    {
        var disk = new FakeDisk()
            .Add(@"D:\Anime\86 Eighty Six", "86 - 01.mkv", "86 - 02.mkv")
            .Add(@"D:\Anime\91 Days", "91 Days - 01.mkv", "91 Days - 02.mkv");

        Assert.Equal(2, new LibraryScanner(disk).Scan(@"D:\Anime").Count);
    }

    [Fact]
    public void Two_shows_each_with_a_season_number_in_the_folder_name_stay_two_series()
    {
        var disk = new FakeDisk()
            .Add(@"D:\Anime\Vinland Saga S2", "Vinland Saga S02E01.mkv")
            .Add(@"D:\Anime\Mob Psycho S3", "Mob Psycho S03E01.mkv");

        Assert.Equal(2, new LibraryScanner(disk).Scan(@"D:\Anime").Count);
    }

    [Fact]
    public void One_show_split_into_titled_season_folders_is_one_series()
    {
        var disk = new FakeDisk()
            .Add(@"D:\Anime\Dr. Stone\[Group] Dr. Stone S1", "[Group] Dr. Stone - S01E01.mkv")
            .Add(@"D:\Anime\Dr. Stone\[Group] Dr. Stone S2", "[Group] Dr. Stone - S02E01.mkv");

        var series = Assert.Single(new LibraryScanner(disk).Scan(@"D:\Anime"));
        Assert.Equal(@"D:\Anime\Dr. Stone", series.Path);
        Assert.Equal(2, series.Seasons.Count);
    }

    [Fact]
    public void Episodes_beside_the_season_folders_come_first()
    {
        var disk = new FakeDisk()
            .Add(@"D:\Show", "Show - 01.mkv", "Show - 02.mkv")
            .Add(@"D:\Show\Extras", "Interview.mkv");

        var series = Assert.Single(new LibraryScanner(disk).Scan(@"D:\Show"));

        Assert.Equal(["", "Extras"], series.Seasons.Select(season => season.Name));
        Assert.Equal(@"D:\Show", series.Seasons[0].Path);
    }

    [Fact]
    public void Episodes_are_in_the_order_the_player_plays_them()
    {
        var disk = new FakeDisk().Add(@"D:\Show", "Show - 10.mkv", "Show - 2.mkv", "Show - 1.mkv");

        var series = Assert.Single(new LibraryScanner(disk).Scan(@"D:\Show"));

        Assert.Equal(["Show - 1.mkv", "Show - 2.mkv", "Show - 10.mkv"], series.Episodes.Select(episode => episode.FileName));
    }

    [Fact]
    public void A_series_whose_files_carry_no_title_is_named_after_its_folder()
    {
        var disk = new FakeDisk()
            .Add(@"H:\dbz\Android Saga", Episodes("Episode  {0}-Title.mp4", 126, 128))
            .Add(@"H:\lib\Season 4", Episodes("{0:000}.mkv", 1, 3));

        Assert.Equal("Android Saga", Assert.Single(new LibraryScanner(disk).Scan(@"H:\dbz")).Name);
        Assert.Equal("lib · Season 4", Assert.Single(new LibraryScanner(disk).Scan(@"H:\lib\Season 4")).Name);
    }

    [Fact]
    public void The_series_of_a_season_folder_is_its_parent()
    {
        var disk = new FakeDisk()
            .Add(@"D:\Show\Season 1", "Show S01E01.mkv")
            .Add(@"D:\Show\Season 2", "Show S02E01.mkv")
            .Add(@"D:\Other\Loose", "Loose - 01.mkv")
            .Add(@"D:\Other\Another", "Another - 01.mkv");
        var scanner = new LibraryScanner(disk);

        Assert.Equal(@"D:\Show", scanner.FindSeriesRoot(@"D:\Show\Season 2"));
        Assert.Equal(@"D:\Other\Loose", scanner.FindSeriesRoot(@"D:\Other\Loose"));
    }

    [Fact]
    public void After_a_season_comes_the_first_episode_of_the_next_and_extras_are_skipped()
    {
        var disk = new FakeDisk()
            .Add(@"D:\Show\Season 1", "Show S01E01.mkv", "Show S01E02.mkv")
            .Add(@"D:\Show\Season 2", "Show S02E02.mkv", "Show S02E01.mkv")
            .Add(@"D:\Show\Specials", "Show Special.mkv");
        var scanner = new LibraryScanner(disk);

        Assert.Equal(@"D:\Show\Season 2\Show S02E01.mkv", scanner.FirstEpisodeOfNextSeason(@"D:\Show\Season 1")?.Path);
        Assert.Null(scanner.FirstEpisodeOfNextSeason(@"D:\Show\Season 2"));
        Assert.Null(scanner.FirstEpisodeOfNextSeason(@"D:\Show\Specials"));
    }

    [Fact]
    public void A_folder_that_is_not_a_season_has_no_next_season()
    {
        var disk = new FakeDisk()
            .Add(@"D:\Anime\Show A", "Show A - 01.mkv")
            .Add(@"D:\Anime\Show B", "Show B - 01.mkv");

        Assert.Null(new LibraryScanner(disk).FirstEpisodeOfNextSeason(@"D:\Anime\Show A"));
    }

    [Fact]
    public void An_empty_or_missing_folder_holds_no_series()
        => Assert.Empty(new LibraryScanner(new FakeDisk()).Scan(@"D:\Nothing"));

    [Theory]
    [InlineData(true, "Season 1", "Season 2")]
    [InlineData(true, "S01", "S02", "Specials")]
    [InlineData(true, "Season 1")]
    [InlineData(true, "01. First", "02. Second", "03. Third")]
    [InlineData(true, "1 - Book One", "2 - Book Two", "OVA")]
    [InlineData(true, "Show Season 1", "Show Season 2")]
    [InlineData(false, "Show A", "Show B")]
    [InlineData(false, "Season 1", "Something Else")]
    [InlineData(false, "01. Only One")]
    [InlineData(true, "07. Seven", "08. Eight")]
    [InlineData(true, "01. One", "02. Two", "10. Ten")]
    [InlineData(true, "01 Emperor Pilaf Saga", "02 Tournament Saga")]
    [InlineData(false, "86 Eighty Six", "91 Days")]
    [InlineData(false, "1 Litre of Tears", "2 Broke Girls")]
    [InlineData(false, "3-gatsu no Lion", "9-1-1")]
    [InlineData(false, "01. One", "01. One Again")]
    [InlineData(false, "Show A S1", "Show B S1")]
    public void Season_naming(bool expected, params string[] names)
        => Assert.Equal(expected, SeasonNaming.AreSeasons(names));
}
